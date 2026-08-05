using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

internal enum WinMmChannelRouting
{
    Front,
    Rear,
    FrontAndRear
}

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
/// <summary>
/// Small native Windows output used only by the X4 vehicle route.
/// Unity/Quest alert and video audio never enter this queue.
/// </summary>
internal sealed class WinMmBufferedAudioOutput : IDisposable
{
    private const uint MmSystemNoError = 0;
    private const uint WaveHeaderDone = 0x00000001;
    private const ushort WaveFormatPcm = 1;
    private const ushort WaveFormatExtensible = 0xfffe;

    public const uint StereoSpeakerMask = 0x00000003;
    public const uint QuadSpeakerMask = 0x00000033;

    private static readonly Guid PcmSubFormat =
        new Guid("00000001-0000-0010-8000-00aa00389b71");

    internal readonly struct DeviceInfo
    {
        public DeviceInfo(uint id, string name)
        {
            Id = id;
            Name = name;
        }

        public uint Id { get; }
        public string Name { get; }
    }

    private sealed class AudioBlock
    {
        public int SourceId;
        public float[] Samples;
        public int SampleCount;
        public int Channels;
        public float Volume;
        public float RearLevel;
        public WinMmChannelRouting Routing;
    }

    private sealed class NativeBuffer
    {
        public IntPtr Header;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WaveOutCaps
    {
        public ushort ManufacturerId;
        public ushort ProductId;
        public uint DriverVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string ProductName;

        public uint Formats;
        public ushort Channels;
        public ushort Reserved;
        public uint Support;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSecond;
        public uint AverageBytesPerSecond;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormatExtensibleData
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSecond;
        public uint AverageBytesPerSecond;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
        public ushort ValidBitsPerSample;
        public uint ChannelMask;
        public Guid SubFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public IntPtr UserData;
        public uint Flags;
        public uint Loops;
        public IntPtr Next;
        public IntPtr Reserved;
    }

    [DllImport("winmm.dll")]
    private static extern uint waveOutGetNumDevs();

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern uint waveOutGetDevCapsW(
        UIntPtr deviceId,
        out WaveOutCaps capabilities,
        uint capabilitiesSize);

    [DllImport("winmm.dll", EntryPoint = "waveOutOpen")]
    private static extern uint waveOutOpenPcm(
        out IntPtr waveOutHandle,
        uint deviceId,
        ref WaveFormatEx waveFormat,
        IntPtr callback,
        IntPtr callbackInstance,
        uint flags);

    [DllImport("winmm.dll", EntryPoint = "waveOutOpen")]
    private static extern uint waveOutOpenExtensible(
        out IntPtr waveOutHandle,
        uint deviceId,
        ref WaveFormatExtensibleData waveFormat,
        IntPtr callback,
        IntPtr callbackInstance,
        uint flags);

    [DllImport("winmm.dll")]
    private static extern uint waveOutPrepareHeader(
        IntPtr waveOutHandle,
        IntPtr waveHeader,
        uint waveHeaderSize);

    [DllImport("winmm.dll")]
    private static extern uint waveOutWrite(
        IntPtr waveOutHandle,
        IntPtr waveHeader,
        uint waveHeaderSize);

    [DllImport("winmm.dll")]
    private static extern uint waveOutUnprepareHeader(
        IntPtr waveOutHandle,
        IntPtr waveHeader,
        uint waveHeaderSize);

    [DllImport("winmm.dll")]
    private static extern uint waveOutReset(IntPtr waveOutHandle);

    [DllImport("winmm.dll")]
    private static extern uint waveOutClose(IntPtr waveOutHandle);

    private readonly ConcurrentQueue<AudioBlock> pendingBlocks =
        new ConcurrentQueue<AudioBlock>();
    private readonly ConcurrentBag<float[]> samplePool =
        new ConcurrentBag<float[]>();
    private readonly ConcurrentBag<AudioBlock> blockPool =
        new ConcurrentBag<AudioBlock>();
    private readonly List<NativeBuffer> nativeBuffers = new List<NativeBuffer>();
    private readonly List<AudioBlock> mixedBlocks = new List<AudioBlock>();
    private readonly List<AudioBlock> deferredBlocks = new List<AudioBlock>();
    private readonly HashSet<int> usedSources = new HashSet<int>();
    private readonly AutoResetEvent workAvailable = new AutoResetEvent(false);

    private IntPtr handle;
    private Thread worker;
    private volatile bool running;
    private int queuedBlockCount;
    private int droppedBlockCount;
    private int waveHeaderSize;
    private int outputChannels;
    private volatile int startupBufferMilliseconds = 30;
    private int firstQueuedTick;
    private bool streamPrimed;
    private float[] mixBuffer = Array.Empty<float>();
    private byte[] pcm16Buffer = Array.Empty<byte>();

