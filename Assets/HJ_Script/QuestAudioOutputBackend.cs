using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

/// <summary>
/// Sends selected Unity AudioSources to a second Windows playback device.
/// The Unity process-wide output remains available for the external Quad
/// speakers, while registered sources are captured, removed from that mix,
/// and replayed through the Meta Quest / Oculus Windows audio endpoint.
/// </summary>
[DefaultExecutionOrder(-1000)]
[DisallowMultipleComponent]
[AddComponentMenu("Audio/Quest Audio Output Backend")]
public sealed class QuestAudioOutputBackend : MonoBehaviour, IQuestAudioOutputBackend
{
    private static readonly string[] QuestDeviceFallbackKeywords =
    {
        "Meta Quest",
        "Oculus",
        "Virtual Audio Device"
    };

    [Header("Windows Output Device")]
    [Tooltip("A case-insensitive part of the Windows playback device name. " +
             "Leave the default value to auto-detect Meta Quest or Oculus audio.")]
    [SerializeField] private string preferredDeviceNameContains = "Meta Quest";

    [Tooltip("When enabled, registered sounds stay on Unity's normal output if " +
             "the Quest device cannot be opened. Disable for strict separation.")]
    [SerializeField] private bool useUnityOutputAsFallback = false;

    [Header("Streaming")]
    [Range(8, 128)]
    [SerializeField] private int maximumQueuedAudioBlocks = 48;

    [Range(0.1f, 2f)]
    [SerializeField] private float retryIntervalSeconds = 1f;

    [Header("Diagnostics")]
    [SerializeField] private bool logDeviceSelection = true;

    private readonly Dictionary<AudioSource, QuestAudioCaptureFilter> captures =
        new Dictionary<AudioSource, QuestAudioCaptureFilter>();

    private WinMmQuestOutput output;
    private float nextRetryTime;
    private bool warnedUnavailable;

    public static QuestAudioOutputBackend Instance { get; private set; }

    public bool IsReady => output != null && output.IsOpen;
    public string ActiveDeviceName => IsReady ? output.DeviceName : string.Empty;
    public bool ShouldMuteUnityOutput => IsReady || !useUnityOutputAsFallback;

    public static QuestAudioOutputBackend GetOrCreate()
    {
        if (Instance != null)
            return Instance;

        Instance = FindObjectOfType<QuestAudioOutputBackend>();
        if (Instance != null)
            return Instance;

        var backendObject = new GameObject("Quest Audio Output Backend");
        DontDestroyOnLoad(backendObject);
        return backendObject.AddComponent<QuestAudioOutputBackend>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        TryOpenOutput();
    }

    private void Update()
    {
        if (!IsReady && Time.unscaledTime >= nextRetryTime)
            TryOpenOutput();

        if (output != null)
        {
            int droppedBlockCount = output.ConsumeDroppedBlockCount();
            if (droppedBlockCount > 0)
            {
                Debug.LogWarning(
                    $"[Quest Audio] Dropped {droppedBlockCount} audio blocks because " +
                    "the Quest output could not consume them in time.",
                    this);
            }
        }
    }

    public void RegisterSource(string categoryName, AudioSource source)
    {
        if (source == null)
            return;

        if (!captures.TryGetValue(source, out QuestAudioCaptureFilter capture) ||
            capture == null)
        {
            capture = source.GetComponent<QuestAudioCaptureFilter>();
            if (capture == null)
                capture = source.gameObject.AddComponent<QuestAudioCaptureFilter>();

            captures[source] = capture;
        }

        capture.Configure(
            this,
            source,
            string.IsNullOrWhiteSpace(categoryName)
                ? source.gameObject.name
                : categoryName);
    }

    public void SetSourceOutputEnabled(AudioSource source, bool enabled)
    {
        if (source == null)
            return;

        if (!captures.TryGetValue(source, out QuestAudioCaptureFilter capture) ||
            capture == null)
        {
            RegisterSource(source.gameObject.name, source);
            captures.TryGetValue(source, out capture);
        }

        if (capture != null)
            capture.RouteToQuest = enabled;
    }

