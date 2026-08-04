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

public enum ExternalSpeakerRoutingMode
{
    DirectQuadChannels,
    SpatialPanning
}

[Serializable]
public sealed class VehicleSoundRoute
{
    [Tooltip("Physical output target. Quest 3 requires a component that implements IQuestAudioOutputBackend.")]
    public VehicleAudioOutput output = VehicleAudioOutput.ExternalSpeakers;

    [Tooltip("Speaker area used when this sound is sent to the external Quad speakers.")]
    public ExternalSpeakerZone externalSpeakerZone = ExternalSpeakerZone.FrontAndRear;
}

[Serializable]
public sealed class AdditionalVehicleAudioRoute
{
    [Tooltip("A readable name used in diagnostics and by a future Quest audio backend.")]
    public string categoryName = "Notification";

    [Tooltip("Add any non-NWH AudioSource here, such as a warning or feedback sound.")]
    public AudioSource source;

    public VehicleSoundRoute route = new VehicleSoundRoute
    {
        output = VehicleAudioOutput.Quest3,
        externalSpeakerZone = ExternalSpeakerZone.Front
    };
}

/// <summary>
/// Optional backend contract for routing audio to a second physical device such as Quest 3.
/// Unity's built-in AudioSource can only use the process-wide output device, so a Wwise,
/// native-plugin, or Quest-side streaming bridge must implement this interface.
/// </summary>
public interface IQuestAudioOutputBackend
{
    bool IsReady { get; }
    void RegisterSource(string categoryName, AudioSource source);
    void SetSourceOutputEnabled(AudioSource source, bool enabled);
    void UnregisterSource(AudioSource source);
}

[DefaultExecutionOrder(110)]
[DisallowMultipleComponent]
[RequireComponent(typeof(VehicleController))]
[AddComponentMenu("Audio/Vehicle Audio Routing Controller")]
public sealed class VehicleAudioRoutingController : MonoBehaviour
{
    [Header("References")]
    [SerializeField]
    private VehicleController vehicleController;

    [Tooltip("Optional. If empty, the active enabled AudioListener is found automatically.")]
    [SerializeField]
    private AudioListener listenerOverride;

    [Tooltip("Optional. Must implement IQuestAudioOutputBackend. Leave empty until the Quest audio bridge is added.")]
    [SerializeField]
    private MonoBehaviour questOutputBackend;

    [Header("NWH Sound Routes")]
    public VehicleSoundRoute engine = CreateExternalRoute(ExternalSpeakerZone.FrontAndRear);
    public VehicleSoundRoute exhaustAndTurbo = CreateExternalRoute(ExternalSpeakerZone.FrontAndRear);
    public VehicleSoundRoute transmission = CreateExternalRoute(ExternalSpeakerZone.FrontAndRear);
    public VehicleSoundRoute roadAndSuspension = CreateExternalRoute(ExternalSpeakerZone.FrontAndRear);
    public VehicleSoundRoute blinker = CreateExternalRoute(ExternalSpeakerZone.Front);
    public VehicleSoundRoute horn = CreateExternalRoute(ExternalSpeakerZone.Front);
    public VehicleSoundRoute reverseBeep = CreateExternalRoute(ExternalSpeakerZone.Rear);
    public VehicleSoundRoute crash = CreateExternalRoute(ExternalSpeakerZone.FrontAndRear);
    public VehicleSoundRoute airBrake = CreateExternalRoute(ExternalSpeakerZone.Rear);

    [Header("Additional Sources")]
    [Tooltip("Use this for future notification, warning, or feedback AudioSources.")]
    public List<AdditionalVehicleAudioRoute> additionalSources = new List<AdditionalVehicleAudioRoute>();

    [Header("External Quad Speaker Routing")]
    [Tooltip("Direct Quad Channels explicitly writes Front to channels 1/2 and Rear to channels 3/4. Spatial Panning uses Unity's 3D speaker panner.")]
    public ExternalSpeakerRoutingMode externalSpeakerRoutingMode = ExternalSpeakerRoutingMode.DirectQuadChannels;

    [Tooltip("Virtual distance in front of and behind the listener. This controls Quad panning, not loudness.")]
    [Min(0.1f)]
    public float speakerAnchorDistance = 1f;

