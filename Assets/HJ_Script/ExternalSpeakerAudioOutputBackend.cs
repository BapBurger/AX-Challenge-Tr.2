using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Captures only registered vehicle AudioSources and writes them to the
/// Sound Blaster X4 as a native four-channel stream.
/// </summary>
[DefaultExecutionOrder(-1100)]
[DisallowMultipleComponent]
[AddComponentMenu("Audio/External Speaker Audio Output Backend")]
public sealed class ExternalSpeakerAudioOutputBackend : MonoBehaviour
{
    [SerializeField] private string preferredDeviceNameContains = "Sound Blaster X4";
    [Range(0f, 2f)] [SerializeField] private float masterLevel = 1f;
    [Range(0f, 4f)] [SerializeField] private float rearLevel = 2f;
    [Range(20, 120)] [SerializeField] private int startupBufferMilliseconds = 30;
    [Range(16, 192)] [SerializeField] private int maximumQueuedAudioBlocks = 96;
    [Range(0.1f, 2f)] [SerializeField] private float retryIntervalSeconds = 1f;

    private readonly Dictionary<AudioSource, ExternalSpeakerAudioCaptureFilter> captures =
        new Dictionary<AudioSource, ExternalSpeakerAudioCaptureFilter>();

    private WinMmBufferedAudioOutput output;
    private float nextRetryTime;
    private bool warnedUnavailable;

    public static ExternalSpeakerAudioOutputBackend Instance { get; private set; }
    public bool IsReady => output != null && output.IsOpen;
    public string ActiveDeviceName => IsReady ? output.DeviceName : string.Empty;
    internal float RearLevel => rearLevel;

    public static ExternalSpeakerAudioOutputBackend GetOrCreate()
    {
        if (Instance != null)
            return Instance;

        Instance = FindObjectOfType<ExternalSpeakerAudioOutputBackend>();
        if (Instance != null)
            return Instance;

        var backendObject = new GameObject("External X4 Vehicle Audio Output");
        DontDestroyOnLoad(backendObject);
        return backendObject.AddComponent<ExternalSpeakerAudioOutputBackend>();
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

        if (output == null)
            return;

        int dropped = output.ConsumeDroppedBlockCount();
        if (dropped > 0)
        {
            Debug.LogWarning(
                $"[Vehicle Audio] X4 output dropped {dropped} audio blocks. " +
                "Increase External Audio Prebuffer only if this repeats.",
                this);
        }
    }

    public void Configure(
        string deviceNameContains,
        int prebufferMilliseconds,
        float outputLevel,
        float rearOutputLevel)
    {
        string requestedName = string.IsNullOrWhiteSpace(deviceNameContains)
            ? "Sound Blaster X4"
            : deviceNameContains.Trim();
        bool deviceChanged = !string.Equals(
            preferredDeviceNameContains,
            requestedName,
            StringComparison.OrdinalIgnoreCase);

        preferredDeviceNameContains = requestedName;
        startupBufferMilliseconds = Mathf.Clamp(prebufferMilliseconds, 20, 120);
        masterLevel = Mathf.Clamp(outputLevel, 0f, 2f);
        rearLevel = Mathf.Clamp(rearOutputLevel, 0f, 4f);
        output?.SetStartupBufferMilliseconds(startupBufferMilliseconds);

        if (deviceChanged && isActiveAndEnabled)
            TryOpenOutput();
    }

    internal void RegisterSource(
        string categoryName,
        AudioSource source,
        WinMmChannelRouting routing)
    {
        if (source == null)
            return;

        if (!captures.TryGetValue(source, out ExternalSpeakerAudioCaptureFilter capture) ||
            capture == null)
        {
            capture = source.GetComponent<ExternalSpeakerAudioCaptureFilter>();
            if (capture == null)
                capture = source.gameObject.AddComponent<ExternalSpeakerAudioCaptureFilter>();
            captures[source] = capture;
        }

        capture.Configure(this, source, categoryName, routing);
    }

    internal void ConfigureSource(
        AudioSource source,
        WinMmChannelRouting routing,
        bool enabled,
        bool suppressUnityOutput)
    {
        if (source == null)
            return;

        if (captures.TryGetValue(source, out ExternalSpeakerAudioCaptureFilter capture) &&
            capture != null)
        {
            capture.SetRoute(routing, enabled, suppressUnityOutput);
        }
    }

    public void UnregisterSource(AudioSource source)
    {
        if (source == null)
            return;

        if (captures.TryGetValue(source, out ExternalSpeakerAudioCaptureFilter capture))
        {
            if (capture != null)
                capture.SetRoute(WinMmChannelRouting.FrontAndRear, false, false);
            captures.Remove(source);
        }
    }

    internal bool SubmitAudio(
        int sourceId,
        float[] samples,
        int channels,
        float sourceVolume,
        WinMmChannelRouting routing)
    {
        if (!IsReady || samples == null || samples.Length == 0 || channels <= 0)
            return false;

        output.Enqueue(
            sourceId,
            samples,
            channels,
            Mathf.Clamp(sourceVolume * masterLevel, 0f, 2f),
            rearLevel,
            routing,
            maximumQueuedAudioBlocks);
        return true;
    }

    [ContextMenu("Reconnect X4")]
    public void Reconnect()
    {
        TryOpenOutput();
    }