    public void UnregisterSource(AudioSource source)
    {
        if (source == null)
            return;

        if (captures.TryGetValue(source, out QuestAudioCaptureFilter capture))
        {
            if (capture != null)
                capture.RouteToQuest = false;

            captures.Remove(source);
        }
    }

    internal bool SubmitAudio(
        int sourceId,
        float[] samples,
        int channelCount,
        float stereoPan)
    {
        if (samples == null || samples.Length == 0 || channelCount <= 0)
            return ShouldMuteUnityOutput;

        if (!IsReady)
            return ShouldMuteUnityOutput;

        output.Enqueue(
            sourceId,
            samples,
            channelCount,
            stereoPan,
            maximumQueuedAudioBlocks);
        return true;
    }

    [ContextMenu("Log Available Windows Output Devices")]
    public void LogAvailableWindowsOutputDevices()
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        IReadOnlyList<WinMmQuestOutput.DeviceInfo> devices =
            WinMmQuestOutput.GetAvailableDevices();

        if (devices.Count == 0)
        {
            Debug.LogWarning("[Quest Audio] Windows reported no playback devices.", this);
            return;
        }

        for (int i = 0; i < devices.Count; i++)
        {
            Debug.Log(
                $"[Quest Audio] Device {devices[i].Id}: {devices[i].Name}",
                this);
        }
#else
        Debug.LogWarning(
            "[Quest Audio] Separate device output is available only in the Windows Editor or Windows build.",
            this);
#endif
    }

    [ContextMenu("Play Quest Test Tone")]
    public void PlayQuestTestTone()
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        if (!IsReady)
            TryOpenOutput();

        if (!IsReady)
        {
            Debug.LogWarning(
                "[Quest Audio] Test tone could not play because the Quest output is not ready.",
                this);
            return;
        }

        int sampleRate = Mathf.Max(8000, AudioSettings.outputSampleRate);
        int frameCount = Mathf.CeilToInt(sampleRate * 0.35f);
        var testTone = new float[frameCount * 2];

        for (int frame = 0; frame < frameCount; frame++)
        {
            float time = frame / (float)sampleRate;
            float fade = Mathf.Min(
                Mathf.Clamp01(time / 0.02f),
                Mathf.Clamp01((0.35f - time) / 0.04f));
            float sample = Mathf.Sin(2f * Mathf.PI * 660f * time) *
                           0.15f *
                           fade;
            int offset = frame * 2;
            testTone[offset] = sample;
            testTone[offset + 1] = sample;
        }

        output.Enqueue(
            int.MinValue,
            testTone,
            2,
            0f,
            maximumQueuedAudioBlocks);
#else
        Debug.LogWarning(
            "[Quest Audio] The test tone is available only in the Windows Editor or Windows build.",
            this);