    public bool IsOpen => handle != IntPtr.Zero && running;
    public string DeviceName { get; private set; }

    public static IReadOnlyList<DeviceInfo> GetAvailableDevices()
    {
        var devices = new List<DeviceInfo>();
        uint count = waveOutGetNumDevs();
        uint size = (uint)Marshal.SizeOf<WaveOutCaps>();
        for (uint id = 0; id < count; id++)
        {
            if (waveOutGetDevCapsW(new UIntPtr(id), out WaveOutCaps caps, size) ==
                MmSystemNoError)
            {
                devices.Add(new DeviceInfo(id, caps.ProductName ?? $"Device {id}"));
            }
        }
        return devices;
    }

    public bool Open(
        DeviceInfo device,
        int requestedSampleRate,
        int requestedOutputChannels,
        uint channelMask,
        int requestedStartupBufferMilliseconds,
        string workerName)
    {
        Dispose();

        int sampleRate = Math.Max(8000, requestedSampleRate);
        outputChannels = requestedOutputChannels == 4 ? 4 : 2;
        startupBufferMilliseconds = Math.Max(
            20,
            Math.Min(120, requestedStartupBufferMilliseconds));

        uint result;
        if (outputChannels == 4)
        {
            ushort blockAlign = (ushort)(outputChannels * 2);
            var format = new WaveFormatExtensibleData
            {
                FormatTag = WaveFormatExtensible,
                Channels = 4,
                SamplesPerSecond = (uint)sampleRate,
                AverageBytesPerSecond = (uint)sampleRate * blockAlign,
                BlockAlign = blockAlign,
                BitsPerSample = 16,
                ExtraSize = 22,
                ValidBitsPerSample = 16,
                ChannelMask = channelMask,
                SubFormat = PcmSubFormat
            };
            result = waveOutOpenExtensible(
                out handle,
                device.Id,
                ref format,
                IntPtr.Zero,
                IntPtr.Zero,
                0);
        }
        else
        {
            var format = new WaveFormatEx
            {
                FormatTag = WaveFormatPcm,
                Channels = 2,
                SamplesPerSecond = (uint)sampleRate,
                AverageBytesPerSecond = (uint)sampleRate * 4,
                BlockAlign = 4,
                BitsPerSample = 16,
                ExtraSize = 0
            };
            result = waveOutOpenPcm(
                out handle,
                device.Id,
                ref format,
                IntPtr.Zero,
                IntPtr.Zero,
                0);
        }

        if (result != MmSystemNoError || handle == IntPtr.Zero)
        {
            handle = IntPtr.Zero;
            return false;
        }

        DeviceName = device.Name;
        waveHeaderSize = Marshal.SizeOf<WaveHeader>();
        running = true;
        worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = string.IsNullOrWhiteSpace(workerName)
                ? "X4 Audio Output"
                : workerName
        };
        worker.Start();
        return true;
    }

    public void Enqueue(
        int sourceId,
        float[] samples,
        int channels,
        float volume,
        float rearLevel,
        WinMmChannelRouting routing,
        int maximumQueuedBlocks)
    {
        if (!IsOpen || samples == null || samples.Length == 0)
            return;

        int queueCount = Interlocked.Increment(ref queuedBlockCount);
        if (queueCount > Math.Max(8, maximumQueuedBlocks))
        {
            Interlocked.Decrement(ref queuedBlockCount);
            Interlocked.Increment(ref droppedBlockCount);
            return;
        }

        float[] copy = RentSamples(samples.Length);
        Array.Copy(samples, copy, samples.Length);
        if (!blockPool.TryTake(out AudioBlock block))
            block = new AudioBlock();

        block.SourceId = sourceId;
        block.Samples = copy;
        block.SampleCount = samples.Length;
        block.Channels = Math.Max(1, channels);
        block.Volume = Math.Max(0f, volume);
        block.RearLevel = Math.Max(0f, rearLevel);
        block.Routing = routing;

        if (queueCount == 1)
            Interlocked.Exchange(ref firstQueuedTick, Environment.TickCount);
        pendingBlocks.Enqueue(block);
        workAvailable.Set();
    }

    public void SetStartupBufferMilliseconds(int milliseconds)
    {
        startupBufferMilliseconds = Math.Max(20, Math.Min(120, milliseconds));
    }

    public int ConsumeDroppedBlockCount()
    {
        return Interlocked.Exchange(ref droppedBlockCount, 0);
    }

