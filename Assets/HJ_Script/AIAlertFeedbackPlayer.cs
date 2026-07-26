using System.Collections;
using UnityEngine;
using UnityEngine.XR;

[DisallowMultipleComponent]
[AddComponentMenu("AI Alert/AI Alert Feedback Player")]
public sealed class AIAlertFeedbackPlayer : MonoBehaviour
{
    [Header("References")]
    [SerializeField]
    private AIAlertManager alertManager;

    [SerializeField]
    private AIAlertEventDetector eventDetector;

    [Header("Visual Feedback")]
    [Tooltip("Optional event-specific visual. If empty, Center Event Alert is used.")]
    public GameObject leftTurnVisual;
    public GameObject rightTurnVisual;
    public GameObject speedBumpVisual;
    public GameObject hardDecelerationVisual;
    public GameObject emergencyStopVisual;

    [Min(0.1f)]
    public float visualDuration = 1.5f;

    [Header("Auditory Feedback")]
    [Tooltip("2D AudioSource panned fully left.")]
    public AudioSource leftAlertAudio;

    [Tooltip("2D AudioSource panned fully right.")]
    public AudioSource rightAlertAudio;

    [Tooltip("2D AudioSource panned to the center so it is heard on both sides.")]
    public AudioSource bothAlertAudio;

    public AudioClip leftTurnClip;
    public AudioClip rightTurnClip;
    public AudioClip speedBumpClip;
    public AudioClip hardDecelerationClip;
    public AudioClip emergencyStopClip;

    [Range(0f, 1f)]
    public float alertVolume = 1f;

    [Header("Quest Controller Haptics")]
    [Range(0f, 1f)]
    public float hapticAmplitude = 0.6f;

    [Range(0.01f, 1f)]
    public float hapticDuration = 0.2f;

    private Coroutine visualRoutine;
    private bool subscribed;

    private void Reset()
    {
        AutoFindReferences();
        ConfigureAudioSources();
    }

    private void Awake()
    {
        AutoFindReferences();
        ConfigureAudioSources();
        HideAllEventVisuals();
    }

    private void OnEnable()
    {
        AutoFindReferences();
        Subscribe();
    }

    private void OnDisable()
    {
        Unsubscribe();
        StopVisualRoutine();
        HideAllEventVisuals();
    }

    private void OnValidate()
    {
        AutoFindReferences();
        ConfigureAudioSources();
    }

    [ContextMenu("Auto Find References")]
    public void AutoFindReferences()
    {
        if (alertManager == null)
            alertManager = GetComponent<AIAlertManager>();
        if (alertManager == null)
            alertManager = GetComponentInParent<AIAlertManager>();

        if (eventDetector == null)
            eventDetector = GetComponent<AIAlertEventDetector>();
        if (eventDetector == null)
            eventDetector = GetComponentInParent<AIAlertEventDetector>();

        if (alertManager == null)
            return;

        Transform visualRoot = alertManager.VisualAlertsRoot == null
            ? null
            : alertManager.VisualAlertsRoot.transform;
        Transform auditoryRoot = alertManager.AuditoryAlertsRoot == null
            ? null
            : alertManager.AuditoryAlertsRoot.transform;

        AssignVisualIfMissing(ref leftTurnVisual, visualRoot, "Left Turn Alert");
        AssignVisualIfMissing(ref rightTurnVisual, visualRoot, "Right Turn Alert");
        AssignVisualIfMissing(ref speedBumpVisual, visualRoot, "Speed Bump Alert");
        AssignVisualIfMissing(
            ref hardDecelerationVisual,
            visualRoot,
            "Hard Deceleration Alert"
        );
        AssignVisualIfMissing(
            ref emergencyStopVisual,
            visualRoot,
            "Emergency Stop Alert"
        );

        AssignAudioIfMissing(ref leftAlertAudio, auditoryRoot, "Left Alert Audio");
        AssignAudioIfMissing(ref rightAlertAudio, auditoryRoot, "Right Alert Audio");
        AssignAudioIfMissing(ref bothAlertAudio, auditoryRoot, "Both Alert Audio");
        ConfigureAudioSources();
    }

    public void PlayAlert(AIAlertType type)
    {
        if (alertManager == null || !alertManager.IsSystemActive)
            return;

        if (alertManager.CanShowVisualAlerts)
            ShowVisual(type);

        if (alertManager.CanPlayAuditoryAlerts)
            PlayAudio(type);

        if (alertManager.CanPlayHapticAlerts)
            PlayHaptic(type);
    }

    private void Subscribe()
    {
        if (subscribed || eventDetector == null)
            return;

        eventDetector.AlertTriggered += HandleAlertTriggered;
        subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!subscribed)
            return;