#endif
    }

    private void TryOpenOutput()
    {
        nextRetryTime = Time.unscaledTime + Mathf.Max(0.1f, retryIntervalSeconds);

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        output?.Dispose();
        output = null;

        IReadOnlyList<WinMmQuestOutput.DeviceInfo> devices =
            WinMmQuestOutput.GetAvailableDevices();
        WinMmQuestOutput.DeviceInfo? selected = SelectQuestDevice(devices);

        if (!selected.HasValue)
        {
            if (!warnedUnavailable)
            {
                Debug.LogWarning(
                    "[Quest Audio] A Meta Quest / Oculus playback device was not found. " +
                    "Connect Meta Quest Link and confirm that its headphone endpoint is enabled in Windows.",
                    this);
                warnedUnavailable = true;
            }
            return;
        }

        int sampleRate = Mathf.Max(8000, AudioSettings.outputSampleRate);
        var newOutput = new WinMmQuestOutput();
        if (!newOutput.Open(selected.Value, sampleRate))
        {
            newOutput.Dispose();
            if (!warnedUnavailable)
            {
                Debug.LogWarning(
                    $"[Quest Audio] Found '{selected.Value.Name}' but could not open it.",
                    this);
                warnedUnavailable = true;
            }
            return;
        }

        output = newOutput;
        warnedUnavailable = false;

        if (logDeviceSelection)
        {
            Debug.Log(
                $"[Quest Audio] Alert and video audio will play through " +
                $"'{output.DeviceName}' at {sampleRate} Hz. Vehicle audio remains on Unity's Quad output.",
                this);
        }
#else
        if (!warnedUnavailable)
        {
            Debug.LogWarning(
                "[Quest Audio] Separate device output is currently implemented for Windows PC + Meta Quest Link only.",
                this);
            warnedUnavailable = true;
        }
#endif
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    private WinMmQuestOutput.DeviceInfo? SelectQuestDevice(
        IReadOnlyList<WinMmQuestOutput.DeviceInfo> devices)
    {
        if (!string.IsNullOrWhiteSpace(preferredDeviceNameContains))
        {
            WinMmQuestOutput.DeviceInfo? preferred = FindDevice(
                devices,
                preferredDeviceNameContains);
            if (preferred.HasValue)
                return preferred;
        }

        for (int keywordIndex = 0;
             keywordIndex < QuestDeviceFallbackKeywords.Length;
             keywordIndex++)
        {
            WinMmQuestOutput.DeviceInfo? candidate = FindDevice(
                devices,
                QuestDeviceFallbackKeywords[keywordIndex]);
            if (candidate.HasValue)
                return candidate;
        }

        return null;
    }

    private static WinMmQuestOutput.DeviceInfo? FindDevice(
        IReadOnlyList<WinMmQuestOutput.DeviceInfo> devices,
        string namePart)
    {
        for (int i = 0; i < devices.Count; i++)
        {
            if (devices[i].Name.IndexOf(
                    namePart,
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return devices[i];
            }
        }

        return null;
    }
#endif

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        foreach (QuestAudioCaptureFilter capture in captures.Values)
        {
            if (capture != null)
                capture.RouteToQuest = false;
        }
        captures.Clear();

        output?.Dispose();
        output = null;
    }
}

/// <summary>
/// Audio-thread filter added automatically to sources routed to Quest.
/// </summary>
[DisallowMultipleComponent]
public sealed class QuestAudioCaptureFilter : MonoBehaviour
{
    private QuestAudioOutputBackend backend;
    private AudioSource source;
    private int sourceId;
    private string routedCategoryName;
    private volatile bool routeToQuest;
    private volatile float cachedStereoPan;

    public bool RouteToQuest
    {
        get => routeToQuest;
        set => routeToQuest = value;
    }

    public void Configure(
        QuestAudioOutputBackend targetBackend,
        AudioSource targetSource,
        string categoryName)
    {
        backend = targetBackend;
        source = targetSource;
        sourceId = GetInstanceID();
        routedCategoryName = string.IsNullOrWhiteSpace(categoryName)
            ? nameof(QuestAudioCaptureFilter)
            : $"Quest Capture - {categoryName}";
        CacheSourceSettings();
    }

    private void Update()
    {
        CacheSourceSettings();
    }

    private void CacheSourceSettings()
    {
        if (source != null)
            cachedStereoPan = source.panStereo;
    }

    private void OnAudioFilterRead(float[] data, int channels)
    {
        if (!routeToQuest || backend == null)
            return;

        bool removeFromUnityMix = backend.SubmitAudio(
            sourceId,
            data,
            channels,
            cachedStereoPan);

        if (removeFromUnityMix)
            Array.Clear(data, 0, data.Length);
    }
}

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
internal sealed class WinMmQuestOutput : IDisposable
{
    private const uint MmSystemNoError = 0;
    private const uint WaveHeaderDone = 0x00000001;
    private const ushort WaveFormatPcm = 1;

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
        public float Pan;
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