    private float[] RentSamples(int length)
    {
        while (samplePool.TryTake(out float[] samples))
        {
            if (samples.Length == length)
                return samples;
        }
        return new float[length];
    }

    private void WorkerLoop()
    {
        while (running)
        {
            ReleaseCompletedBuffers();

            if (pendingBlocks.IsEmpty)
            {
                if (nativeBuffers.Count == 0)
                {
                    streamPrimed = false;
                    Interlocked.Exchange(ref firstQueuedTick, 0);
                }
                workAvailable.WaitOne(2);
                continue;
            }

            if (!streamPrimed && !HasStartupAudio())
            {
                workAvailable.WaitOne(2);
                continue;
            }

            streamPrimed = true;
            WriteNextMixedBlock();
        }

        ReleaseCompletedBuffers();
    }

    private bool HasStartupAudio()
    {
        int firstTick = Volatile.Read(ref firstQueuedTick);
        if (firstTick == 0)
            return false;
        return unchecked(Environment.TickCount - firstTick) >= startupBufferMilliseconds;
    }

    private void WriteNextMixedBlock()
    {
        if (!pendingBlocks.TryDequeue(out AudioBlock first))
            return;
        Interlocked.Decrement(ref queuedBlockCount);

        mixedBlocks.Clear();
        deferredBlocks.Clear();
        usedSources.Clear();
        mixedBlocks.Add(first);
        usedSources.Add(first.SourceId);

        while (pendingBlocks.TryDequeue(out AudioBlock candidate))
        {
            Interlocked.Decrement(ref queuedBlockCount);
            if (usedSources.Add(candidate.SourceId))
                mixedBlocks.Add(candidate);
            else
                deferredBlocks.Add(candidate);
        }

        for (int i = 0; i < deferredBlocks.Count; i++)
        {
            pendingBlocks.Enqueue(deferredBlocks[i]);
            Interlocked.Increment(ref queuedBlockCount);
        }
        if (deferredBlocks.Count > 0)
            workAvailable.Set();

        int maximumFrames = 0;
        for (int i = 0; i < mixedBlocks.Count; i++)
        {
            AudioBlock block = mixedBlocks[i];
            maximumFrames = Math.Max(
                maximumFrames,
                block.SampleCount / Math.Max(1, block.Channels));
        }

        if (maximumFrames <= 0)
        {
            ReturnBlocks();
            return;
        }

        int outputSampleCount = maximumFrames * outputChannels;
        if (mixBuffer.Length < outputSampleCount)
            mixBuffer = new float[outputSampleCount];
        else
            Array.Clear(mixBuffer, 0, outputSampleCount);

        for (int i = 0; i < mixedBlocks.Count; i++)
            MixBlock(mixedBlocks[i], maximumFrames);

        int byteCount = outputSampleCount * 2;
        if (pcm16Buffer.Length < byteCount)
            pcm16Buffer = new byte[byteCount];

        for (int i = 0; i < outputSampleCount; i++)
        {
            float sample = Math.Max(-1f, Math.Min(1f, mixBuffer[i]));
            short value = (short)Math.Round(sample * short.MaxValue);
            int byteIndex = i * 2;
            pcm16Buffer[byteIndex] = (byte)(value & 0xff);
            pcm16Buffer[byteIndex + 1] = (byte)((value >> 8) & 0xff);
        }

        ReturnBlocks();
        WriteNativeBuffer(pcm16Buffer, byteCount);
    }

    private void MixBlock(AudioBlock block, int maximumFrames)
    {
        int channels = Math.Max(1, block.Channels);
        int frames = Math.Min(maximumFrames, block.SampleCount / channels);
        float frontGain = block.Volume;
        float rearGain = block.Volume * block.RearLevel;

        for (int frame = 0; frame < frames; frame++)
        {
            int input = frame * channels;
            float left = block.Samples[input];
            float right = channels == 1 ? left : block.Samples[input + 1];
            int output = frame * outputChannels;

            if (outputChannels == 2)
            {
                mixBuffer[output] += left * frontGain;
                mixBuffer[output + 1] += right * frontGain;
                continue;
            }

            if (channels >= 4)
            {
                mixBuffer[output] += block.Samples[input] * frontGain;
                mixBuffer[output + 1] += block.Samples[input + 1] * frontGain;
                mixBuffer[output + 2] += block.Samples[input + 2] * rearGain;
                mixBuffer[output + 3] += block.Samples[input + 3] * rearGain;
                continue;
            }

            if (block.Routing == WinMmChannelRouting.Front ||
                block.Routing == WinMmChannelRouting.FrontAndRear)
            {
                mixBuffer[output] += left * frontGain;
                mixBuffer[output + 1] += right * frontGain;
            }

            if (block.Routing == WinMmChannelRouting.Rear ||
                block.Routing == WinMmChannelRouting.FrontAndRear)
            {
                mixBuffer[output + 2] += left * rearGain;
                mixBuffer[output + 3] += right * rearGain;
            }
        }
    }

