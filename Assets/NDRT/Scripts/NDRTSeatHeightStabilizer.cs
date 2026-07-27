using UnityEngine;

/// <summary>
/// Preserves the vehicle-relative eye height only when the Quest tracking
/// origin is recentered. Normal 6DoF head position and rotation remain untouched.
/// </summary>
[DefaultExecutionOrder(10000)]
public sealed class NDRTSeatHeightStabilizer : MonoBehaviour
{
    [Header("Rig References")]
    [SerializeField] private Transform trackingSpace;
    [SerializeField] private Transform centerEyeAnchor;

    [Header("Recenter Correction")]
    [SerializeField] private bool preserveHeightOnRecenter = true;

    [Tooltip("Fallback delay used if only the tracking-origin pending event is received.")]
    [Min(1)]
    [SerializeField] private int fallbackSettleFrames = 3;

    private OVRDisplay subscribedDisplay;

    private bool hasPreviousHeight;
    private float previousLocalEyeHeight;

    private bool correctionPending;
    private float heightBeforeRecenter;
    private int framesUntilCorrection;

    private void Awake()
    {
        FindRigReferences();
    }

    private void OnEnable()
    {
        OVRManager.TrackingOriginChangePending +=
            HandleTrackingOriginChangePending;

        TrySubscribeToDisplay();
    }

    private void OnDisable()
    {
        OVRManager.TrackingOriginChangePending -=
            HandleTrackingOriginChangePending;

        if (subscribedDisplay != null)
        {
            subscribedDisplay.RecenteredPose -= HandleRecenteredPose;
            subscribedDisplay = null;
        }
    }

    private void Update()
    {
        TrySubscribeToDisplay();
    }

    private void LateUpdate()
    {
        if (!FindRigReferences())
        {
            return;
        }

        if (preserveHeightOnRecenter && correctionPending)
        {
            if (framesUntilCorrection > 0)
            {
                framesUntilCorrection--;
            }
            else
            {
                ApplyRecenterHeightCorrection();
            }
        }

        previousLocalEyeHeight = GetCurrentLocalEyeHeight();
        hasPreviousHeight = true;
    }

    private void HandleTrackingOriginChangePending(
        OVRManager.TrackingOrigin trackingOrigin,
        OVRPose? poseInPreviousSpace)
    {
        if (!preserveHeightOnRecenter || !FindRigReferences())
        {
            return;
        }

        heightBeforeRecenter = GetCurrentLocalEyeHeight();
        correctionPending = true;
        framesUntilCorrection = fallbackSettleFrames;
    }

    private void HandleRecenteredPose()
    {
        if (!preserveHeightOnRecenter || !FindRigReferences())
        {
            return;
        }

        // If the pending event was not available, the last LateUpdate sample is
        // the best vehicle-relative height from immediately before recentering.
        if (!correctionPending)
        {
            heightBeforeRecenter = hasPreviousHeight
                ? previousLocalEyeHeight
                : GetCurrentLocalEyeHeight();
        }

        correctionPending = true;

        // OVRDisplay invokes this event after the new pose is available.
        framesUntilCorrection = 0;
    }

    private void ApplyRecenterHeightCorrection()
    {
        float currentHeight = GetCurrentLocalEyeHeight();
        float correction = heightBeforeRecenter - currentHeight;

        Vector3 localPosition = trackingSpace.localPosition;
        localPosition.y += correction;
        trackingSpace.localPosition = localPosition;

        correctionPending = false;

        Debug.Log(
            $"[NDRT] Recenter height corrected by {correction:F3} m. " +
            "Normal head tracking remains enabled.",
            this);
    }

    private float GetCurrentLocalEyeHeight()
    {
        return transform.InverseTransformPoint(centerEyeAnchor.position).y;
    }

    private void TrySubscribeToDisplay()
    {
        if (subscribedDisplay != null || OVRManager.display == null)
        {
            return;
        }

        subscribedDisplay = OVRManager.display;
        subscribedDisplay.RecenteredPose += HandleRecenteredPose;
    }

    private bool FindRigReferences()
    {
        if (trackingSpace == null)
        {
            trackingSpace = transform.Find("TrackingSpace");
        }

        if (centerEyeAnchor == null && trackingSpace != null)
        {
            centerEyeAnchor = trackingSpace.Find("CenterEyeAnchor");
        }

        return trackingSpace != null && centerEyeAnchor != null;
    }
}