    [Tooltip("Rear channel gain. Values above 1 boost weak rear hardware outputs, but excessive gain can cause distortion.")]
    [Range(0f, 4f)]
    public float rearSpeakerLevel = 1f;

    [Tooltip("Stereo/multichannel spread used by the virtual output sources. Zero is the clearest Front/Rear separation.")]
    [Range(0f, 360f)]
    public float speakerSpreadDegrees;

    [Header("Quest Fallback")]
    [Tooltip("If a Quest route is selected but no Quest backend is ready, keep the sound audible on the external speakers.")]
    public bool fallbackToExternalSpeakers = true;

    [Header("Diagnostics")]
    public bool logRoutingWarnings = true;

    public AudioSpeakerMode ActiveSpeakerMode => AudioSettings.GetConfiguration().speakerMode;
    public bool IsQuadOutputActive => ActiveSpeakerMode == AudioSpeakerMode.Quad;
    public bool HasActiveListener => activeListener != null && activeListener.isActiveAndEnabled;
    public int BoundSourceCount => bindings.Count;
    public bool QuestBackendReady => GetQuestBackend() != null && GetQuestBackend().IsReady;
    public bool HasQuestRoutes => CountQuestRoutes() > 0;

    private sealed class SourceBinding
    {
        public string categoryName;
        public AudioSource original;
        public AudioSource frontOutput;
        public AudioSource rearOutput;
        public VehicleSoundRoute route;
        public bool originalMute;
        public bool questWasEnabled;
    }

    private readonly List<SourceBinding> bindings = new List<SourceBinding>();
    private readonly Dictionary<AudioClip, AudioClip> frontQuadClips = new Dictionary<AudioClip, AudioClip>();
    private readonly Dictionary<AudioClip, AudioClip> rearQuadClips = new Dictionary<AudioClip, AudioClip>();
    private readonly HashSet<AudioClip> failedQuadClips = new HashSet<AudioClip>();
    private AudioListener activeListener;
    private Transform outputRoot;
    private float appliedRearSpeakerLevel = float.NaN;
    private bool routesBuilt;
    private bool warnedAboutMissingListener;
    private bool warnedAboutQuestBackend;

    private static VehicleSoundRoute CreateExternalRoute(ExternalSpeakerZone zone)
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

    private void OnDisable()
    {
        if (vehicleController != null)
            vehicleController.onVehicleInitialized.RemoveListener(OnVehicleInitialized);

        RestoreOriginalSourcesAndClear();
    }

    private void OnDestroy()
    {
        RestoreOriginalSourcesAndClear();
        DestroyGeneratedQuadClips();
    }

    private void OnValidate()
    {
        speakerAnchorDistance = Mathf.Max(0.1f, speakerAnchorDistance);
        rearSpeakerLevel = Mathf.Clamp(rearSpeakerLevel, 0f, 4f);
        speakerSpreadDegrees = Mathf.Clamp(speakerSpreadDegrees, 0f, 360f);
    }

    private void LateUpdate()
    {
        if (!routesBuilt)
        {
            TryBuildRoutes();
            return;
        }

        RefreshActiveListener();
        RefreshRearQuadClipGain();
        IQuestAudioOutputBackend questBackend = GetQuestBackend();
        bool questReady = questBackend != null && questBackend.IsReady;

        for (int i = 0; i < bindings.Count; i++)
            UpdateBinding(bindings[i], questBackend, questReady);

        WarnAboutUnavailableRouting(questReady);
    }

    public void RebuildRoutes()
    {
        RestoreOriginalSourcesAndClear();
        TryBuildRoutes();
    }

    private void OnVehicleInitialized()
    {
        RebuildRoutes();
    }