    [DllImport("winmm.dll")]
    private static extern uint waveOutOpen(
        out IntPtr waveOutHandle,
        uint deviceId,
        ref WaveFormatEx waveFormat,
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
    private readonly ConcurrentBag<AudioBlock> audioBlockPool =
        new ConcurrentBag<AudioBlock>();
    private readonly List<NativeBuffer> nativeBuffers =
        new List<NativeBuffer>();
    private readonly Stack<NativeBuffer> nativeBufferPool =
        new Stack<NativeBuffer>();
    private readonly List<AudioBlock> mixedBlocks =
        new List<AudioBlock>();
    private readonly HashSet<int> usedSources =
        new HashSet<int>();
    private readonly List<AudioBlock> deferredBlocks =
        new List<AudioBlock>();
    private readonly AutoResetEvent workAvailable = new AutoResetEvent(false);

    private IntPtr handle;
    private Thread worker;
    private volatile bool running;
    private int queuedBlockCount;
    private int droppedBlockCount;
    private int waveHeaderSize;
    private float[] stereoMixBuffer = Array.Empty<float>();
    private byte[] pcm16Buffer = Array.Empty<byte>();

    public bool IsOpen => handle != IntPtr.Zero && running;
    public string DeviceName { get; private set; }

    public static IReadOnlyList<DeviceInfo> GetAvailableDevices()
    {
        var devices = new List<DeviceInfo>();
        uint deviceCount = waveOutGetNumDevs();
        uint capabilitiesSize = (uint)Marshal.SizeOf<WaveOutCaps>();

        for (uint deviceId = 0; deviceId < deviceCount; deviceId++)
        {
            uint result = waveOutGetDevCapsW(
                new UIntPtr(deviceId),
                out WaveOutCaps capabilities,
                capabilitiesSize);

            if (result == MmSystemNoError)
            {
                devices.Add(new DeviceInfo(
                    deviceId,
                    capabilities.ProductName ?? $"Device {deviceId}"));
            }
        }

        return devices;
    }

    public bool Open(DeviceInfo device, int sampleRate)
    {
        Dispose();

        var format = new WaveFormatEx
        {
            FormatTag = WaveFormatPcm,
            Channels = 2,
            SamplesPerSecond = (uint)sampleRate,
            BitsPerSample = 16,
            BlockAlign = 4,
            AverageBytesPerSecond = (uint)sampleRate * 4,
            ExtraSize = 0
        };

        uint result = waveOutOpen(
            out handle,
            device.Id,
            ref format,
            IntPtr.Zero,
            IntPtr.Zero,
            0);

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
            Name = "Quest Audio Output"
        };
        worker.Start();
        return true;
    }

    public void Enqueue(
        int sourceId,
        float[] samples,
        int channels,
        float stereoPan,
        int maximumQueuedBlocks)
    {
        if (!IsOpen)
            return;

        int newQueueCount = Interlocked.Increment(ref queuedBlockCount);
        if (newQueueCount > Mathf.Max(8, maximumQueuedBlocks))
        {
            Interlocked.Decrement(ref queuedBlockCount);
            Interlocked.Increment(ref droppedBlockCount);
            return;
        }

        float[] sampleCopy = RentSampleBuffer(samples.Length);
        Array.Copy(samples, sampleCopy, samples.Length);

        if (!audioBlockPool.TryTake(out AudioBlock block))
            block = new AudioBlock();

        block.SourceId = sourceId;
        block.Samples = sampleCopy;
        block.SampleCount = samples.Length;
        block.Channels = channels;
        block.Pan = stereoPan;
        pendingBlocks.Enqueue(block);
        workAvailable.Set();
    }

    public int ConsumeDroppedBlockCount()
    {
        return Interlocked.Exchange(ref droppedBlockCount, 0);
    }

