using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using UnityEngine.XR;

public enum NDRTFeedbackEventType
{
    Automatic = 0,
    Acceleration = 1,
    LeftCurve = 2,
    RightCurve = 3,
    EmergencyStop = 4,
    SpeedBump = 5
}

public enum NDRTHapticTarget
{
    Both = 0,
    Left = 1,
    Right = 2
}

/// <summary>
/// Inspector-editable sound and haptic pattern for one vehicle event.
/// A zero second-pulse duration produces a single-pulse pattern.
/// </summary>
[Serializable]
public sealed class NDRTEventFeedbackProfile
{
    [Tooltip("Optional. When empty, the controller generates the event sound at runtime.")]
    public AudioClip audioClip;

    [Range(0f, 1f)]
    public float volumeMultiplier = 1f;

    [Range(-1f, 1f)]
    [Tooltip("-1 is fully left, 0 is center, and 1 is fully right.")]
    public float stereoPan;

    public NDRTHapticTarget hapticTarget = NDRTHapticTarget.Both;

    [Header("First Haptic Pulse")]
    [Range(0f, 1f)]
    public float firstAmplitude = 0.5f;

    [Min(0.01f)]
    public float firstDuration = 0.1f;

    [Header("Optional Second Haptic Pulse")]
    [Min(0f)]
    public float gapBeforeSecondPulse;

    [Range(0f, 1f)]
    public float secondAmplitude;

    [Min(0f)]
    public float secondDuration;

    public static NDRTEventFeedbackProfile AccelerationDefaults()
    {
        return new NDRTEventFeedbackProfile
        {
            volumeMultiplier = 0.8f,
            stereoPan = 0f,
            hapticTarget = NDRTHapticTarget.Both,
            firstAmplitude = 0.4f,
            firstDuration = 0.07f,
            gapBeforeSecondPulse = 0.09f,
            secondAmplitude = 0.65f,
            secondDuration = 0.09f
        };
    }

    public static NDRTEventFeedbackProfile LeftCurveDefaults()
    {
        return new NDRTEventFeedbackProfile
        {
            volumeMultiplier = 0.75f,
            stereoPan = -0.9f,
            hapticTarget = NDRTHapticTarget.Left,
            firstAmplitude = 0.55f,
            firstDuration = 0.15f
        };
    }

    public static NDRTEventFeedbackProfile RightCurveDefaults()
    {
        return new NDRTEventFeedbackProfile
        {
            volumeMultiplier = 0.75f,
            stereoPan = 0.9f,
            hapticTarget = NDRTHapticTarget.Right,
            firstAmplitude = 0.55f,
            firstDuration = 0.15f
        };
    }

    public static NDRTEventFeedbackProfile EmergencyStopDefaults()
    {
        return new NDRTEventFeedbackProfile
        {
            volumeMultiplier = 1f,
            stereoPan = 0f,
            hapticTarget = NDRTHapticTarget.Both,
            firstAmplitude = 0.9f,
            firstDuration = 0.15f
        };
    }

    public static NDRTEventFeedbackProfile SpeedBumpDefaults()
    {
        return new NDRTEventFeedbackProfile
        {
            volumeMultiplier = 0.85f,
            stereoPan = 0f,
            hapticTarget = NDRTHapticTarget.Both,
            firstAmplitude = 0.6f,
            firstDuration = 0.09f,
            gapBeforeSecondPulse = 0.23f,
            secondAmplitude = 0.6f,
            secondDuration = 0.09f
        };
    }
}

/// <summary>
/// Plays synchronized visual, audio, and Quest controller feedback for
/// upcoming vehicle events.
/// </summary>
public sealed class NDRTEventFeedbackController : MonoBehaviour
{
    [Header("Feedback Channels")]
    [SerializeField] private bool masterFeedbackEnabled = true;
    [SerializeField] private bool visualFeedbackEnabled = true;
    [SerializeField] private bool audioFeedbackEnabled = true;
    [SerializeField] private bool hapticFeedbackEnabled = true;

