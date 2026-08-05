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
    [Tooltip("External Speakers는 X4로, Quest 3는 Unity 기본 출력 장치로 재생합니다.")]
    public VehicleAudioOutput output = VehicleAudioOutput.ExternalSpeakers;

    [Tooltip("외부 4채널 스피커에서 사용할 채널입니다.")]
    public ExternalSpeakerZone externalSpeakerZone = ExternalSpeakerZone.FrontAndRear;
}

[Serializable]
public sealed class AdditionalVehicleAudioRoute
{
    public string categoryName = "Additional Vehicle Sound";
    public AudioSource source;
    public VehicleSoundRoute route = new VehicleSoundRoute();
}

/// <summary>
/// NWH 차량 AudioSource를 복제하지 않고 원본 오디오 블록을 X4로 전달합니다.
/// Alert와 Video는 이 컴포넌트를 거치지 않고 Unity 기본 출력(Quest)으로 갑니다.
/// </summary>
[DefaultExecutionOrder(110)]
[DisallowMultipleComponent]
[RequireComponent(typeof(VehicleController))]
[AddComponentMenu("Audio/Vehicle Audio Routing Controller")]
public sealed class VehicleAudioRoutingController : MonoBehaviour
{
    [Header("Vehicle")]
    [SerializeField] private VehicleController vehicleController;

    [Header("NWH Vehicle Sound Routes")]
    public VehicleSoundRoute engine = External(ExternalSpeakerZone.FrontAndRear);
    public VehicleSoundRoute exhaustAndTurbo = External(ExternalSpeakerZone.FrontAndRear);
    public VehicleSoundRoute transmission = External(ExternalSpeakerZone.FrontAndRear);
    public VehicleSoundRoute roadAndSuspension = External(ExternalSpeakerZone.FrontAndRear);
    public VehicleSoundRoute blinker = External(ExternalSpeakerZone.Front);
    public VehicleSoundRoute horn = External(ExternalSpeakerZone.Front);
    public VehicleSoundRoute reverseBeep = External(ExternalSpeakerZone.Rear);
    public VehicleSoundRoute crash = External(ExternalSpeakerZone.FrontAndRear);
    public VehicleSoundRoute airBrake = External(ExternalSpeakerZone.Rear);

    [Header("Optional Additional Vehicle Sounds")]
    public List<AdditionalVehicleAudioRoute> additionalSources =
        new List<AdditionalVehicleAudioRoute>();

    [Header("External 4-Channel Speakers")]
    [Tooltip("Windows 출력 장치 이름에 포함된 문자열입니다. SPDIF는 자동 제외됩니다.")]
    public string externalDeviceNameContains = "Sound Blaster X4";

    [Range(0f, 2f)]
    [Tooltip("X4로 보내는 전체 차량음 크기입니다.")]
    public float externalOutputLevel = 1f;

    [Range(0f, 4f)]
    [Tooltip("뒤 스피커 채널의 추가 게인입니다.")]
    public float rearSpeakerLevel = 2f;

