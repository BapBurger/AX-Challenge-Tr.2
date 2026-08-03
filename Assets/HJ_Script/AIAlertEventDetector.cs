using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

public enum AIAlertType
{
    LeftTurn,
    RightTurn,
    SpeedBump,
    HardDeceleration,
    EmergencyStop
}

[Serializable]
public sealed class AIAlertRoadEvent
{
    public bool enabled = true;

    [Tooltip("Optional label shown in the Inspector for this road event.")]
    public string label;

    public AIAlertType type = AIAlertType.SpeedBump;

    [Min(0)]
    public int waypointIndex;

    [Tooltip("Trigger when the estimated arrival time becomes smaller than this value.")]
    [Min(0.1f)]
    public float secondsBeforeAlert = 3f;

    [NonSerialized]
    public bool hasTriggered;
}

public sealed class AIAlertSignal
{
    public AIAlertType type;
    public int waypointIndex;
    public float distanceMeters;
    public float secondsUntilEvent;
    public bool automaticallyDetected;
}

[Serializable]
public sealed class AIAlertTypeUnityEvent : UnityEvent<AIAlertType>
{
}

[DisallowMultipleComponent]
[AddComponentMenu("AI Alert/AI Alert Event Detector")]
public sealed class AIAlertEventDetector : MonoBehaviour
{
    [Header("References")]
    [SerializeField]
    private AIAlertManager alertManager;

    [SerializeField]
    private NWHAutonomousDriver autonomousDriver;

    [Header("Configured Road Events")]
    [Tooltip("Add speed bumps, hard decelerations, and emergency stops here. Only the waypoint index is required; distance is calculated automatically.")]
    public List<AIAlertRoadEvent> roadEvents = new List<AIAlertRoadEvent>();

    [Header("Automatic Turn Detection")]
    public bool automaticallyDetectTurns = true;

    [Tooltip("How many seconds before an automatically detected turn the alert is emitted.")]
    [Min(0.1f)]
    public float turnSecondsBeforeAlert = 3f;

    [Tooltip("Minimum accumulated path angle treated as a turn.")]
    [Range(5f, 120f)]
    public float minimumTurnAngle = 28f;

    [Tooltip("Waypoints sampled before and after a candidate turn point.")]
    [Range(1, 8)]
    public int turnSampleSpan = 3;

    [Tooltip("Number of upcoming waypoints searched for turns.")]
    [Range(2, 40)]
    public int turnSearchWaypointCount = 16;

    [Tooltip("Prevents one long corner from producing repeated alerts.")]
    [Range(1, 40)]
    public int turnRearmWaypointCount = 12;

    [Header("Prediction")]
    [Tooltip("Used only while the vehicle is almost stationary, so alerts do not divide by zero.")]
    [Min(0.1f)]
    public float minimumPredictionSpeed = 1f;

    [Range(0.02f, 1f)]
    public float detectionInterval = 0.1f;

    [Header("Events")]
    public AIAlertTypeUnityEvent onAlertTriggered = new AIAlertTypeUnityEvent();

    [Header("Runtime Status")]
    [SerializeField]
    private AIAlertType lastAlertType;

    [SerializeField]
    private int lastAlertWaypoint = -1;

    [SerializeField]
    private float lastAlertDistance;

    [SerializeField]
    private float lastAlertSeconds;

    public event Action<AIAlertSignal> AlertTriggered;

    public NWHAutonomousDriver AutonomousDriver => autonomousDriver;
    public AIAlertType LastAlertType => lastAlertType;
    public int LastAlertWaypoint => lastAlertWaypoint;
    public float LastAlertDistance => lastAlertDistance;
    public float LastAlertSeconds => lastAlertSeconds;

    private float nextDetectionTime;
    private int lastObservedWaypoint = -1;
    private int lastAutomaticTurnWaypoint = int.MinValue;

    private void Reset()
    {
        AutoFindReferences();
    }

    private void Awake()
    {
        AutoFindReferences();
    }