    [Header("Visual")]
    [SerializeField] private Image popupImage;
    [SerializeField] private CanvasGroup popupCanvasGroup;
    [Min(0.1f)]
    [SerializeField] private float popupDuration = 1.2f;
    [Min(0f)]
    [SerializeField] private float fadeOutDuration = 0.2f;

    [Header("Audio")]
    [SerializeField] private AudioSource audioSource;
    [FormerlySerializedAs("alertClip")]
    [Tooltip("Optional legacy fallback. Keep empty to use a different generated sound for each event.")]
    [SerializeField] private AudioClip fallbackAlertClip;
    [Range(0f, 1f)]
    [SerializeField] private float alertVolume = 0.65f;

    [Header("Event Profiles")]
    [SerializeField]
    private NDRTEventFeedbackProfile accelerationProfile =
        NDRTEventFeedbackProfile.AccelerationDefaults();
    [SerializeField]
    private NDRTEventFeedbackProfile leftCurveProfile =
        NDRTEventFeedbackProfile.LeftCurveDefaults();
    [SerializeField]
    private NDRTEventFeedbackProfile rightCurveProfile =
        NDRTEventFeedbackProfile.RightCurveDefaults();
    [SerializeField]
    private NDRTEventFeedbackProfile emergencyStopProfile =
        NDRTEventFeedbackProfile.EmergencyStopDefaults();
    [SerializeField]
    private NDRTEventFeedbackProfile speedBumpProfile =
        NDRTEventFeedbackProfile.SpeedBumpDefaults();

    [Header("Repeat Protection")]
    [Min(0f)]
    [SerializeField] private float minimumFeedbackInterval = 0.5f;

    private readonly AudioClip[] generatedClips = new AudioClip[6];
    private Coroutine feedbackRoutine;
    private Coroutine hapticRoutine;
    private float lastFeedbackTime = -999f;
    private bool leftHapticsActive;
    private bool rightHapticsActive;

    public bool MasterFeedbackEnabled => masterFeedbackEnabled;
    public bool VisualFeedbackEnabled => visualFeedbackEnabled;
    public bool AudioFeedbackEnabled => audioFeedbackEnabled;
    public bool HapticFeedbackEnabled => hapticFeedbackEnabled;

    private void Awake()
    {
        EnsureProfiles();
        PrepareGeneratedAudioClips();

        if (audioSource == null)
        {
            audioSource = GetComponent<AudioSource>();
        }

        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
        }

        audioSource.playOnAwake = false;
        audioSource.loop = false;
        audioSource.spatialBlend = 0f;
        audioSource.priority = 0;