    private void TryBuildRoutes()
    {
        if (routesBuilt || !isActiveAndEnabled || vehicleController == null || !vehicleController.IsInitialized)
            return;

        RestoreOriginalSourcesAndClear();
        RefreshActiveListener();
        CreateOutputRoot();

        var sound = vehicleController.soundManager;

        AddBinding("Engine Running", sound.engineRunningComponent, engine);
        AddBinding("Engine Start Stop", sound.engineStartStopComponent, engine);
        AddBinding("Engine Fan", sound.engineFanComponent, engine);

        AddBinding("Exhaust Pop", sound.exhaustPopComponent, exhaustAndTurbo);
        AddBinding("Turbo Flutter", sound.turboFlutterComponent, exhaustAndTurbo);
        AddBinding("Turbo Whistle", sound.turboWhistleComponent, exhaustAndTurbo);

        AddBinding("Transmission Whine", sound.transmissionWhineComponent, transmission);
        AddBinding("Gear Change", sound.gearChangeComponent, transmission);

        AddBinding("Wheel Skid", sound.wheelSkidComponent, roadAndSuspension);
        AddBinding("Wheel Tire Noise", sound.wheelTireNoiseComponent, roadAndSuspension);
        AddBinding("Suspension Bump", sound.suspensionBumpComponent, roadAndSuspension);

        AddBinding("Blinker", sound.blinkerComponent, blinker);
        AddBinding("Horn", sound.hornComponent, horn);
        AddBinding("Reverse Beep", sound.reverseBeepComponent, reverseBeep);
        AddBinding("Crash", sound.crashComponent, crash);
        AddBinding("Air Brake", sound.airBrakeComponent, airBrake);

        for (int i = 0; i < additionalSources.Count; i++)
        {
            AdditionalVehicleAudioRoute additional = additionalSources[i];
            if (additional == null || additional.source == null || additional.route == null)
                continue;

            string routeName = string.IsNullOrWhiteSpace(additional.categoryName)
                ? $"Additional Source {i + 1}"
                : additional.categoryName;
            AddBinding(routeName, additional.source, additional.route);
        }

        routesBuilt = true;
        warnedAboutMissingListener = false;
        warnedAboutQuestBackend = false;
    }

    private void AddBinding(string categoryName, SoundComponent component, VehicleSoundRoute route)
    {
        if (component == null || component.source == null)
            return;

        AddBinding(categoryName, component.source, route);
    }

    private void AddBinding(string categoryName, AudioSource original, VehicleSoundRoute route)
    {
        if (original == null || route == null || AlreadyBound(original))
            return;

        var binding = new SourceBinding
        {
            categoryName = categoryName,
            original = original,
            route = route,
            originalMute = original.mute
        };

        binding.frontOutput = CreateOutputSource(categoryName + " - Front", original);
        binding.rearOutput = CreateOutputSource(categoryName + " - Rear", original);
        original.mute = true;
        bindings.Add(binding);

        IQuestAudioOutputBackend backend = GetQuestBackend();
        if (backend != null)
            backend.RegisterSource(categoryName, original);
    }

    private bool AlreadyBound(AudioSource source)
    {
        for (int i = 0; i < bindings.Count; i++)
        {
            if (bindings[i].original == source)
                return true;
        }

        return false;
    }

    private AudioSource CreateOutputSource(string objectName, AudioSource template)
    {
        var outputObject = new GameObject(objectName);
        outputObject.transform.SetParent(outputRoot, false);

        AudioSource output = outputObject.AddComponent<AudioSource>();
        CopySourceSettings(template, output);
        output.playOnAwake = false;
        output.mute = false;
        output.spatialBlend = 1f;
        output.spatialize = false;
        output.dopplerLevel = 0f;
        output.spread = speakerSpreadDegrees;
        output.rolloffMode = AudioRolloffMode.Linear;
        output.minDistance = Mathf.Max(2f, speakerAnchorDistance + 0.5f);
        output.maxDistance = output.minDistance + 1f;
        return output;
    }

    private static void CopySourceSettings(AudioSource source, AudioSource destination)
    {
        destination.outputAudioMixerGroup = source.outputAudioMixerGroup;
        destination.bypassEffects = source.bypassEffects;
        destination.bypassListenerEffects = source.bypassListenerEffects;
        destination.bypassReverbZones = source.bypassReverbZones;
        destination.priority = source.priority;
        destination.volume = source.volume;
        destination.pitch = source.pitch;
        destination.panStereo = source.panStereo;
        destination.reverbZoneMix = source.reverbZoneMix;
        destination.ignoreListenerVolume = source.ignoreListenerVolume;
        destination.ignoreListenerPause = source.ignoreListenerPause;
        destination.velocityUpdateMode = source.velocityUpdateMode;
        destination.spatializePostEffects = source.spatializePostEffects;
        destination.loop = source.loop;
        destination.clip = source.clip;
    }