    [ContextMenu("Play Front / Rear Test")]
    public void PlayFourChannelTest()
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        if (!IsReady)
            TryOpenOutput();
        if (!IsReady)
            return;

        int sampleRate = Mathf.Max(8000, AudioSettings.outputSampleRate);
        const float toneSeconds = 0.22f;
        const float gapSeconds = 0.06f;
        int framesPerSection = Mathf.RoundToInt((toneSeconds + gapSeconds) * sampleRate);
        int toneFrames = Mathf.RoundToInt(toneSeconds * sampleRate);
        var samples = new float[framesPerSection * 4 * 4];

        for (int channel = 0; channel < 4; channel++)
        {
            int firstFrame = channel * framesPerSection;
            for (int frame = 0; frame < toneFrames; frame++)
            {
                float time = frame / (float)sampleRate;
                float fade = Mathf.Min(
                    Mathf.Clamp01(time / 0.015f),
                    Mathf.Clamp01((toneSeconds - time) / 0.025f));
                samples[(firstFrame + frame) * 4 + channel] =
                    Mathf.Sin(2f * Mathf.PI * (520f + channel * 110f) * time) *
                    0.18f * fade;
            }
        }

        output.Enqueue(
            int.MinValue + 1,
            samples,
            4,
            masterLevel,
            1f,
            WinMmChannelRouting.FrontAndRear,
            maximumQueuedAudioBlocks);
#endif
    }

    private void TryOpenOutput()
    {
        nextRetryTime = Time.unscaledTime + Mathf.Max(0.1f, retryIntervalSeconds);

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        output?.Dispose();
        output = null;

        IReadOnlyList<WinMmBufferedAudioOutput.DeviceInfo> devices =
            WinMmBufferedAudioOutput.GetAvailableDevices();
        WinMmBufferedAudioOutput.DeviceInfo? selected = SelectDevice(devices);
        if (!selected.HasValue)
        {
            WarnUnavailable(
                $"'{preferredDeviceNameContains}' speaker endpoint was not found.");
            return;
        }

        var newOutput = new WinMmBufferedAudioOutput();
        int sampleRate = Mathf.Max(8000, AudioSettings.outputSampleRate);
        if (!newOutput.Open(
                selected.Value,
                sampleRate,
                4,
                WinMmBufferedAudioOutput.QuadSpeakerMask,
                startupBufferMilliseconds,
                "X4 Vehicle Audio"))
        {
            newOutput.Dispose();
            WarnUnavailable(
                $"Windows rejected 4-channel output on '{selected.Value.Name}'.");
            return;
        }

        output = newOutput;
        warnedUnavailable = false;
        Debug.Log(
            $"[Vehicle Audio] Direct X4 route active: '{output.DeviceName}', " +
            $"4 channels, {sampleRate} Hz.",
            this);
#else
        WarnUnavailable("Direct X4 output is available only on Windows.");
#endif
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    private WinMmBufferedAudioOutput.DeviceInfo? SelectDevice(
        IReadOnlyList<WinMmBufferedAudioOutput.DeviceInfo> devices)
    {
        for (int i = 0; i < devices.Count; i++)
        {
            string name = devices[i].Name ?? string.Empty;
            if (name.IndexOf(preferredDeviceNameContains, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            if (name.IndexOf("SPDIF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("S/PDIF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Digital", StringComparison.OrdinalIgnoreCase) >= 0)
                continue;
            return devices[i];
        }
        return null;
    }
#endif

    private void WarnUnavailable(string reason)
    {
        if (warnedUnavailable)
            return;
        Debug.LogWarning($"[Vehicle Audio] {reason}", this);
        warnedUnavailable = true;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        foreach (ExternalSpeakerAudioCaptureFilter capture in captures.Values)
        {
            if (capture != null)
                capture.SetRoute(WinMmChannelRouting.FrontAndRear, false, false);
        }
        captures.Clear();
        output?.Dispose();
        output = null;
    }
}

[DisallowMultipleComponent]
public sealed class ExternalSpeakerAudioCaptureFilter : MonoBehaviour
{
    private ExternalSpeakerAudioOutputBackend backend;
    private AudioSource source;
    private int sourceId;
    private volatile bool enabledForExternalOutput;
    private volatile bool suppressUnityOutput;
    private volatile float cachedVolume = 1f;
    private volatile WinMmChannelRouting routing;

    internal void Configure(
        ExternalSpeakerAudioOutputBackend targetBackend,
        AudioSource targetSource,
        string categoryName,
        WinMmChannelRouting targetRouting)
    {
        backend = targetBackend;
        source = targetSource;
        sourceId = GetInstanceID();
        routing = targetRouting;
        CacheSourceVolume();
    }

    internal void SetRoute(
        WinMmChannelRouting targetRouting,
        bool enabled,
        bool suppressUnity)
    {
        routing = targetRouting;
        enabledForExternalOutput = enabled;
        suppressUnityOutput = suppressUnity;
    }

    private void Update()
    {
        CacheSourceVolume();
    }

    private void CacheSourceVolume()
    {
        if (source != null)
            cachedVolume = source.volume;
    }

    private void OnAudioFilterRead(float[] data, int channels)
    {
        if (!enabledForExternalOutput || backend == null)
            return;

        bool submitted = backend.SubmitAudio(
            sourceId,
            data,
            channels,
            cachedVolume,
            routing);

        if (submitted && suppressUnityOutput)
            Array.Clear(data, 0, data.Length);
    }
}
