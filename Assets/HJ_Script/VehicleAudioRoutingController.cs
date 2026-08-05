using System;
using System.Collections.Generic;
using NWH.VehiclePhysics2;
using NWH.VehiclePhysics2.Sound.SoundComponents;
using UnityEngine;

public enum VehicleAudioOutput
{
    ExternalSpeakers,
    Quest3,
    ExternalSpeakersAndQuest3,
    Mute
}

public enum ExternalSpeakerZone
{
    Front,
    Rear,
    FrontAndRear,
    VehiclePosition
}

[Serializable]
public sealed class VehicleSoundRoute
{
    [Tooltip("차량음의 출력 위치입니다.")]
    public VehicleAudioOutput output = VehicleAudioOutput.ExternalSpeakers;

    [Tooltip("외부 4채널 스피커에서 사용할 영역입니다.")]
    public ExternalSpeakerZone externalSpeakerZone =
        ExternalSpeakerZone.FrontAndRear;
}

/// <summary>
/// Routes NWH vehicle sounds to the X4. Alert and video audio remain on
/// Unity's default output, which is the Quest headset in this project.
/// </summary>
[DefaultExecutionOrder(110)]
[DisallowMultipleComponent]
[RequireComponent(typeof(VehicleController))]
[AddComponentMenu("Audio/Vehicle Audio Routing Controller")]
public sealed class VehicleAudioRoutingController : MonoBehaviour
{
    [Header("Vehicle")]
    [SerializeField] private VehicleController vehicleController;

    [Header("Minimal Vehicle Sound Route")]
    public VehicleSoundRoute engine = External(ExternalSpeakerZone.FrontAndRear);

    [Header("External 4-Channel Speakers")]
    [Tooltip("Windows 출력 장치 이름에 포함된 문자열입니다.")]
    public string externalDeviceNameContains = "Sound Blaster X4";

    [Range(0f, 2f)] public float externalOutputLevel = 1f;
    [Range(0f, 4f)] public float rearSpeakerLevel = 2f;
    [Tooltip("X4 끊김 방지 버퍼입니다. 기본 80ms를 권장합니다.")]
    [Range(20, 120)] public int externalAudioPrebufferMilliseconds = 80;

    [Header("Diagnostics")]
    public bool logRoutingWarnings = true;

    public int BoundSourceCount => bindings.Count;
    public bool ExternalDeviceReady =>
        externalBackend != null && externalBackend.IsReady;
    public string ActiveExternalDeviceName => ExternalDeviceReady
        ? externalBackend.ActiveDeviceName
        : string.Empty;

    private sealed class SourceBinding
    {
        public AudioSource source;
        public VehicleSoundRoute route;
        public bool originalMute;
    }

    private sealed class MutedSource
    {
        public AudioSource source;
        public bool originalMute;
    }

    private readonly List<SourceBinding> bindings = new();
    private readonly List<MutedSource> mutedNwhSources = new();
    private ExternalSpeakerAudioOutputBackend externalBackend;
    private bool routesBuilt;
    private bool warnedExternalUnavailable;
    private string appliedDeviceName;
    private int appliedPrebuffer = -1;
    private float appliedOutputLevel = -1f;
    private float appliedRearLevel = -1f;

    private static VehicleSoundRoute External(ExternalSpeakerZone zone) =>
        new()
        {
            output = VehicleAudioOutput.ExternalSpeakers,
            externalSpeakerZone = zone
        };

    private void Awake()
    {
        if (vehicleController == null)
            vehicleController = GetComponent<VehicleController>();
    }

    private void OnEnable()
    {
        if (vehicleController == null)
            vehicleController = GetComponent<VehicleController>();
        vehicleController?.onVehicleInitialized.AddListener(TryBuildRoutes);
    }

    private void Start() => TryBuildRoutes();

    private void LateUpdate()
    {
        if (!routesBuilt)
            TryBuildRoutes();
        if (!routesBuilt)
            return;

        ConfigureBackendIfChanged();
        for (int i = 0; i < bindings.Count; i++)
            ApplyRoute(bindings[i]);

        if (ExternalDeviceReady)
        {
            warnedExternalUnavailable = false;
        }
        else if (!warnedExternalUnavailable && logRoutingWarnings)
        {
            Debug.LogWarning(
                "[Vehicle Audio] X4 not found. Vehicle audio remains muted on Quest.",
                this);
            warnedExternalUnavailable = true;
        }
    }

    private void OnDisable()
    {
        vehicleController?.onVehicleInitialized.RemoveListener(TryBuildRoutes);
        RestoreSources();
    }

    private void OnDestroy() => RestoreSources();

    private void OnValidate()
    {
        externalOutputLevel = Mathf.Clamp(externalOutputLevel, 0f, 2f);
        rearSpeakerLevel = Mathf.Clamp(rearSpeakerLevel, 0f, 4f);
        externalAudioPrebufferMilliseconds = Mathf.Clamp(
            externalAudioPrebufferMilliseconds,
            20,
            120);
    }