    private void UpdateBinding(
        SourceBinding binding,
        IQuestAudioOutputBackend questBackend,
        bool questReady
    )
    {
        if (binding.original == null)
            return;

        binding.original.mute = true;

        bool wantsQuest = WantsQuest(binding.route.output);
        bool questEnabled = wantsQuest && questReady;
        if (questBackend != null && binding.questWasEnabled != questEnabled)
        {
            questBackend.SetSourceOutputEnabled(binding.original, questEnabled);
            binding.questWasEnabled = questEnabled;
        }

        bool externalEnabled = WantsExternal(binding.route.output) ||
                               (wantsQuest && !questReady && fallbackToExternalSpeakers);

        bool useFront = externalEnabled &&
                        (binding.route.externalSpeakerZone == ExternalSpeakerZone.Front ||
                         binding.route.externalSpeakerZone == ExternalSpeakerZone.FrontAndRear ||
                         binding.route.externalSpeakerZone == ExternalSpeakerZone.VehiclePosition);

        bool useRear = externalEnabled &&
                       (binding.route.externalSpeakerZone == ExternalSpeakerZone.Rear ||
                        binding.route.externalSpeakerZone == ExternalSpeakerZone.FrontAndRear);

        UpdateOutputPosition(binding, binding.frontOutput, true);
        UpdateOutputPosition(binding, binding.rearOutput, false);
        SynchronizeOutput(binding, binding.frontOutput, useFront, 1f, true);
        SynchronizeOutput(binding, binding.rearOutput, useRear, rearSpeakerLevel, false);
    }

    private void UpdateOutputPosition(SourceBinding binding, AudioSource output, bool isFront)
    {
        if (output == null)
            return;

        output.spread = speakerSpreadDegrees;
        output.minDistance = Mathf.Max(2f, speakerAnchorDistance + 0.5f);
        output.maxDistance = output.minDistance + 1f;

        if (binding.route.externalSpeakerZone == ExternalSpeakerZone.VehiclePosition)
        {
            output.transform.position = binding.original.transform.position;
            return;
        }

        if (activeListener != null)
        {
            float direction = isFront ? 1f : -1f;
            output.transform.position = activeListener.transform.position +
                                        activeListener.transform.forward * speakerAnchorDistance * direction;
        }
        else
        {
            float direction = isFront ? 1f : -1f;
            output.transform.position = transform.position + transform.forward * speakerAnchorDistance * direction;
        }
    }

    private void SynchronizeOutput(
        SourceBinding binding,
        AudioSource output,
        bool shouldPlay,
        float level,
        bool isFront
    )
    {
        if (output == null || binding.original == null)
            return;

        AudioSource original = binding.original;
        bool useDirectQuadChannels =
            externalSpeakerRoutingMode == ExternalSpeakerRoutingMode.DirectQuadChannels &&
            binding.route.externalSpeakerZone != ExternalSpeakerZone.VehiclePosition;

        AudioClip desiredClip = original.clip;
        if (useDirectQuadChannels && original.clip != null)
        {
            AudioClip quadClip = GetOrCreateQuadClip(original.clip, isFront);
            if (quadClip != null)
                desiredClip = quadClip;
            else
                useDirectQuadChannels = false;
        }

        output.outputAudioMixerGroup = original.outputAudioMixerGroup;
        output.volume = useDirectQuadChannels
            ? original.volume
            : original.volume * Mathf.Clamp01(level);
        output.pitch = original.pitch;
        output.loop = original.loop;
        output.priority = original.priority;
        output.panStereo = 0f;
        output.spatialBlend = useDirectQuadChannels ? 0f : 1f;
        output.spatialize = false;
        output.dopplerLevel = 0f;

        if (output.clip != desiredClip)
        {
            if (output.isPlaying)
                output.Stop();

            output.clip = desiredClip;
        }

        if (!shouldPlay || !original.isPlaying || desiredClip == null)
        {
            if (output.isPlaying)
                output.Stop();
            return;
        }

        if (!output.isPlaying)
        {
            output.clip = desiredClip;
            SetTimeSamplesSafely(output, original.timeSamples);
            output.Play();
        }
    }