    private float[] RentSampleBuffer(int requiredLength)
    {
        while (samplePool.TryTake(out float[] candidate))
        {
            if (candidate.Length == requiredLength)
                return candidate;
        }

        return new float[requiredLength];
    }

    private void WorkerLoop()
    {
        while (running)
        {
            ReleaseCompletedNativeBuffers();

            if (pendingBlocks.IsEmpty)
            {
                workAvailable.WaitOne(4);
                continue;
            }

            // AudioSource filters for the same DSP frame run very close
            // together. A short collection window allows alert and video
            // blocks to be mixed instead of queued one after another.
            Thread.Sleep(1);
            WriteNextMixedBlock();
        }

        ReleaseCompletedNativeBuffers();
    }

    private void WriteNextMixedBlock()
    {
        if (!pendingBlocks.TryDequeue(out AudioBlock first))
            return;

        Interlocked.Decrement(ref queuedBlockCount);

        mixedBlocks.Clear();
        usedSources.Clear();
        deferredBlocks.Clear();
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
            int channels = Math.Max(1, mixedBlocks[i].Channels);
            maximumFrames = Math.Max(
                maximumFrames,
                mixedBlocks[i].SampleCount / channels);
        }

        if (maximumFrames <= 0)
        {
            ReturnBlocks(mixedBlocks);
            return;
        }

        int stereoSampleCount = maximumFrames * 2;
        if (stereoMixBuffer.Length < stereoSampleCount)
            stereoMixBuffer = new float[stereoSampleCount];
        else
            Array.Clear(stereoMixBuffer, 0, stereoSampleCount);

        for (int blockIndex = 0; blockIndex < mixedBlocks.Count; blockIndex++)
            MixBlock(mixedBlocks[blockIndex], stereoMixBuffer, maximumFrames);

        int pcmByteCount = maximumFrames * 4;
        if (pcm16Buffer.Length < pcmByteCount)
            pcm16Buffer = new byte[pcmByteCount];

        for (int sampleIndex = 0; sampleIndex < stereoSampleCount; sampleIndex++)
        {
            float clamped = Math.Max(
                -1f,
                Math.Min(1f, stereoMixBuffer[sampleIndex]));
            short value = (short)Math.Round(clamped * short.MaxValue);
            int byteIndex = sampleIndex * 2;
            pcm16Buffer[byteIndex] = (byte)(value & 0xff);
            pcm16Buffer[byteIndex + 1] = (byte)((value >> 8) & 0xff);
        }