    private void OnEnable()
    {
        ResetTriggerState();
    }

    private void Update()
    {
        if (Time.unscaledTime < nextDetectionTime)
            return;

        nextDetectionTime = Time.unscaledTime + Mathf.Max(0.02f, detectionInterval);

        if (alertManager != null && !alertManager.IsSystemActive)
            return;

        if (!HasUsablePath())
            return;

        int currentWaypoint = Mathf.Clamp(
            autonomousDriver.currentWaypointIndex,
            0,
            autonomousDriver.waypoints.Length - 1
        );

        if (lastObservedWaypoint >= 0 && currentWaypoint < lastObservedWaypoint)
            ResetTriggerState();

        lastObservedWaypoint = currentWaypoint;
        DetectConfiguredRoadEvents(currentWaypoint);

        if (automaticallyDetectTurns)
            DetectUpcomingTurn(currentWaypoint);
    }

    [ContextMenu("Auto Find References")]
    public void AutoFindReferences()
    {
        if (alertManager == null)
            alertManager = GetComponent<AIAlertManager>();
        if (alertManager == null)
            alertManager = GetComponentInParent<AIAlertManager>();

        if (autonomousDriver == null)
            autonomousDriver = FindObjectOfType<NWHAutonomousDriver>();
    }

    [ContextMenu("Reset Trigger State")]
    public void ResetTriggerState()
    {
        for (int i = 0; i < roadEvents.Count; i++)
        {
            if (roadEvents[i] != null)
                roadEvents[i].hasTriggered = false;
        }

        lastAutomaticTurnWaypoint = int.MinValue;
        lastObservedWaypoint = autonomousDriver == null ? -1 : autonomousDriver.currentWaypointIndex;
    }

    public void TriggerManual(AIAlertType type)
    {
        int waypoint = autonomousDriver == null ? -1 : autonomousDriver.currentWaypointIndex;
        EmitAlert(type, waypoint, 0f, 0f, false);
    }

    private void DetectConfiguredRoadEvents(int currentWaypoint)
    {
        float speed = GetPredictionSpeed();

        for (int i = 0; i < roadEvents.Count; i++)
        {
            AIAlertRoadEvent roadEvent = roadEvents[i];
            if (roadEvent == null || !roadEvent.enabled || roadEvent.hasTriggered)
                continue;

            float distance = GetDistanceAlongPath(currentWaypoint, roadEvent.waypointIndex);
            if (distance < 0f)
                continue;

            float secondsUntilEvent = distance / speed;
            if (secondsUntilEvent > Mathf.Max(0.1f, roadEvent.secondsBeforeAlert))
                continue;

            roadEvent.hasTriggered = true;
            EmitAlert(
                roadEvent.type,
                roadEvent.waypointIndex,
                distance,
                secondsUntilEvent,
                false
            );
        }
    }

    private void DetectUpcomingTurn(int currentWaypoint)
    {
        Transform[] waypoints = autonomousDriver.waypoints;
        int lastSearchIndex = Mathf.Min(
            waypoints.Length - 1 - turnSampleSpan,
            currentWaypoint + Mathf.Max(2, turnSearchWaypointCount)
        );

        int firstSearchIndex = Mathf.Max(currentWaypoint + 1, turnSampleSpan);
        if (firstSearchIndex > lastSearchIndex)
            return;

        float speed = GetPredictionSpeed();
        int bestIndex = -1;
        float bestSignedAngle = 0f;
        float bestDistance = 0f;
        float bestSeconds = 0f;

        for (int candidateIndex = firstSearchIndex; candidateIndex <= lastSearchIndex; candidateIndex++)
        {
            if (candidateIndex <= lastAutomaticTurnWaypoint + turnRearmWaypointCount)
                continue;

            float signedAngle = GetSignedTurnAngle(candidateIndex);
            if (Mathf.Abs(signedAngle) < minimumTurnAngle)
                continue;

            float distance = GetDistanceAlongPath(currentWaypoint, candidateIndex);
            if (distance < 0f)
                continue;

            float secondsUntilTurn = distance / speed;
            if (secondsUntilTurn > Mathf.Max(0.1f, turnSecondsBeforeAlert))
                continue;

            if (bestIndex < 0 || Mathf.Abs(signedAngle) > Mathf.Abs(bestSignedAngle))
            {
                bestIndex = candidateIndex;
                bestSignedAngle = signedAngle;
                bestDistance = distance;
                bestSeconds = secondsUntilTurn;
            }
        }

        if (bestIndex < 0)
            return;

        lastAutomaticTurnWaypoint = bestIndex;
        AIAlertType type = bestSignedAngle < 0f ? AIAlertType.LeftTurn : AIAlertType.RightTurn;
        EmitAlert(type, bestIndex, bestDistance, bestSeconds, true);
    }