    private AudioClip GetOrCreateQuadClip(AudioClip source, bool isFront)
    {
        Dictionary<AudioClip, AudioClip> cache = isFront ? frontQuadClips : rearQuadClips;
        if (cache.TryGetValue(source, out AudioClip cachedClip) && cachedClip != null)
            return cachedClip;

        if (failedQuadClips.Contains(source))
            return null;

        if (source.loadState == AudioDataLoadState.Unloaded)
            source.LoadAudioData();

        if (source.loadState == AudioDataLoadState.Loading)
            return null;

        if (source.loadState != AudioDataLoadState.Loaded || source.samples <= 0 || source.channels <= 0)
        {
            MarkQuadConversionFailed(source, "audio data is not loaded");
            return null;
        }

        int sourceChannels = source.channels;
        int sourceSampleCount = source.samples * sourceChannels;
        var sourceData = new float[sourceSampleCount];
        if (!source.GetData(sourceData, 0))
        {
            MarkQuadConversionFailed(source, "AudioClip.GetData() failed");
            return null;
        }

        var quadData = new float[source.samples * 4];
        int sourceLeftChannel = isFront || sourceChannels < 4 ? 0 : 2;
        int sourceRightChannel = sourceChannels == 1
            ? sourceLeftChannel
            : Mathf.Min(sourceLeftChannel + 1, sourceChannels - 1);
        int outputLeftChannel = isFront ? 0 : 2;
        int outputRightChannel = isFront ? 1 : 3;
        float channelGain = isFront ? 1f : rearSpeakerLevel;

        for (int frame = 0; frame < source.samples; frame++)
        {
            int sourceOffset = frame * sourceChannels;
            int outputOffset = frame * 4;
            quadData[outputOffset + outputLeftChannel] = ClampAudioSample(
                sourceData[sourceOffset + sourceLeftChannel] * channelGain
            );
            quadData[outputOffset + outputRightChannel] = ClampAudioSample(
                sourceData[sourceOffset + sourceRightChannel] * channelGain
            );
        }

        string channelName = isFront ? "Front" : "Rear";
        AudioClip quadClip = AudioClip.Create(
            $"{source.name} [Quad {channelName}]",
            source.samples,
            4,
            source.frequency,
            false
        );

        if (quadClip == null || !quadClip.SetData(quadData, 0))
        {
            if (quadClip != null)
                Destroy(quadClip);
            MarkQuadConversionFailed(source, "quad AudioClip creation failed");
            return null;
        }

        cache[source] = quadClip;
        return quadClip;
    }

    private static float ClampAudioSample(float sample)
    {
        return sample > 1f ? 1f : sample < -1f ? -1f : sample;
    }

    private void RefreshRearQuadClipGain()
    {
        if (Mathf.Approximately(appliedRearSpeakerLevel, rearSpeakerLevel))
            return;

        foreach (AudioClip clip in rearQuadClips.Values)
        {
            if (clip != null)
                Destroy(clip);
        }

        rearQuadClips.Clear();
        appliedRearSpeakerLevel = rearSpeakerLevel;
    }

    private void MarkQuadConversionFailed(AudioClip source, string reason)
    {
        failedQuadClips.Add(source);
        if (logRoutingWarnings)
        {
            Debug.LogWarning(
                $"Could not create a direct Quad copy of '{source.name}' because {reason}. " +
                "This clip will use Spatial Panning instead.",
                this
            );
        }
    }

    private void DestroyGeneratedQuadClips()
    {
        foreach (AudioClip clip in frontQuadClips.Values)
        {
            if (clip != null)
                Destroy(clip);
        }

        foreach (AudioClip clip in rearQuadClips.Values)
        {
            if (clip != null)
                Destroy(clip);
        }

        frontQuadClips.Clear();
        rearQuadClips.Clear();
        failedQuadClips.Clear();
        appliedRearSpeakerLevel = float.NaN;
    }

    private static void SetTimeSamplesSafely(AudioSource source, int timeSamples)
    {
        if (source.clip == null || source.clip.samples <= 0)
            return;

        source.timeSamples = Mathf.Clamp(timeSamples, 0, source.clip.samples - 1);
    }