        ReturnBlocks(mixedBlocks);
        WriteNativeBuffer(pcm16Buffer, pcmByteCount);
    }

    private static void MixBlock(
        AudioBlock block,
        float[] stereoMix,
        int maximumFrames)
    {
        int channels = Math.Max(1, block.Channels);
        int frameCount = Math.Min(
            maximumFrames,
            block.SampleCount / channels);
        float pan = Math.Max(-1f, Math.Min(1f, block.Pan));
        float leftGain = pan > 0f ? 1f - pan : 1f;
        float rightGain = pan < 0f ? 1f + pan : 1f;

        for (int frame = 0; frame < frameCount; frame++)
        {
            int sourceOffset = frame * channels;
            float left;
            float right;

            if (channels == 1)
            {
                left = block.Samples[sourceOffset];
                right = left;
            }
            else
            {
                left = block.Samples[sourceOffset];
                right = block.Samples[sourceOffset + 1];
            }

            int outputOffset = frame * 2;
            stereoMix[outputOffset] += left * leftGain;
            stereoMix[outputOffset + 1] += right * rightGain;
        }
    }

    private void ReturnBlocks(List<AudioBlock> blocks)
    {
        for (int i = 0; i < blocks.Count; i++)
            ReturnBlock(blocks[i]);
    }

    private void ReturnBlock(AudioBlock block)
    {
        if (block == null)
            return;

        if (block.Samples != null)
            samplePool.Add(block.Samples);

        block.Samples = null;
        block.SampleCount = 0;
        block.Channels = 0;
        block.Pan = 0f;
        audioBlockPool.Add(block);
    }

    private void WriteNativeBuffer(byte[] data, int dataLength)
    {
        if (!IsOpen || data == null || dataLength <= 0)
            return;

        IntPtr dataPointer = Marshal.AllocHGlobal(dataLength);
        Marshal.Copy(data, 0, dataPointer, dataLength);

        var header = new WaveHeader
        {
            Data = dataPointer,
            BufferLength = (uint)dataLength
        };
        IntPtr headerPointer = Marshal.AllocHGlobal(waveHeaderSize);
        Marshal.StructureToPtr(header, headerPointer, false);

        uint prepareResult = waveOutPrepareHeader(
            handle,
            headerPointer,
            (uint)waveHeaderSize);
        if (prepareResult != MmSystemNoError)
        {
            Marshal.FreeHGlobal(headerPointer);
            Marshal.FreeHGlobal(dataPointer);
            return;
        }

        uint writeResult = waveOutWrite(
            handle,
            headerPointer,
            (uint)waveHeaderSize);
        if (writeResult != MmSystemNoError)
        {
            waveOutUnprepareHeader(
                handle,
                headerPointer,
                (uint)waveHeaderSize);
            Marshal.FreeHGlobal(headerPointer);
            Marshal.FreeHGlobal(dataPointer);
            return;
        }

        NativeBuffer nativeBuffer = nativeBufferPool.Count > 0
            ? nativeBufferPool.Pop()
            : new NativeBuffer();
        nativeBuffer.Header = headerPointer;
        nativeBuffer.Data = dataPointer;
        nativeBuffers.Add(nativeBuffer);
    }

    private void ReleaseCompletedNativeBuffers()
    {
        if (handle == IntPtr.Zero)
            return;

        for (int i = nativeBuffers.Count - 1; i >= 0; i--)
        {
            WaveHeader header = Marshal.PtrToStructure<WaveHeader>(
                nativeBuffers[i].Header);
            if ((header.Flags & WaveHeaderDone) == 0)
                continue;

            waveOutUnprepareHeader(
                handle,
                nativeBuffers[i].Header,
                (uint)waveHeaderSize);
            NativeBuffer completedBuffer = nativeBuffers[i];
            Marshal.FreeHGlobal(completedBuffer.Header);
            Marshal.FreeHGlobal(completedBuffer.Data);
            nativeBuffers.RemoveAt(i);
            completedBuffer.Header = IntPtr.Zero;
            completedBuffer.Data = IntPtr.Zero;
            nativeBufferPool.Push(completedBuffer);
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
                waveOutUnprepareHeader(
                    handle,
                    nativeBuffers[i].Header,
                    (uint)waveHeaderSize);
                Marshal.FreeHGlobal(nativeBuffers[i].Header);
                Marshal.FreeHGlobal(nativeBuffers[i].Data);
            }
            nativeBuffers.Clear();

            waveOutClose(handle);
            handle = IntPtr.Zero;
        }

        while (pendingBlocks.TryDequeue(out AudioBlock block))
            ReturnBlock(block);
        Interlocked.Exchange(ref queuedBlockCount, 0);
    }
}
#else
internal sealed class WinMmQuestOutput : IDisposable
{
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

    public bool IsOpen => false;
    public string DeviceName => string.Empty;

    public static IReadOnlyList<DeviceInfo> GetAvailableDevices()
    {
        return Array.Empty<DeviceInfo>();
    }

    public bool Open(DeviceInfo device, int sampleRate)
    {
        return false;
    }

    public void Enqueue(
        int sourceId,
        float[] samples,
        int channels,
        float stereoPan,
        int maximumQueuedBlocks)
    {
    }

    public int ConsumeDroppedBlockCount()
    {
        return 0;
    }

    public void Dispose()
    {
    }
}
#endif