    private void ReturnBlocks()
    {
        for (int i = 0; i < mixedBlocks.Count; i++)
        {
            AudioBlock block = mixedBlocks[i];
            if (block.Samples != null)
                samplePool.Add(block.Samples);
            block.Samples = null;
            block.SampleCount = 0;
            blockPool.Add(block);
        }
    }

    private void WriteNativeBuffer(byte[] data, int length)
    {
        if (!IsOpen || length <= 0)
            return;

        IntPtr dataPointer = Marshal.AllocHGlobal(length);
        Marshal.Copy(data, 0, dataPointer, length);
        var header = new WaveHeader
        {
            Data = dataPointer,
            BufferLength = (uint)length
        };
        IntPtr headerPointer = Marshal.AllocHGlobal(waveHeaderSize);
        Marshal.StructureToPtr(header, headerPointer, false);

        if (waveOutPrepareHeader(handle, headerPointer, (uint)waveHeaderSize) !=
            MmSystemNoError)
        {
            Marshal.FreeHGlobal(headerPointer);
            Marshal.FreeHGlobal(dataPointer);
            return;
        }

        if (waveOutWrite(handle, headerPointer, (uint)waveHeaderSize) != MmSystemNoError)
        {
            waveOutUnprepareHeader(handle, headerPointer, (uint)waveHeaderSize);
            Marshal.FreeHGlobal(headerPointer);
            Marshal.FreeHGlobal(dataPointer);
            return;
        }

        nativeBuffers.Add(new NativeBuffer
        {
            Header = headerPointer,
            Data = dataPointer
        });
    }

    private void ReleaseCompletedBuffers()
    {
        if (handle == IntPtr.Zero)
            return;

        for (int i = nativeBuffers.Count - 1; i >= 0; i--)
        {
            WaveHeader header = Marshal.PtrToStructure<WaveHeader>(nativeBuffers[i].Header);
            if ((header.Flags & WaveHeaderDone) == 0)
                continue;

            waveOutUnprepareHeader(handle, nativeBuffers[i].Header, (uint)waveHeaderSize);
            Marshal.FreeHGlobal(nativeBuffers[i].Header);
            Marshal.FreeHGlobal(nativeBuffers[i].Data);
            nativeBuffers.RemoveAt(i);
        }
    }

    public void Dispose()
    {
        running = false;
        workAvailable.Set();
        if (worker != null && worker.IsAlive)
            worker.Join(250);
        worker = null;

        if (handle != IntPtr.Zero)
        {
            waveOutReset(handle);
            for (int i = nativeBuffers.Count - 1; i >= 0; i--)
            {
                waveOutUnprepareHeader(handle, nativeBuffers[i].Header, (uint)waveHeaderSize);
                Marshal.FreeHGlobal(nativeBuffers[i].Header);
                Marshal.FreeHGlobal(nativeBuffers[i].Data);
            }
            nativeBuffers.Clear();
            waveOutClose(handle);
            handle = IntPtr.Zero;
        }

        while (pendingBlocks.TryDequeue(out AudioBlock block))
        {
            if (block.Samples != null)
                samplePool.Add(block.Samples);
            block.Samples = null;
            blockPool.Add(block);
        }
        Interlocked.Exchange(ref queuedBlockCount, 0);
        Interlocked.Exchange(ref firstQueuedTick, 0);
        streamPrimed = false;
    }
}
#else
internal sealed class WinMmBufferedAudioOutput : IDisposable
{
    public const uint StereoSpeakerMask = 0x00000003;
    public const uint QuadSpeakerMask = 0x00000033;

    internal readonly struct DeviceInfo
    {
        public DeviceInfo(uint id, string name) { Id = id; Name = name; }
        public uint Id { get; }
        public string Name { get; }
    }

    public bool IsOpen => false;
    public string DeviceName => string.Empty;
    public static IReadOnlyList<DeviceInfo> GetAvailableDevices() =>
        Array.Empty<DeviceInfo>();
    public bool Open(DeviceInfo device, int sampleRate, int channels, uint mask,
        int bufferMilliseconds, string workerName) => false;
    public void Enqueue(int sourceId, float[] samples, int channels, float volume,
        float rearLevel, WinMmChannelRouting routing, int maximumQueuedBlocks) { }
    public void SetStartupBufferMilliseconds(int milliseconds) { }
    public int ConsumeDroppedBlockCount() => 0;
    public void Dispose() { }
}
#endif