    private void RefreshActiveListener()
    {
        if (listenerOverride != null && listenerOverride.isActiveAndEnabled)
        {
            activeListener = listenerOverride;
            return;
        }

        if (activeListener != null && activeListener.isActiveAndEnabled)
            return;

        activeListener = null;
        AudioListener[] listeners = FindObjectsOfType<AudioListener>();
        for (int i = 0; i < listeners.Length; i++)
        {
            if (listeners[i].isActiveAndEnabled)
            {
                activeListener = listeners[i];
                break;
            }
        }
    }

    private void CreateOutputRoot()
    {
        if (outputRoot != null)
            return;

        var rootObject = new GameObject("Vehicle Audio Routed Outputs");
        rootObject.transform.SetParent(transform, false);
        outputRoot = rootObject.transform;
    }

    private void RestoreOriginalSourcesAndClear()
    {
        IQuestAudioOutputBackend backend = GetQuestBackend();

        for (int i = 0; i < bindings.Count; i++)
        {
            SourceBinding binding = bindings[i];
            if (binding.original != null)
            {
                binding.original.mute = binding.originalMute;
                if (backend != null)
                {
                    backend.SetSourceOutputEnabled(binding.original, false);
                    backend.UnregisterSource(binding.original);
                }
            }

            StopOutput(binding.frontOutput);
            StopOutput(binding.rearOutput);
        }

        bindings.Clear();
        routesBuilt = false;

        if (outputRoot != null)
        {
            if (Application.isPlaying)
                Destroy(outputRoot.gameObject);
            else
                DestroyImmediate(outputRoot.gameObject);

            outputRoot = null;
        }
    }

    private static void StopOutput(AudioSource source)
    {
        if (source != null && source.isPlaying)
            source.Stop();
    }

    private IQuestAudioOutputBackend GetQuestBackend()
    {
        IQuestAudioOutputBackend assignedBackend =
            questOutputBackend as IQuestAudioOutputBackend;
        if (assignedBackend != null)
            return assignedBackend;

        return QuestAudioOutputBackend.Instance;
    }

    private void WarnAboutUnavailableRouting(bool questReady)
    {
        if (activeListener == null && !warnedAboutMissingListener && logRoutingWarnings)
        {
            Debug.LogWarning(
                "Vehicle Audio Routing could not find an active AudioListener. " +
                "Front/Rear routing will temporarily use the vehicle orientation.",
                this
            );
            warnedAboutMissingListener = true;
        }

        if (HasQuestRoutes && !questReady && !warnedAboutQuestBackend && logRoutingWarnings)
        {
            string result = fallbackToExternalSpeakers
                ? "Those sounds are currently falling back to the external speakers."
                : "Those sounds are currently muted.";
            Debug.LogWarning(
                "One or more sounds are assigned to Quest 3, but no ready Quest audio backend is assigned. " + result,
                this
            );
            warnedAboutQuestBackend = true;
        }
    }

    private int CountQuestRoutes()
    {
        int count = 0;
        count += WantsQuest(engine.output) ? 1 : 0;
        count += WantsQuest(exhaustAndTurbo.output) ? 1 : 0;
        count += WantsQuest(transmission.output) ? 1 : 0;
        count += WantsQuest(roadAndSuspension.output) ? 1 : 0;
        count += WantsQuest(blinker.output) ? 1 : 0;
        count += WantsQuest(horn.output) ? 1 : 0;
        count += WantsQuest(reverseBeep.output) ? 1 : 0;
        count += WantsQuest(crash.output) ? 1 : 0;
        count += WantsQuest(airBrake.output) ? 1 : 0;

        for (int i = 0; i < additionalSources.Count; i++)
        {
            AdditionalVehicleAudioRoute route = additionalSources[i];
            if (route != null && route.route != null && WantsQuest(route.route.output))
                count++;
        }

        return count;
    }

    private static bool WantsExternal(VehicleAudioOutput output)
    {
        return output == VehicleAudioOutput.ExternalSpeakers ||
               output == VehicleAudioOutput.ExternalSpeakersAndQuest3;
    }

    private static bool WantsQuest(VehicleAudioOutput output)
    {
        return output == VehicleAudioOutput.Quest3 ||
               output == VehicleAudioOutput.ExternalSpeakersAndQuest3;
    }
}