    [Range(20, 120)]
    [Tooltip("X4 USB 출력 안정화 버퍼입니다. 끊기지 않으면 30 ms를 권장합니다.")]
    public int externalAudioPrebufferMilliseconds = 30;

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
        public string categoryName;
        public AudioSource source;
        public VehicleSoundRoute route;
        public bool originalMute;
    }

    private readonly List<SourceBinding> bindings = new List<SourceBinding>();
    private ExternalSpeakerAudioOutputBackend externalBackend;
    private bool routesBuilt;
    private bool warnedExternalUnavailable;

    private static VehicleSoundRoute External(ExternalSpeakerZone zone)
    {
        return new VehicleSoundRoute
        {
            output = VehicleAudioOutput.ExternalSpeakers,
            externalSpeakerZone = zone
        };
    }

    private void Reset()
    {
        vehicleController = GetComponent<VehicleController>();
    }

    private void Awake()
    {
        if (vehicleController == null)
            vehicleController = GetComponent<VehicleController>();
    }

    private void OnEnable()
    {
        if (vehicleController == null)
            vehicleController = GetComponent<VehicleController>();

        if (vehicleController != null)
            vehicleController.onVehicleInitialized.AddListener(OnVehicleInitialized);
    }

    private void Start()
    {
        TryBuildRoutes();
    }

    private void LateUpdate()
    {
        if (!routesBuilt)
        {
            TryBuildRoutes();
            return;
        }

        ConfigureExternalBackend();
        for (int i = 0; i < bindings.Count; i++)
            ApplyRoute(bindings[i]);

        if (!ExternalDeviceReady && !warnedExternalUnavailable && logRoutingWarnings)
        {
            Debug.LogWarning(
                "[Vehicle Audio] Sound Blaster X4가 준비되지 않았습니다. " +
                "차량음은 장치가 연결될 때까지 Unity 기본 출력으로 임시 재생됩니다.",
                this);
            warnedExternalUnavailable = true;
        }
        else if (ExternalDeviceReady)
        {
            warnedExternalUnavailable = false;
        }
    }

    private void OnDisable()
    {
        if (vehicleController != null)
            vehicleController.onVehicleInitialized.RemoveListener(OnVehicleInitialized);

        RestoreSources();
    }

    private void OnDestroy()
    {
        RestoreSources();
    }

    private void OnValidate()
    {
        externalOutputLevel = Mathf.Clamp(externalOutputLevel, 0f, 2f);
        rearSpeakerLevel = Mathf.Clamp(rearSpeakerLevel, 0f, 4f);
        externalAudioPrebufferMilliseconds = Mathf.Clamp(
            externalAudioPrebufferMilliseconds,
            20,
            120);
    }

    private void OnVehicleInitialized()
    {
        TryBuildRoutes();
    }

    private void TryBuildRoutes()
    {
        if (routesBuilt || !isActiveAndEnabled || vehicleController == null ||
            !vehicleController.IsInitialized)
        {
            return;
        }

        ConfigureExternalBackend();
        var sound = vehicleController.soundManager;

        Add("Engine Running", sound.engineRunningComponent, engine);
        Add("Engine Start Stop", sound.engineStartStopComponent, engine);
        Add("Engine Fan", sound.engineFanComponent, engine);
        Add("Exhaust Pop", sound.exhaustPopComponent, exhaustAndTurbo);
        Add("Turbo Flutter", sound.turboFlutterComponent, exhaustAndTurbo);
        Add("Turbo Whistle", sound.turboWhistleComponent, exhaustAndTurbo);
        Add("Transmission Whine", sound.transmissionWhineComponent, transmission);
        Add("Gear Change", sound.gearChangeComponent, transmission);
        Add("Wheel Skid", sound.wheelSkidComponent, roadAndSuspension);
        Add("Wheel Tire Noise", sound.wheelTireNoiseComponent, roadAndSuspension);
        Add("Suspension Bump", sound.suspensionBumpComponent, roadAndSuspension);
        Add("Blinker", sound.blinkerComponent, blinker);
        Add("Horn", sound.hornComponent, horn);
        Add("Reverse Beep", sound.reverseBeepComponent, reverseBeep);
        Add("Crash", sound.crashComponent, crash);
        Add("Air Brake", sound.airBrakeComponent, airBrake);

        for (int i = 0; i < additionalSources.Count; i++)
        {
            AdditionalVehicleAudioRoute additional = additionalSources[i];
            if (additional == null || additional.source == null || additional.route == null)
                continue;

            Add(
                string.IsNullOrWhiteSpace(additional.categoryName)
                    ? $"Additional Vehicle Sound {i + 1}"
                    : additional.categoryName,
                additional.source,
                additional.route);
        }

        routesBuilt = true;
    }

    private void Add(string name, SoundComponent component, VehicleSoundRoute route)
    {
        if (component != null)
            Add(name, component.source, route);
    }

    private void Add(string name, AudioSource source, VehicleSoundRoute route)
    {
        if (source == null || route == null || IsAlreadyBound(source))
            return;

        bindings.Add(new SourceBinding
        {
            categoryName = name,
            source = source,
            route = route,
            originalMute = source.mute
        });

        externalBackend.RegisterSource(name, source, ToNativeRoute(route.externalSpeakerZone));
        ApplyRoute(bindings[bindings.Count - 1]);
    }

    private bool IsAlreadyBound(AudioSource source)
    {
        for (int i = 0; i < bindings.Count; i++)
        {
            if (bindings[i].source == source)
                return true;
        }
        return false;
    }

    private void ApplyRoute(SourceBinding binding)
    {
        if (binding.source == null || binding.route == null)
            return;

        VehicleAudioOutput output = binding.route.output;
        bool external = output == VehicleAudioOutput.ExternalSpeakers ||
                        output == VehicleAudioOutput.ExternalSpeakersAndQuest3;
        bool quest = output == VehicleAudioOutput.Quest3 ||
                     output == VehicleAudioOutput.ExternalSpeakersAndQuest3;
        bool muted = output == VehicleAudioOutput.Mute;

        binding.source.mute = muted;
        externalBackend.ConfigureSource(
            binding.source,
            ToNativeRoute(binding.route.externalSpeakerZone),
            external && !muted,
            suppressUnityOutput: external && !quest && !muted);
    }

    private static WinMmChannelRouting ToNativeRoute(ExternalSpeakerZone zone)
    {
        switch (zone)
        {
            case ExternalSpeakerZone.Front:
                return WinMmChannelRouting.Front;
            case ExternalSpeakerZone.Rear:
                return WinMmChannelRouting.Rear;
            default:
                return WinMmChannelRouting.FrontAndRear;
        }
    }

    private void ConfigureExternalBackend()
    {
        if (externalBackend == null)
            externalBackend = ExternalSpeakerAudioOutputBackend.GetOrCreate();

        externalBackend.Configure(
            externalDeviceNameContains,
            externalAudioPrebufferMilliseconds,
            externalOutputLevel,
            rearSpeakerLevel);
    }

    private void RestoreSources()
    {
        for (int i = 0; i < bindings.Count; i++)
        {
            SourceBinding binding = bindings[i];
            if (binding.source == null)
                continue;

            if (externalBackend != null)
                externalBackend.UnregisterSource(binding.source);
            binding.source.mute = binding.originalMute;
        }

        bindings.Clear();
        routesBuilt = false;
    }

    public void ReconnectExternalSpeakerDevice()
    {
        ConfigureExternalBackend();
        externalBackend.Reconnect();
    }

    public void PlayExternalSpeakerTest()
    {
        ConfigureExternalBackend();
        externalBackend.PlayFourChannelTest();
    }
}
