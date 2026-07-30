using UnityEngine;

[DisallowMultipleComponent]
[AddComponentMenu("AI Alert/AI Alert Manager")]
public sealed class AIAlertManager : MonoBehaviour
{
    [Header("Alert Modalities")]
    [Tooltip("Show the analysis status and visual event alerts.")]
    public bool visualAlertsEnabled = true;

    [Tooltip("Play directional alert sounds.")]
    public bool auditoryAlertsEnabled = true;

    [Tooltip("Send vibration alerts to the Quest controllers.")]
    public bool hapticAlertsEnabled = true;

    [Header("Hierarchy Roots")]
    [SerializeField]
    private GameObject visualAlertsRoot;

    [SerializeField]
    private GameObject auditoryAlertsRoot;

    [SerializeField]
    private GameObject hapticAlertsRoot;

    [Header("Visual Objects")]
    [SerializeField]
    private GameObject analysisStatusObject;

    [SerializeField]
    private GameObject centerEventAlertObject;

    public bool IsSystemActive => isActiveAndEnabled && gameObject.activeInHierarchy;
    public bool CanShowVisualAlerts => IsSystemActive && visualAlertsEnabled;
    public bool CanPlayAuditoryAlerts => IsSystemActive && auditoryAlertsEnabled;
    public bool CanPlayHapticAlerts => IsSystemActive && hapticAlertsEnabled;

    public GameObject VisualAlertsRoot => visualAlertsRoot;
    public GameObject AuditoryAlertsRoot => auditoryAlertsRoot;
    public GameObject HapticAlertsRoot => hapticAlertsRoot;
    public GameObject AnalysisStatusObject => analysisStatusObject;
    public GameObject CenterEventAlertObject => centerEventAlertObject;

    private void Reset()
    {
        AutoAssignChildren();
    }

    private void Awake()
    {
        AutoAssignMissingChildren();
    }

    private void OnEnable()
    {
        AutoAssignMissingChildren();
        ApplySettings();
    }

    private void OnDisable()
    {
        SetAllOutputsActive(false);
    }

    private void OnValidate()
    {
        AutoAssignMissingChildren();
        if (Application.isPlaying && isActiveAndEnabled)
            ApplySettings();
    }

    [ContextMenu("Auto Assign Child Objects")]
    public void AutoAssignChildren()
    {
        visualAlertsRoot = FindChildGameObject(transform, "Visual Alerts");
        auditoryAlertsRoot = FindChildGameObject(transform, "Auditory Alerts");
        hapticAlertsRoot = FindChildGameObject(transform, "Haptic Alerts");

        analysisStatusObject = visualAlertsRoot == null
            ? null
            : FindChildGameObject(visualAlertsRoot.transform, "Analysis Status");

        centerEventAlertObject = visualAlertsRoot == null
            ? null
            : FindChildGameObject(visualAlertsRoot.transform, "Center Event Alert");
    }

    public void ApplySettings()
    {
        if (!IsSystemActive)
        {
            SetAllOutputsActive(false);
            return;
        }

        SetActiveIfAssigned(visualAlertsRoot, visualAlertsEnabled);
        SetActiveIfAssigned(auditoryAlertsRoot, auditoryAlertsEnabled);
        SetActiveIfAssigned(hapticAlertsRoot, hapticAlertsEnabled);

        SetActiveIfAssigned(analysisStatusObject, visualAlertsEnabled);
        SetActiveIfAssigned(centerEventAlertObject, false);
    }

    public void SetVisualAlertsEnabled(bool enabled)
    {
        visualAlertsEnabled = enabled;
        ApplySettings();
    }

    public void SetAuditoryAlertsEnabled(bool enabled)
    {
        auditoryAlertsEnabled = enabled;
        ApplySettings();
    }

    public void SetHapticAlertsEnabled(bool enabled)
    {
        hapticAlertsEnabled = enabled;
        ApplySettings();
    }

    private void AutoAssignMissingChildren()
    {
        if (visualAlertsRoot == null)
            visualAlertsRoot = FindChildGameObject(transform, "Visual Alerts");
        if (auditoryAlertsRoot == null)
            auditoryAlertsRoot = FindChildGameObject(transform, "Auditory Alerts");
        if (hapticAlertsRoot == null)
            hapticAlertsRoot = FindChildGameObject(transform, "Haptic Alerts");

        if (analysisStatusObject == null && visualAlertsRoot != null)
            analysisStatusObject = FindChildGameObject(visualAlertsRoot.transform, "Analysis Status");
        if (centerEventAlertObject == null && visualAlertsRoot != null)
            centerEventAlertObject = FindChildGameObject(visualAlertsRoot.transform, "Center Event Alert");
    }

    private void SetAllOutputsActive(bool active)
    {
        SetActiveIfAssigned(visualAlertsRoot, active);
        SetActiveIfAssigned(auditoryAlertsRoot, active);
        SetActiveIfAssigned(hapticAlertsRoot, active);
        SetActiveIfAssigned(analysisStatusObject, active);
        SetActiveIfAssigned(centerEventAlertObject, active);
    }

    private static GameObject FindChildGameObject(Transform parent, string childName)
    {
        if (parent == null)
            return null;

        Transform child = parent.Find(childName);
        return child == null ? null : child.gameObject;
    }

    private static void SetActiveIfAssigned(GameObject target, bool active)
    {
        if (target != null && target.activeSelf != active)
            target.SetActive(active);
    }
}