    private float GetSignedTurnAngle(int waypointIndex)
    {
        Transform[] waypoints = autonomousDriver.waypoints;
        int beforeIndex = waypointIndex - turnSampleSpan;
        int afterIndex = waypointIndex + turnSampleSpan;

        if (!IsValidWaypoint(beforeIndex) ||
            !IsValidWaypoint(waypointIndex) ||
            !IsValidWaypoint(afterIndex))
        {
            return 0f;
        }

        Vector3 incoming = waypoints[waypointIndex].position - waypoints[beforeIndex].position;
        Vector3 outgoing = waypoints[afterIndex].position - waypoints[waypointIndex].position;
        incoming.y = 0f;
        outgoing.y = 0f;

        if (incoming.sqrMagnitude < 0.0001f || outgoing.sqrMagnitude < 0.0001f)
            return 0f;

        return Vector3.SignedAngle(incoming.normalized, outgoing.normalized, Vector3.up);
    }

    private float GetDistanceAlongPath(int currentWaypoint, int targetWaypoint)
    {
        Transform[] waypoints = autonomousDriver.waypoints;
        if (targetWaypoint < currentWaypoint || targetWaypoint >= waypoints.Length)
            return -1f;
        if (!IsValidWaypoint(currentWaypoint) || !IsValidWaypoint(targetWaypoint))
            return -1f;

        Vector3 vehiclePosition = autonomousDriver.transform.position;
        float distance = Vector3.Distance(vehiclePosition, waypoints[currentWaypoint].position);

        for (int i = currentWaypoint; i < targetWaypoint; i++)
        {
            if (!IsValidWaypoint(i) || !IsValidWaypoint(i + 1))
                return -1f;

            distance += Vector3.Distance(waypoints[i].position, waypoints[i + 1].position);
        }

        return distance;
    }

    private float GetPredictionSpeed()
    {
        return Mathf.Max(
            Mathf.Abs(autonomousDriver.currentSpeedMeterPerSec),
            Mathf.Max(0.1f, minimumPredictionSpeed)
        );
    }

    private bool HasUsablePath()
    {
        return autonomousDriver != null &&
               autonomousDriver.waypoints != null &&
               autonomousDriver.waypoints.Length >= 3;
    }

    private bool IsValidWaypoint(int index)
    {
        return autonomousDriver != null &&
               autonomousDriver.waypoints != null &&
               index >= 0 &&
               index < autonomousDriver.waypoints.Length &&
               autonomousDriver.waypoints[index] != null;
    }

    private void EmitAlert(
        AIAlertType type,
        int waypointIndex,
        float distance,
        float secondsUntilEvent,
        bool automaticallyDetected
    )
    {
        lastAlertType = type;
        lastAlertWaypoint = waypointIndex;
        lastAlertDistance = distance;
        lastAlertSeconds = secondsUntilEvent;

        var signal = new AIAlertSignal
        {
            type = type,
            waypointIndex = waypointIndex,
            distanceMeters = distance,
            secondsUntilEvent = secondsUntilEvent,
            automaticallyDetected = automaticallyDetected
        };

        AlertTriggered?.Invoke(signal);
        onAlertTriggered.Invoke(type);
    }
}