        if (eventDetector != null)
            eventDetector.AlertTriggered -= HandleAlertTriggered;
        subscribed = false;
    }

    private void HandleAlertTriggered(AIAlertSignal signal)
    {
        if (signal != null)
            PlayAlert(signal.type);
    }

    private void ShowVisual(AIAlertType type)
    {
        StopVisualRoutine();
        HideAllEventVisuals();

        GameObject targetVisual = GetVisual(type);
        if (targetVisual == null && alertManager != null)
            targetVisual = alertManager.CenterEventAlertObject;

        if (targetVisual == null)
            return;

        targetVisual.SetActive(true);
        visualRoutine = StartCoroutine(
            HideVisualAfterDelay(targetVisual, visualDuration)
        );
    }

    private IEnumerator HideVisualAfterDelay(GameObject targetVisual, float duration)
    {
        yield return new WaitForSecondsRealtime(Mathf.Max(0.1f, duration));

        if (targetVisual != null)
            targetVisual.SetActive(false);
        visualRoutine = null;
    }

    private void PlayAudio(AIAlertType type)
    {
        AudioSource source;
        AudioClip clip = GetClip(type);

        switch (type)
        {
            case AIAlertType.LeftTurn:
                source = leftAlertAudio;
                break;
            case AIAlertType.RightTurn:
                source = rightAlertAudio;
                break;
            default:
                source = bothAlertAudio;
                break;
        }

        if (source == null)
            return;

        if (clip != null)
            source.PlayOneShot(clip, Mathf.Clamp01(alertVolume));
        else if (source.clip != null)
        {
            source.volume = Mathf.Clamp01(alertVolume);
            source.Play();
        }
    }

    private void PlayHaptic(AIAlertType type)
    {
        switch (type)
        {
            case AIAlertType.LeftTurn:
                SendHaptic(XRNode.LeftHand);
                break;
            case AIAlertType.RightTurn:
                SendHaptic(XRNode.RightHand);
                break;
            default:
                SendHaptic(XRNode.LeftHand);
                SendHaptic(XRNode.RightHand);
                break;
        }
    }

    private void SendHaptic(XRNode node)
    {
        InputDevice device = InputDevices.GetDeviceAtXRNode(node);
        if (!device.isValid)
            return;

        HapticCapabilities capabilities;
        if (!device.TryGetHapticCapabilities(out capabilities) ||
            !capabilities.supportsImpulse)
        {
            return;
        }

        device.SendHapticImpulse(
            0u,
            Mathf.Clamp01(hapticAmplitude),
            Mathf.Max(0.01f, hapticDuration)
        );
    }

    private GameObject GetVisual(AIAlertType type)
    {
        switch (type)
        {
            case AIAlertType.LeftTurn:
                return leftTurnVisual;
            case AIAlertType.RightTurn:
                return rightTurnVisual;
            case AIAlertType.SpeedBump:
                return speedBumpVisual;
            case AIAlertType.HardDeceleration:
                return hardDecelerationVisual;
            case AIAlertType.EmergencyStop:
                return emergencyStopVisual;
            default:
                return null;
        }
    }

    private AudioClip GetClip(AIAlertType type)
    {
        switch (type)
        {
            case AIAlertType.LeftTurn:
                return leftTurnClip;
            case AIAlertType.RightTurn:
                return rightTurnClip;
            case AIAlertType.SpeedBump:
                return speedBumpClip;
            case AIAlertType.HardDeceleration:
                return hardDecelerationClip;
            case AIAlertType.EmergencyStop:
                return emergencyStopClip;
            default:
                return null;
        }
    }

    private void ConfigureAudioSources()
    {
        ConfigureAudioSource(leftAlertAudio, -1f);
        ConfigureAudioSource(rightAlertAudio, 1f);
        ConfigureAudioSource(bothAlertAudio, 0f);
    }

    private static void ConfigureAudioSource(AudioSource source, float stereoPan)
    {
        if (source == null)
            return;

        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;
        source.panStereo = stereoPan;
    }

    private void HideAllEventVisuals()
    {
        SetInactive(leftTurnVisual);
        SetInactive(rightTurnVisual);
        SetInactive(speedBumpVisual);
        SetInactive(hardDecelerationVisual);
        SetInactive(emergencyStopVisual);

        if (alertManager != null)
            SetInactive(alertManager.CenterEventAlertObject);
    }

    private void StopVisualRoutine()
    {
        if (visualRoutine == null)
            return;

        StopCoroutine(visualRoutine);
        visualRoutine = null;
    }

    private static void AssignVisualIfMissing(
        ref GameObject destination,
        Transform parent,
        string childName
    )
    {
        if (destination != null || parent == null)
            return;

        Transform child = parent.Find(childName);
        if (child != null)
            destination = child.gameObject;
    }

    private static void AssignAudioIfMissing(
        ref AudioSource destination,
        Transform parent,
        string childName
    )
    {
        if (destination != null || parent == null)
            return;

        Transform child = parent.Find(childName);
        if (child != null)
            destination = child.GetComponent<AudioSource>();
    }

    private static void SetInactive(GameObject target)
    {
        if (target != null && target.activeSelf)
            target.SetActive(false);
    }
}
