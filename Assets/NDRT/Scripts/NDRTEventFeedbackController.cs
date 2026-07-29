using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

/// <summary>
/// Plays synchronized visual, audio, and Quest controller feedback for
/// upcoming vehicle events.
/// </summary>
public sealed class NDRTEventFeedbackController : MonoBehaviour
{
    [Header("Feedback Channels")]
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
    [Tooltip("Optional. If empty, a short two-tone vehicle-style chime is generated.")]
    [SerializeField] private AudioClip alertClip;
    [Range(0f, 1f)]
    [SerializeField] private float alertVolume = 0.65f;

    [Header("Quest Haptics")]
    [Range(0f, 1f)]
    [SerializeField] private float hapticAmplitude = 0.45f;
    [Min(0.02f)]
    [SerializeField] private float hapticDuration = 0.12f;
    [SerializeField] private bool vibrateLeftController = true;
    [SerializeField] private bool vibrateRightController = true;

    [Header("Repeat Protection")]
    [Min(0f)]
    [SerializeField] private float minimumFeedbackInterval = 0.5f;

    private Coroutine feedbackRoutine;
    private float lastFeedbackTime = -999f;
    private bool hapticsActive;

    public bool VisualFeedbackEnabled => visualFeedbackEnabled;
    public bool AudioFeedbackEnabled => audioFeedbackEnabled;
    public bool HapticFeedbackEnabled => hapticFeedbackEnabled;

    private void Awake()
    {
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

        if (alertClip == null)
        {
            alertClip = CreateVehicleChime();
        }

        SetVisualVisible(false);
    }

    /// <summary>
    /// Starts all three feedback channels on the same frame.
    /// </summary>
    public void PlayFeedback(Sprite eventIcon)
    {
        if (!visualFeedbackEnabled &&
            !audioFeedbackEnabled &&
            !hapticFeedbackEnabled)
        {
            return;
        }

        if (Time.unscaledTime - lastFeedbackTime < minimumFeedbackInterval)
        {
            return;
        }

        lastFeedbackTime = Time.unscaledTime;

        if (feedbackRoutine != null)
        {
            StopCoroutine(feedbackRoutine);
            StopHaptics();
        }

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

        if (audioFeedbackEnabled && audioSource != null && alertClip != null)
        {
            audioSource.Stop();
            audioSource.PlayOneShot(alertClip, alertVolume);
        }

        if (hapticFeedbackEnabled)
        {
            StartHaptics();
        }

        feedbackRoutine = StartCoroutine(FeedbackSequence());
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
            StopHaptics();
        }
    }

    [ContextMenu("Test Visual + Audio + Haptics")]
    public void TestFeedback()
    {
        PlayFeedback(popupImage != null ? popupImage.sprite : null);
    }

    private IEnumerator FeedbackSequence()
    {
        float elapsed = 0f;

        while (elapsed < popupDuration)
        {
            elapsed += Time.unscaledDeltaTime;

            if (hapticsActive && elapsed >= hapticDuration)
            {
                StopHaptics();
            }

            if (visualFeedbackEnabled &&
                popupCanvasGroup != null &&
                fadeOutDuration > 0f)
            {
                float fadeStart = Mathf.Max(0f, popupDuration - fadeOutDuration);
                if (elapsed >= fadeStart)
                {
                    popupCanvasGroup.alpha =
                        1f - Mathf.InverseLerp(fadeStart, popupDuration, elapsed);
                }
            }

            yield return null;
        }

        StopHaptics();
        SetVisualVisible(false);
        feedbackRoutine = null;
    }

    private void OnDisable()
    {
        StopHaptics();
    }

    private void StartHaptics()
    {
        if (!hapticFeedbackEnabled)
        {
            return;
        }

        bool startedHaptics = false;

        if (vibrateLeftController)
        {
            startedHaptics |= SendHapticImpulse(XRNode.LeftHand);
        }

        if (vibrateRightController)
        {
            startedHaptics |= SendHapticImpulse(XRNode.RightHand);
        }

        hapticsActive = startedHaptics;
    }

    private void StopHaptics()
    {
        if (!hapticsActive)
        {
            return;
        }

        if (vibrateLeftController)
        {
            StopHaptics(XRNode.LeftHand);
        }

        if (vibrateRightController)
        {
            StopHaptics(XRNode.RightHand);
        }

        hapticsActive = false;
    }

    private bool SendHapticImpulse(XRNode node)
    {
        InputDevice device = InputDevices.GetDeviceAtXRNode(node);
        if (!device.isValid ||
            !device.TryGetHapticCapabilities(out HapticCapabilities capabilities) ||
            !capabilities.supportsImpulse)
        {
            return false;
        }

        return device.SendHapticImpulse(
            0u,
            hapticAmplitude,
            hapticDuration);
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

    private static AudioClip CreateVehicleChime()
    {
        const int sampleRate = 48000;
        const float duration = 0.55f;
        int sampleCount = Mathf.CeilToInt(sampleRate * duration);
        float[] samples = new float[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            float time = i / (float)sampleRate;
            float firstTone = DampedTone(time, 1046.5f, 0f, 7.5f);
            float secondTone = DampedTone(time, 1318.5f, 0.16f, 8.5f);
            samples[i] = Mathf.Clamp((firstTone + secondTone) * 0.28f, -1f, 1f);
        }

        AudioClip clip = AudioClip.Create(
            "NDRT_GeneratedVehicleChime",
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

        float attack = Mathf.Clamp01(localTime / 0.008f);
        float envelope = attack * Mathf.Exp(-decay * localTime);
        return Mathf.Sin(2f * Mathf.PI * frequency * localTime) * envelope;
    }
}