        SetVisualVisible(false);
    }

    private void OnValidate()
    {
        EnsureProfiles();
    }

    /// <summary>
    /// Backward-compatible entry point. Existing callers that only pass an
    /// icon are automatically classified from that icon's file name.
    /// </summary>
    public void PlayFeedback(Sprite eventIcon)
    {
        PlayFeedback(
            ResolveFeedbackType(
                NDRTFeedbackEventType.Automatic,
                eventIcon,
                NDRTFeedbackEventType.Acceleration),
            eventIcon);
    }

    /// <summary>
    /// Starts all enabled feedback channels on the same frame.
    /// </summary>
    public void PlayFeedback(
        NDRTFeedbackEventType eventType,
        Sprite eventIcon)
    {
        if (!masterFeedbackEnabled ||
            (!visualFeedbackEnabled &&
             !audioFeedbackEnabled &&
             !hapticFeedbackEnabled))
        {
            return;
        }

        if (Time.unscaledTime - lastFeedbackTime < minimumFeedbackInterval)
        {
            return;
        }

        eventType = ResolveFeedbackType(
            eventType,
            eventIcon,
            NDRTFeedbackEventType.Acceleration);

        NDRTEventFeedbackProfile profile = GetProfile(eventType);
        lastFeedbackTime = Time.unscaledTime;

        StopActiveFeedback();

        if (visualFeedbackEnabled && popupImage != null)
        {
            if (eventIcon != null)
            {
                popupImage.sprite = eventIcon;
            }

            SetVisualVisible(true);
        }
        else
        {
            SetVisualVisible(false);
        }

        if (audioFeedbackEnabled && audioSource != null)
        {
            AudioClip clip = GetAudioClip(eventType, profile);
            if (clip != null)
            {
                audioSource.panStereo = profile.stereoPan;
                audioSource.PlayOneShot(
                    clip,
                    alertVolume * profile.volumeMultiplier);
            }
        }

        if (hapticFeedbackEnabled)
        {
            hapticRoutine = StartCoroutine(PlayHapticPattern(profile));
        }

        feedbackRoutine = StartCoroutine(FeedbackSequence());
    }

    /// <summary>
    /// Master switch controlled by the AI feedback panel button.
    /// Individual visual/audio/haptic toggle states are preserved.
    /// </summary>
    public void SetMasterFeedbackEnabled(bool enabled)
    {
        masterFeedbackEnabled = enabled;

        if (!enabled)
        {
            StopActiveFeedback();
            SetVisualVisible(false);
        }
    }

    /// <summary>
    /// Connect to a Unity UI Toggle OnValueChanged(bool) event.
    /// </summary>
    public void SetVisualFeedbackEnabled(bool enabled)
    {
        visualFeedbackEnabled = enabled;
        if (!enabled)
        {
            SetVisualVisible(false);
        }
    }

    /// <summary>
    /// Connect to a Unity UI Toggle OnValueChanged(bool) event.
    /// </summary>
    public void SetAudioFeedbackEnabled(bool enabled)
    {
        audioFeedbackEnabled = enabled;
        if (!enabled && audioSource != null)
        {
            audioSource.Stop();
        }
    }

    /// <summary>
    /// Connect to a Unity UI Toggle OnValueChanged(bool) event.
    /// </summary>
    public void SetHapticFeedbackEnabled(bool enabled)
    {
        hapticFeedbackEnabled = enabled;
        if (!enabled)
        {
            StopHapticPattern();
        }
    }

    [ContextMenu("Test Feedback/Acceleration")]
    public void TestFeedback()
    {
        PlayFeedback(
            NDRTFeedbackEventType.Acceleration,
            popupImage != null ? popupImage.sprite : null);
    }

    [ContextMenu("Test Feedback/Left Curve")]
    private void TestLeftCurve()
    {
        PlayFeedback(
            NDRTFeedbackEventType.LeftCurve,
            popupImage != null ? popupImage.sprite : null);
    }

    [ContextMenu("Test Feedback/Right Curve")]
    private void TestRightCurve()
    {
        PlayFeedback(
            NDRTFeedbackEventType.RightCurve,
            popupImage != null ? popupImage.sprite : null);
    }

    [ContextMenu("Test Feedback/Emergency Stop")]
    private void TestEmergencyStop()
    {
        PlayFeedback(
            NDRTFeedbackEventType.EmergencyStop,
            popupImage != null ? popupImage.sprite : null);
    }

    [ContextMenu("Test Feedback/Speed Bump")]
    private void TestSpeedBump()
    {
        PlayFeedback(
            NDRTFeedbackEventType.SpeedBump,
            popupImage != null ? popupImage.sprite : null);
    }

    public static NDRTFeedbackEventType ResolveFeedbackType(
        NDRTFeedbackEventType requestedType,
        Sprite eventIcon,
        NDRTFeedbackEventType fallbackType)
    {
        if (requestedType != NDRTFeedbackEventType.Automatic)
        {
            return requestedType;
        }

        if (eventIcon != null)
        {
            string iconName = eventIcon.name.ToLowerInvariant();

            if (iconName.Contains("accelerat") || iconName.Contains("가속"))
            {
                return NDRTFeedbackEventType.Acceleration;
            }

            if (iconName.Contains("emergency") ||
                iconName.Contains("stop") ||
                iconName.Contains("정지") ||
                iconName.Contains("감속"))
            {
                return NDRTFeedbackEventType.EmergencyStop;
            }

            if (iconName.Contains("left") || iconName.Contains("좌"))
            {
                return NDRTFeedbackEventType.LeftCurve;
            }

            if (iconName.Contains("right") || iconName.Contains("우"))
            {
                return NDRTFeedbackEventType.RightCurve;
            }

            if (iconName.Contains("bump") || iconName.Contains("방지턱"))
            {
                return NDRTFeedbackEventType.SpeedBump;
            }
        }

        return fallbackType == NDRTFeedbackEventType.Automatic
            ? NDRTFeedbackEventType.Acceleration
            : fallbackType;
    }

    private IEnumerator FeedbackSequence()
    {
        float elapsed = 0f;

        while (elapsed < popupDuration)
        {
            elapsed += Time.unscaledDeltaTime;

            if (visualFeedbackEnabled &&
                popupCanvasGroup != null &&
                fadeOutDuration > 0f)
            {
                float fadeStart = Mathf.Max(
                    0f,
                    popupDuration - fadeOutDuration);

                if (elapsed >= fadeStart)
                {
                    popupCanvasGroup.alpha =
                        1f - Mathf.InverseLerp(
                            fadeStart,
                            popupDuration,
                            elapsed);
                }
            }

            yield return null;
        }

        SetVisualVisible(false);
        feedbackRoutine = null;
    }

    private IEnumerator PlayHapticPattern(
        NDRTEventFeedbackProfile profile)
    {
        yield return PlayHapticPulse(
            profile.hapticTarget,
            profile.firstAmplitude,
            profile.firstDuration);

        if (profile.secondDuration > 0f &&
            profile.secondAmplitude > 0f &&
            hapticFeedbackEnabled)
        {
            if (profile.gapBeforeSecondPulse > 0f)
            {
                yield return new WaitForSecondsRealtime(
                    profile.gapBeforeSecondPulse);
            }

            yield return PlayHapticPulse(
                profile.hapticTarget,
                profile.secondAmplitude,
                profile.secondDuration);
        }

        StopActiveHaptics();
        hapticRoutine = null;
    }

    private IEnumerator PlayHapticPulse(
        NDRTHapticTarget target,
        float amplitude,
        float duration)
    {
        if (!hapticFeedbackEnabled ||
            amplitude <= 0f ||
            duration <= 0f)
        {
            yield break;
        }

        bool useLeft =
            target == NDRTHapticTarget.Both ||
            target == NDRTHapticTarget.Left;
        bool useRight =
            target == NDRTHapticTarget.Both ||
            target == NDRTHapticTarget.Right;

        if (useLeft)
        {
            leftHapticsActive = SendHapticImpulse(
                XRNode.LeftHand,
                amplitude,
                duration);
        }

        if (useRight)
        {
            rightHapticsActive = SendHapticImpulse(
                XRNode.RightHand,
                amplitude,
                duration);
        }

        yield return new WaitForSecondsRealtime(duration);
        StopActiveHaptics();
    }

    private void OnDisable()
    {
        StopActiveFeedback();
        SetVisualVisible(false);
    }

    private void StopActiveFeedback()
    {
        if (feedbackRoutine != null)
        {
            StopCoroutine(feedbackRoutine);
            feedbackRoutine = null;
        }

        StopHapticPattern();

        if (audioSource != null)
        {
            audioSource.Stop();
        }
    }

    private void StopHapticPattern()
    {
        if (hapticRoutine != null)
        {
            StopCoroutine(hapticRoutine);
            hapticRoutine = null;
        }

        StopActiveHaptics();
    }

    private void StopActiveHaptics()
    {
        if (leftHapticsActive)
        {
            StopHaptics(XRNode.LeftHand);
            leftHapticsActive = false;
        }

        if (rightHapticsActive)
        {
            StopHaptics(XRNode.RightHand);
            rightHapticsActive = false;
        }
    }

    private static bool SendHapticImpulse(
        XRNode node,
        float amplitude,
        float duration)
    {
        InputDevice device = InputDevices.GetDeviceAtXRNode(node);
        if (!device.isValid ||
            !device.TryGetHapticCapabilities(
                out HapticCapabilities capabilities) ||
            !capabilities.supportsImpulse)
        {
            return false;
        }

        return device.SendHapticImpulse(
            0u,
            Mathf.Clamp01(amplitude),
            Mathf.Max(0.01f, duration));
    }

    private static void StopHaptics(XRNode node)
    {
        InputDevice device = InputDevices.GetDeviceAtXRNode(node);
        if (device.isValid)
        {
            device.StopHaptics();
        }
    }

    private void SetVisualVisible(bool visible)
    {
        if (popupCanvasGroup != null)
        {
            popupCanvasGroup.alpha = visible ? 1f : 0f;
            popupCanvasGroup.interactable = false;
            popupCanvasGroup.blocksRaycasts = false;
        }

        if (popupImage != null)
        {
            popupImage.enabled = visible;
            popupImage.raycastTarget = false;
        }
    }

    private NDRTEventFeedbackProfile GetProfile(
        NDRTFeedbackEventType eventType)
    {
        switch (eventType)
        {
            case NDRTFeedbackEventType.LeftCurve:
                return leftCurveProfile;

            case NDRTFeedbackEventType.RightCurve:
                return rightCurveProfile;

            case NDRTFeedbackEventType.EmergencyStop:
                return emergencyStopProfile;

            case NDRTFeedbackEventType.SpeedBump:
                return speedBumpProfile;

            case NDRTFeedbackEventType.Acceleration:
            default:
                return accelerationProfile;
        }
    }

    private void PrepareGeneratedAudioClips()
    {
        // Creating procedural clips at the exact moment of the first alert
        // causes a main-thread spike. Build every fallback clip before the
        // vehicle and video begin instead.
        GetAudioClip(
            NDRTFeedbackEventType.Acceleration,
            accelerationProfile);
        GetAudioClip(
            NDRTFeedbackEventType.LeftCurve,
            leftCurveProfile);
        GetAudioClip(
            NDRTFeedbackEventType.RightCurve,
            rightCurveProfile);
        GetAudioClip(
            NDRTFeedbackEventType.EmergencyStop,
            emergencyStopProfile);
        GetAudioClip(
            NDRTFeedbackEventType.SpeedBump,
            speedBumpProfile);
    }

    private AudioClip GetAudioClip(
        NDRTFeedbackEventType eventType,
        NDRTEventFeedbackProfile profile)
    {
        if (profile.audioClip != null)
        {
            return profile.audioClip;
        }

        if (fallbackAlertClip != null)
        {
            return fallbackAlertClip;
        }

        int clipIndex = (int)eventType;
        if (generatedClips[clipIndex] == null)
        {
            generatedClips[clipIndex] =
                CreateGeneratedEventSound(eventType);
        }

        return generatedClips[clipIndex];
    }

    private static AudioClip CreateGeneratedEventSound(
        NDRTFeedbackEventType eventType)
    {
        switch (eventType)
        {
            case NDRTFeedbackEventType.LeftCurve:
                return CreateTurnSound("NDRT_LeftCurve");

            case NDRTFeedbackEventType.RightCurve:
                return CreateTurnSound("NDRT_RightCurve");

            case NDRTFeedbackEventType.EmergencyStop:
                return CreateEmergencyStopSound();

            case NDRTFeedbackEventType.SpeedBump:
                return CreateSpeedBumpSound();

            case NDRTFeedbackEventType.Acceleration:
            default:
                return CreateAccelerationSound();
        }
    }

    private static AudioClip CreateAccelerationSound()
    {
        return CreateAudioClip(
            "NDRT_Acceleration",
            0.34f,
            time =>
            {
                float first = DampedTone(
                    time,
                    650f,
                    0f,
                    18f);
                float second = DampedTone(
                    time,
                    950f,
                    0.16f,
                    17f);
                return (first * 0.38f) + (second * 0.52f);
            });
    }

    private static AudioClip CreateTurnSound(string clipName)
    {
        return CreateAudioClip(
            clipName,
            0.28f,
            time =>
            {
                float primary = DampedTone(
                    time,
                    750f,
                    0f,
                    12f);
                float harmonic = DampedTone(
                    time,
                    1125f,
                    0f,
                    14f);
                return (primary * 0.48f) + (harmonic * 0.14f);
            });
    }

    private static AudioClip CreateEmergencyStopSound()
    {
        const float duration = 0.3f;

        return CreateAudioClip(
            "NDRT_EmergencyStop",
            duration,
            time =>
            {
                float progress = Mathf.Clamp01(time / duration);
                float startFrequency = 1000f;
                float frequencyChange = 450f - startFrequency;
                float phase = 2f * Mathf.PI *
                    ((startFrequency * time) +
                     (0.5f * frequencyChange * time * time / duration));
                float attack = Mathf.Clamp01(time / 0.006f);
                float envelope =
                    attack *
                    Mathf.Pow(1f - progress, 0.45f);
                return Mathf.Sin(phase) * envelope * 0.55f;
            });
    }

    private static AudioClip CreateSpeedBumpSound()
    {
        return CreateAudioClip(
            "NDRT_SpeedBump",
            0.55f,
            time =>
            {
                float first =
                    DampedTone(time, 300f, 0f, 24f) * 0.6f +
                    DampedTone(time, 600f, 0f, 30f) * 0.15f;
                float second =
                    DampedTone(time, 300f, 0.32f, 24f) * 0.6f +
                    DampedTone(time, 600f, 0.32f, 30f) * 0.15f;
                return first + second;
            });
    }

    private static AudioClip CreateAudioClip(
        string clipName,
        float duration,
        Func<float, float> sampleFunction)
    {
        const int sampleRate = 48000;
        int sampleCount = Mathf.CeilToInt(sampleRate * duration);
        float[] samples = new float[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            float time = i / (float)sampleRate;
            samples[i] = Mathf.Clamp(
                sampleFunction(time),
                -1f,
                1f);
        }

        AudioClip clip = AudioClip.Create(
            clipName,
            sampleCount,
            1,
            sampleRate,
            false);
        clip.SetData(samples, 0);
        return clip;
    }

    private static float DampedTone(
        float time,
        float frequency,
        float startTime,
        float decay)
    {
        float localTime = time - startTime;
        if (localTime < 0f)
        {
            return 0f;
        }

        float attack = Mathf.Clamp01(localTime / 0.006f);
        float envelope = attack * Mathf.Exp(-decay * localTime);
        return Mathf.Sin(
            2f * Mathf.PI * frequency * localTime) *
            envelope;
    }

    private void EnsureProfiles()
    {
        if (accelerationProfile == null)
        {
            accelerationProfile =
                NDRTEventFeedbackProfile.AccelerationDefaults();
        }

        if (leftCurveProfile == null)
        {
            leftCurveProfile =
                NDRTEventFeedbackProfile.LeftCurveDefaults();
        }

        if (rightCurveProfile == null)
        {
            rightCurveProfile =
                NDRTEventFeedbackProfile.RightCurveDefaults();
        }

        if (emergencyStopProfile == null)
        {
            emergencyStopProfile =
                NDRTEventFeedbackProfile.EmergencyStopDefaults();
        }

        if (speedBumpProfile == null)
        {
            speedBumpProfile =
                NDRTEventFeedbackProfile.SpeedBumpDefaults();
        }
    }
}