    private void TryBuildRoutes()
    {
        if (routesBuilt || !isActiveAndEnabled || vehicleController == null ||
            !vehicleController.IsInitialized)
        {
            return;
        }

        ConfigureBackendIfChanged();
        var sound = vehicleController.soundManager;
        // One continuous engine stream keeps the X4 path predictable and
        // cheap. Add a source below only when that sound is actually needed.
        AudioSource engineSource = sound.engineRunningComponent?.source;
        Add(engineSource, engine);
        if (engineSource != null)
            MuteOtherNwhSources(sound, engineSource);

        // NWH raises its initialized event before creating AudioSources.
        // LateUpdate retries until the sources exist.
        routesBuilt = bindings.Count > 0;
    }

    private void MuteOtherNwhSources(
        NWH.VehiclePhysics2.Sound.SoundManager sound,
        AudioSource externalEngineSource)
    {
        MuteContainer(sound.engineSourceGO, externalEngineSource);
        MuteContainer(sound.exhaustSourceGO, externalEngineSource);
        MuteContainer(sound.transmissionSourceGO, externalEngineSource);
        MuteContainer(sound.crashSourceGO, externalEngineSource);
        MuteContainer(sound.otherSourceGO, externalEngineSource);
    }

    private void MuteContainer(GameObject container, AudioSource exception)
    {
        if (container == null)
            return;

        AudioSource[] sources =
            container.GetComponentsInChildren<AudioSource>(true);
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source == null || source == exception)
                continue;

            mutedNwhSources.Add(new MutedSource
            {
                source = source,
                originalMute = source.mute
            });
            source.mute = true;
        }
    }

    private void Add(SoundComponent component, VehicleSoundRoute route)
    {
        if (component?.source != null)
            Add(component.source, route);
    }

    private void Add(AudioSource source, VehicleSoundRoute route)
    {
        if (source == null || route == null)
            return;
        for (int i = 0; i < bindings.Count; i++)
        {
            if (bindings[i].source == source)
                return;
        }

        var binding = new SourceBinding
        {
            source = source,
            route = route,
            originalMute = source.mute
        };
        bindings.Add(binding);
        externalBackend.RegisterSource(source, ToNativeRoute(route.externalSpeakerZone));
        ApplyRoute(binding);
    }

    private void ApplyRoute(SourceBinding binding)
    {
        if (binding.source == null || binding.route == null)
            return;

        VehicleAudioOutput output = binding.route.output;
        bool external = output is VehicleAudioOutput.ExternalSpeakers or
            VehicleAudioOutput.ExternalSpeakersAndQuest3;
        bool quest = output is VehicleAudioOutput.Quest3 or
            VehicleAudioOutput.ExternalSpeakersAndQuest3;
        bool muted = output == VehicleAudioOutput.Mute;

        binding.source.mute = muted;
        externalBackend.ConfigureSource(
            binding.source,
            ToNativeRoute(binding.route.externalSpeakerZone),
            external && !muted,
            external && !quest && !muted,
            binding.source.volume);
    }

    private static WinMmChannelRouting ToNativeRoute(ExternalSpeakerZone zone) =>
        zone switch
        {
            ExternalSpeakerZone.Front => WinMmChannelRouting.Front,
            ExternalSpeakerZone.Rear => WinMmChannelRouting.Rear,
            _ => WinMmChannelRouting.FrontAndRear
        };

    private void ConfigureBackendIfChanged(bool force = false)
    {
        if (externalBackend == null)
        {
            externalBackend = ExternalSpeakerAudioOutputBackend.GetOrCreate();
            force = true;
        }

        string device = string.IsNullOrWhiteSpace(externalDeviceNameContains)
            ? "Sound Blaster X4"
            : externalDeviceNameContains.Trim();
        if (!force && appliedDeviceName == device &&
            appliedPrebuffer == externalAudioPrebufferMilliseconds &&
            Mathf.Approximately(appliedOutputLevel, externalOutputLevel) &&
            Mathf.Approximately(appliedRearLevel, rearSpeakerLevel))
        {
            return;
        }

        externalBackend.Configure(
            device,
            externalAudioPrebufferMilliseconds,
            externalOutputLevel,
            rearSpeakerLevel);
        appliedDeviceName = device;
        appliedPrebuffer = externalAudioPrebufferMilliseconds;
        appliedOutputLevel = externalOutputLevel;
        appliedRearLevel = rearSpeakerLevel;
    }

    private void RestoreSources()
    {
        for (int i = 0; i < bindings.Count; i++)
        {
            SourceBinding binding = bindings[i];
            if (binding.source == null)
                continue;
            externalBackend?.UnregisterSource(binding.source);
            binding.source.mute = binding.originalMute;
        }
        bindings.Clear();

        for (int i = 0; i < mutedNwhSources.Count; i++)
        {
            MutedSource muted = mutedNwhSources[i];
            if (muted.source != null)
                muted.source.mute = muted.originalMute;
        }
        mutedNwhSources.Clear();
        routesBuilt = false;
    }

    public void ReconnectExternalSpeakerDevice()
    {
        ConfigureBackendIfChanged(true);
        externalBackend.Reconnect();
    }

    public void PlayExternalSpeakerTest()
    {
        ConfigureBackendIfChanged(true);
        externalBackend.PlayFourChannelTest();
    }
}
