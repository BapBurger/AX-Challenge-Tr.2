using UnityEngine;
using System.Collections.Generic;
using UnityEngine.Events;
using NWH.VehiclePhysics2;

public enum DrivingState
{
    Normal,
    Acceleration,
    EmergencyStop,
    SharpTurn
}

[System.Serializable]
public class WaypointEvent
{
    public int targetIndex;
    public DrivingState targetState;
    public float targetSpeed;
    [Tooltip("이 이벤트 사전 팝업에 표시할 아이콘")]
    public Sprite feedbackIcon;
    [Tooltip("Automatic은 현재 아이콘 이름과 주행 상태를 이용해 유형을 자동 선택합니다.")]
    public NDRTFeedbackEventType feedbackType = NDRTFeedbackEventType.Automatic;
    [Tooltip("브레이크 세기 (낮을수록 부드럽게 감속. 기본값 1.5)")]
    public float brakeIntensity = 1.5f;
    public float duration;
    [HideInInspector] public bool feedbackTriggered;
}

[System.Serializable]
public class ObstacleEvent
{
    [Tooltip("코너 시작점이나 방지턱이 위치한 실제 웨이포인트 번호")]
    public int obstacleIndex;

    [Tooltip("해당 방지턱 도달 몇 초 전에 감속을 시작할지 (실시간 속도 기반 계산)")]
    public float secondsBeforeTrigger = 3f;

    [Tooltip("감속할 목표 속도 (m/s)")]
    public float targetSpeed = 5f;

    [Tooltip("브레이크 세기 (낮을수록 부드럽게 감속, 높을수록 급정거. 기본값 1.5)")]
    public float brakeIntensity = 1.5f;

    [Tooltip("방지턱/코너를 밟고 난 후 몇 초 뒤에 원래 속도로 가속할지")]
    public float holdTimeAfterPass = 2f;

    [Tooltip("이 장애물 사전 팝업에 표시할 아이콘")]
    public Sprite feedbackIcon;
    [Tooltip("Automatic은 현재 아이콘 이름을 이용해 커브 또는 방지턱 유형을 자동 선택합니다.")]
    public NDRTFeedbackEventType feedbackType = NDRTFeedbackEventType.Automatic;

    // 내부 계산용 변수 (인스펙터에 보이지 않음)
    [HideInInspector] public bool isBraking = false;
    [HideInInspector] public bool hasPassed = false;
    [HideInInspector] public bool feedbackTriggered = false;
}

[System.Serializable]
public class SmoothCornerEvent
{
    [Tooltip("부드러운 곡선 추적을 시작할 웨이포인트 인덱스입니다.")]
    [Min(0)] public int startIndex;

    [Tooltip("부드러운 곡선 추적을 끝낼 웨이포인트 인덱스입니다.")]
    [Min(1)] public int endIndex = 1;

    [Tooltip("커브 시작 전 팝업에 표시할 아이콘")]
    public Sprite feedbackIcon;
    [Tooltip("Automatic은 현재 아이콘 이름과 경로 방향을 이용해 좌/우회전을 자동 선택합니다.")]
    public NDRTFeedbackEventType feedbackType = NDRTFeedbackEventType.Automatic;

    [HideInInspector] public bool feedbackTriggered;
}

public class NWHAutonomousDriver : MonoBehaviour
{
    public VehicleController vehicleController;

    [Header("Start Control")]
    [Tooltip("켜면 Play 직후 주행을 시작합니다. 끄면 StartDriving() 호출 전까지 정차합니다.")]
    public bool startDrivingOnPlay = false;

    public bool IsDriving { get; private set; }

    [Header("NDRT Event Feedback")]
    public NDRTEventFeedbackController eventFeedbackController;
    [Min(0.1f)]
    public float feedbackLeadTimeSeconds = 3f;

    [Header("Demo End")]
    [Tooltip("지정한 웨이포인트 이벤트 직후 차량이 완전히 정지하면 데모를 종료합니다.")]
    public bool stopAtDemoEndWaypoint = true;
    [Min(0)]
    [Tooltip("급정지 후 데모를 종료할 웨이포인트 인덱스입니다.")]
    public int demoEndWaypointIndex = 105;
    [Min(0.01f)]
    [Tooltip("이 속도(m/s) 이하가 되면 완전히 정지한 것으로 판단합니다.")]
    public float demoEndStopSpeedThreshold = 0.5f;
    [Tooltip("차량이 완전히 정지하고 데모가 종료될 때 한 번 호출됩니다. 추후 Demo End UI를 연결할 수 있습니다.")]
    public UnityEvent onDemoEnded;

    [Header("Path Settings")]
    public Transform[] waypoints; 
    public int currentWaypointIndex = 0;
    public float waypointThreshold = 8f;

    [Header("Path Offset & Smoothing")]
    public float pathRightOffset = 1.5f; 
    public float targetSmoothingSpeed = 3f;
    public bool loopPath = true;
    
    [Header("Speed Settings")]
    public float defaultMaxSpeed = 15f;
    public float minCornerSpeed = 5f;
    public float steeringSmoothness = 5f;

    [Header("Vehicle Body Stabilization")]
    [Range(0f, 5f)]
    [Tooltip("이 각도 이내의 조향 오차는 무시하되 경계에서 입력이 갑자기 끊기지 않도록 연속적으로 처리합니다.")]
    public float steeringDeadZoneDegrees = 1.5f;

    [Min(0f)]
    [Tooltip("일반 주행에서 조향 입력이 초당 변할 수 있는 최대량입니다. 낮을수록 차체 Roll이 부드럽습니다. 0 = 제한 없음.")]
    public float maxSteeringChangePerSecond = 2.5f;

    [Min(0f)]
    [Tooltip("Sharp Turn 상태에서 사용하는 조향 입력의 초당 최대 변화량입니다.")]
    public float sharpTurnMaxSteeringChangePerSecond = 5f;

    [Range(0f, 2f)]
    [Tooltip("목표 속도와의 차이가 이 값(m/s) 이내이면 가속과 브레이크를 모두 쉬게 합니다.")]
    public float speedControlDeadZone = 0.3f;

    [Range(0f, 1f)]
    public float throttleRiseSmoothTime = 0.18f;

    [Range(0f, 1f)]
    public float throttleReleaseSmoothTime = 0.08f;

    [Range(0f, 1f)]
    public float brakeRiseSmoothTime = 0.12f;

    [Range(0f, 1f)]
    public float brakeReleaseSmoothTime = 0.08f;

    [Range(0f, 0.2f)]
    [Tooltip("Emergency Stop 상태에서 브레이크가 올라오는 시간입니다.")]
    public float emergencyBrakeRiseSmoothTime = 0.04f;

    [Header("Active State & Speed Monitor")]
    public DrivingState currentState = DrivingState.Normal;
    [Tooltip("현재 실시간으로 맞춰가고 있는 제한 속도")]
    public float activeSpeedLimit;
    
    [Space(10)]
    [Tooltip("현재 차량의 실시간 속도 (m/s)")]
    public float currentSpeedMeterPerSec; 
    [Tooltip("현재 차량의 실시간 속도 (km/h)")]
    public float currentSpeedKmPerHour;

    [Header("Auto Assign Settings")]
    public Transform waypointParent;

    [Header("Range Insert Settings")]
    public int insertStartIndex = 26;
    public Transform insertParent;
    public bool insertReversed = true;

    [Header("General Waypoint Events")]
    public List<WaypointEvent> waypointEvents = new List<WaypointEvent>();

    [Header("Obstacle & Corner Auto Events")]
    public List<ObstacleEvent> obstacleEvents = new List<ObstacleEvent>();

    [Header("Smooth Corner Events")]
    [Tooltip("시작/끝 인덱스 사이를 연속 곡선으로 추적합니다. 원본 웨이포인트 배열과 이벤트 인덱스는 바뀌지 않습니다.")]
    public List<SmoothCornerEvent> smoothCornerEvents = new List<SmoothCornerEvent>();

    private float stateTimer = 0f;
    private float smoothSteering = 0f;
    private float steeringSmoothVelocity = 0f;
    private float smoothThrottle = 0f;
    private float throttleSmoothVelocity = 0f;
    private float smoothBrake = 0f;
    private float brakeSmoothVelocity = 0f;

    private Vector3 smoothedTargetPosition;
    private bool isTargetInitialized = false;
    private readonly List<Vector3> smoothCornerSamples = new List<Vector3>(128);
    private bool demoEndPending;

    // 브레이크 세기 제어를 위한 내부 변수
    [HideInInspector] public float currentTargetSpeed;
    [HideInInspector] public float activeBrakeIntensity = 1.5f;

    public bool IsDemoEnded { get; private set; }

    private void Awake()
    {
        IsDriving = startDrivingOnPlay;
    }

    private void Start()
    {
        activeSpeedLimit = defaultMaxSpeed;
        currentTargetSpeed = defaultMaxSpeed;
        
        if (vehicleController != null && vehicleController.powertrain != null && vehicleController.powertrain.engine != null)
        {
            vehicleController.powertrain.engine.StartEngine();
        }
    }

    private void FixedUpdate()
    {
        if (!IsDriving)
        {
            HoldVehicle();
            return;
        }

        if (waypoints == null || waypoints.Length == 0) return;

        UpdateStateTimer();

        Transform targetWaypoint = waypoints[currentWaypointIndex];
        if (targetWaypoint == null) return;

        Vector3 regularTargetPosition = GetRegularTargetPosition(currentWaypointIndex);
        Vector3 rawTargetPosition = regularTargetPosition;

        SmoothCornerEvent activeSmoothCorner = GetActiveSmoothCornerEvent(currentWaypointIndex);
        if (activeSmoothCorner != null)
        {
            Vector3 smoothCornerTarget;
            if (TryGetSmoothCornerTarget(activeSmoothCorner, regularTargetPosition, out smoothCornerTarget))
                rawTargetPosition = smoothCornerTarget;
        }

        if (!isTargetInitialized)
        {
            smoothedTargetPosition = rawTargetPosition;
            isTargetInitialized = true;
        }

        smoothedTargetPosition = Vector3.Lerp(smoothedTargetPosition, rawTargetPosition, Time.fixedDeltaTime * targetSmoothingSpeed);

        Vector3 smoothDirectionToTarget = smoothedTargetPosition - transform.position;
        smoothDirectionToTarget.y = 0;
        
        // 웨이포인트 통과 판정은 원본 인덱스의 위치를 사용합니다.
        // 곡선의 Look Ahead 목표를 사용하면 먼 점을 바라보므로 통과 판정과 분리해야 합니다.
        Vector3 realDirectionToTarget = regularTargetPosition - transform.position;
        realDirectionToTarget.y = 0;
        float distanceToTarget = realDirectionToTarget.magnitude;

        float dotProduct = Vector3.Dot(transform.forward, realDirectionToTarget.normalized);
        float angleToTarget = Vector3.SignedAngle(transform.forward, smoothDirectionToTarget, Vector3.up);
        angleToTarget = ApplyContinuousDeadZone(angleToTarget, steeringDeadZoneDegrees);

        float currentSpeed = vehicleController.Speed;
        currentSpeedMeterPerSec = currentSpeed; 
        currentSpeedKmPerHour = currentSpeed * 3.6f;

        if (demoEndPending && Mathf.Abs(currentSpeed) <= demoEndStopSpeedThreshold)
        {
            CompleteDemoEnd();
            return;
        }

        if (!demoEndPending)
        {
            float safeSpeed = Mathf.Max(currentSpeed, 1f);
            CheckUpcomingEventFeedback(safeSpeed);

            foreach (var obs in obstacleEvents)
            {
                if (!obs.hasPassed && currentWaypointIndex <= obs.obstacleIndex)
                {
                    float distToObs = GetDistanceToWaypoint(obs.obstacleIndex);
                    if (distToObs >= 0f)
                    {
                        float timeToArrival = distToObs / safeSpeed;

                        if (!obs.isBraking && timeToArrival <= obs.secondsBeforeTrigger)
                        {
                            obs.isBraking = true;
                            TriggerEvent(DrivingState.Acceleration, obs.targetSpeed, 0f, obs.brakeIntensity);
                        }
                    }
                }
            }
        }

        float highSpeedBlend = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(8f, 12f, currentSpeed)
        );
        float currentSteeringSensitivity = Mathf.Lerp(40f, 60f, highSpeedBlend);
        float currentSteeringSpeed = Mathf.Lerp(
            steeringSmoothness,
            3f,
            highSpeedBlend
        );
        float currentMaxSteeringChange = maxSteeringChangePerSecond;

        if (currentState == DrivingState.SharpTurn)
        {
            currentSteeringSensitivity = 15f; 
            currentSteeringSpeed = 20f;
            currentMaxSteeringChange = sharpTurnMaxSteeringChangePerSecond;
        }
        else if (currentSpeed > 10f)
        {
            currentSteeringSensitivity = 60f; 
            currentSteeringSpeed = 3f;        
        }

        float targetSteering = Mathf.Clamp(
            angleToTarget / currentSteeringSensitivity,
            -1f,
            1f
        );
        float steeringSmoothTime = 1f / Mathf.Max(0.01f, currentSteeringSpeed);
        float steeringMaxSpeed = currentMaxSteeringChange <= 0f
            ? Mathf.Infinity
            : currentMaxSteeringChange;
        smoothSteering = Mathf.SmoothDamp(
            smoothSteering,
            targetSteering,
            ref steeringSmoothVelocity,
            steeringSmoothTime,
            steeringMaxSpeed,
            Time.fixedDeltaTime
        );

        float targetStateSpeed = defaultMaxSpeed;

        switch (currentState)
        {
            case DrivingState.Normal:
                float cornerSeverity = Mathf.Clamp01(Mathf.Abs(angleToTarget) / 90f);
                targetStateSpeed = Mathf.Lerp(defaultMaxSpeed, minCornerSpeed, cornerSeverity);
                break;
            case DrivingState.Acceleration:
                targetStateSpeed = currentTargetSpeed; 
                break;
            case DrivingState.EmergencyStop:
                targetStateSpeed = 0f;
                break;
            case DrivingState.SharpTurn:
                targetStateSpeed = currentTargetSpeed;
                break;
        }

        // --- [핵심 수정] 브레이크 세기를 반영하여 목표 속도로 부드럽게 감속 ---
        float interpolationSpeed = (currentState == DrivingState.EmergencyStop) ? 20f : (activeSpeedLimit > targetStateSpeed ? activeBrakeIntensity : 8f);
        activeSpeedLimit = Mathf.Lerp(activeSpeedLimit, targetStateSpeed, Time.fixedDeltaTime * interpolationSpeed);

        float speedError = activeSpeedLimit - currentSpeed;
        
        float targetThrottleInput = 0f;
        float targetBrakeInput = 0f;
        float speedDeadZone = Mathf.Max(0f, speedControlDeadZone);

        if (currentState == DrivingState.EmergencyStop)
        {
            targetThrottleInput = 0f;
            targetBrakeInput = currentSpeed > 0.5f ? 1f : 0f;
        }
        else if (speedError > speedDeadZone)
        {
            targetThrottleInput = Mathf.Clamp01(
                (speedError - speedDeadZone) / 5f
            );
        }
        else if (speedError < -speedDeadZone)
        {
            targetBrakeInput = Mathf.Clamp01(
                (-speedError - speedDeadZone) / 5f
            );
            if (activeSpeedLimit < 0.5f && currentSpeed < 0.5f)
                targetBrakeInput = 0f;
        }

        float throttleSmoothTime = targetThrottleInput > smoothThrottle
            ? throttleRiseSmoothTime
            : throttleReleaseSmoothTime;
        float brakeSmoothTime = targetBrakeInput > smoothBrake
            ? (currentState == DrivingState.EmergencyStop
                ? emergencyBrakeRiseSmoothTime
                : brakeRiseSmoothTime)
            : brakeReleaseSmoothTime;

        smoothThrottle = SmoothInput(
            smoothThrottle,
            targetThrottleInput,
            ref throttleSmoothVelocity,
            throttleSmoothTime
        );
        smoothBrake = SmoothInput(
            smoothBrake,
            targetBrakeInput,
            ref brakeSmoothVelocity,
            brakeSmoothTime
        );

        vehicleController.input.Steering = smoothSteering;
        vehicleController.input.Throttle = smoothThrottle;
        vehicleController.input.Brakes = smoothBrake;
        vehicleController.input.Handbrake = 0f;

        if (demoEndPending)
            return;

        if (distanceToTarget < waypointThreshold || (dotProduct < 0f && distanceToTarget < waypointThreshold * 2f))
        {
            int passedWaypointIndex = currentWaypointIndex;
            CheckWaypointEvent(passedWaypointIndex);

            if (stopAtDemoEndWaypoint &&
                !IsDemoEnded &&
                passedWaypointIndex == demoEndWaypointIndex)
            {
                BeginDemoEnd();
                return;
            }

            if (currentWaypointIndex == waypoints.Length - 1)
            {
                if (loopPath)
                {
                    currentWaypointIndex = 0; 
                    
                    foreach (var obs in obstacleEvents)
                    {
                        obs.isBraking = false;
                        obs.hasPassed = false;
                        obs.feedbackTriggered = false;
                    }

                    foreach (var ev in waypointEvents)
                    {
                        ev.feedbackTriggered = false;
                    }

                    foreach (var corner in smoothCornerEvents)
                    {
                        corner.feedbackTriggered = false;
                    }
                }
                else
                {
                    currentState = DrivingState.EmergencyStop; 
                }
            }
            else
            {
                currentWaypointIndex++;
            }
        }
    }

    /// <summary>
    /// Starts autonomous driving. Connect this method to a UI Button OnClick event.
    /// </summary>
    public void StartDriving()
    {
        if (IsDemoEnded)
        {
            Debug.LogWarning(
                "[NDRT] Demo has already ended. Reload the scene before starting again.",
                this);
            return;
        }

        if (vehicleController != null)
        {
            vehicleController.input.Brakes = 0f;
            vehicleController.input.Handbrake = 0f;

            if (vehicleController.powertrain != null &&
                vehicleController.powertrain.transmission != null)
            {
                vehicleController.powertrain.transmission.ShiftInto(1, true);
            }
        }

        IsDriving = true;
        Debug.Log("[NDRT] Autonomous driving started.", this);
    }

    /// <summary>
    /// Stops autonomous driving, shifts to neutral, and applies the parking brake.
    /// </summary>
    public void StopDriving()
    {
        IsDriving = false;
        HoldVehicle();
        Debug.Log("[NDRT] Autonomous driving stopped.", this);
    }

    private void BeginDemoEnd()
    {
        demoEndPending = true;

        // Keep applying the emergency stop until the vehicle is physically
        // stationary. A duration of zero prevents UpdateStateTimer() from
        // returning the vehicle to Normal before it has stopped.
        currentState = DrivingState.EmergencyStop;
        currentTargetSpeed = 0f;
        activeSpeedLimit = 0f;
        stateTimer = 0f;

        Debug.Log(
            $"[NDRT] Demo end requested at waypoint {demoEndWaypointIndex}. Waiting for the vehicle to stop.",
            this);
    }

    private void CompleteDemoEnd()
    {
        demoEndPending = false;
        IsDemoEnded = true;
        IsDriving = false;

        currentState = DrivingState.EmergencyStop;
        currentTargetSpeed = 0f;
        activeSpeedLimit = 0f;
        stateTimer = 0f;

        HoldVehicle();
        onDemoEnded?.Invoke();

        Debug.Log("[NDRT] Demo ended. The vehicle is stopped.", this);
    }

    private void HoldVehicle()
    {
        if (vehicleController == null)
            return;

        vehicleController.input.Steering = 0f;
        vehicleController.input.Throttle = 0f;
        // In NWH automatic D/N/R mode, applying the service brake while in
        // neutral is interpreted as a request to shift into reverse.
        vehicleController.input.Brakes = 0f;
        vehicleController.input.Handbrake = 1f;

        if (vehicleController.powertrain != null &&
            vehicleController.powertrain.transmission != null)
        {
            vehicleController.powertrain.transmission.ShiftInto(0, true);
        }
    }

    private Vector3 GetRegularTargetPosition(int waypointIndex)
    {
        Vector3 targetPosition = waypoints[waypointIndex].position;

        if (pathRightOffset == 0f || waypoints.Length < 2)
            return targetPosition;

        int previousIndex = waypointIndex == 0 ? waypoints.Length - 1 : waypointIndex - 1;
        Transform previousWaypoint = waypoints[previousIndex];
        if (previousWaypoint == null)
            return targetPosition;

        Vector3 pathDirection = targetPosition - previousWaypoint.position;
        pathDirection.y = 0f;
        if (pathDirection.sqrMagnitude < 0.0001f)
            return targetPosition;

        Vector3 rightDirection = Vector3.Cross(Vector3.up, pathDirection.normalized);
        return targetPosition + rightDirection * pathRightOffset;
    }

    private SmoothCornerEvent GetActiveSmoothCornerEvent(int waypointIndex)
    {
        if (smoothCornerEvents == null)
            return null;

        foreach (SmoothCornerEvent cornerEvent in smoothCornerEvents)
        {
            if (cornerEvent == null)
                continue;

            int startIndex = Mathf.Clamp(cornerEvent.startIndex, 0, waypoints.Length - 1);
            int endIndex = Mathf.Clamp(cornerEvent.endIndex, 0, waypoints.Length - 1);
            if (startIndex < endIndex && waypointIndex >= startIndex && waypointIndex <= endIndex)
                return cornerEvent;
        }

        return null;
    }

    private bool TryGetSmoothCornerTarget(
        SmoothCornerEvent cornerEvent,
        Vector3 regularTargetPosition,
        out Vector3 blendedTargetPosition
    )
    {
        blendedTargetPosition = regularTargetPosition;

        int startIndex = Mathf.Clamp(cornerEvent.startIndex, 0, waypoints.Length - 1);
        int endIndex = Mathf.Clamp(cornerEvent.endIndex, 0, waypoints.Length - 1);
        if (startIndex >= endIndex)
            return false;

        smoothCornerSamples.Clear();
        // 사용자가 웨이포인트 간 거리를 계산하지 않아도 되도록 현재 경로 설정에서
        // 곡선 해상도를 자동 결정합니다. 현재 waypointThreshold가 7이면 약 1.4m입니다.
        float sampleSpacing = Mathf.Clamp(waypointThreshold * 0.2f, 0.75f, 2f);

        for (int segmentIndex = startIndex; segmentIndex < endIndex; segmentIndex++)
        {
            if (waypoints[segmentIndex] == null || waypoints[segmentIndex + 1] == null)
                return false;

            Vector3 p1 = waypoints[segmentIndex].position;
            Vector3 p2 = waypoints[segmentIndex + 1].position;
            Vector3 p0 = segmentIndex > 0 && waypoints[segmentIndex - 1] != null
                ? waypoints[segmentIndex - 1].position
                : p1 + (p1 - p2);
            Vector3 p3 = segmentIndex + 2 < waypoints.Length && waypoints[segmentIndex + 2] != null
                ? waypoints[segmentIndex + 2].position
                : p2 + (p2 - p1);

            int sampleCount = Mathf.Max(2, Mathf.CeilToInt(Vector3.Distance(p1, p2) / sampleSpacing));
            int firstSample = segmentIndex == startIndex ? 0 : 1;
            for (int sampleIndex = firstSample; sampleIndex <= sampleCount; sampleIndex++)
            {
                float t = sampleIndex / (float)sampleCount;
                smoothCornerSamples.Add(EvaluateCentripetalCatmullRom(p0, p1, p2, p3, t));
            }
        }

        if (smoothCornerSamples.Count < 2)
            return false;

        float closestDistanceFromStart = 0f;
        float totalCurveLength = 0f;
        float closestDistanceSqr = float.MaxValue;

        for (int sampleIndex = 0; sampleIndex < smoothCornerSamples.Count - 1; sampleIndex++)
        {
            Vector3 segmentStart = smoothCornerSamples[sampleIndex];
            Vector3 segmentEnd = smoothCornerSamples[sampleIndex + 1];
            Vector3 flatSegment = segmentEnd - segmentStart;
            flatSegment.y = 0f;
            float segmentLength = flatSegment.magnitude;
            if (segmentLength < 0.0001f)
                continue;

            Vector3 toVehicle = transform.position - segmentStart;
            toVehicle.y = 0f;
            float segmentT = Mathf.Clamp01(Vector3.Dot(toVehicle, flatSegment) / flatSegment.sqrMagnitude);
            Vector3 closestPoint = Vector3.Lerp(segmentStart, segmentEnd, segmentT);
            Vector3 difference = transform.position - closestPoint;
            difference.y = 0f;
            float distanceSqr = difference.sqrMagnitude;

            if (distanceSqr < closestDistanceSqr)
            {
                closestDistanceSqr = distanceSqr;
                closestDistanceFromStart = totalCurveLength + segmentLength * segmentT;
            }

            totalCurveLength += segmentLength;
        }

        // 속도가 빠를수록 더 먼 지점을 바라보고, 저속에서는 너무 멀리 보지 않게 제한합니다.
        float automaticLookAheadDistance = Mathf.Clamp(
            Mathf.Abs(vehicleController.Speed) * 0.7f,
            6f,
            15f
        );
        float targetDistance = Mathf.Min(
            totalCurveLength,
            closestDistanceFromStart + automaticLookAheadDistance
        );

        Vector3 curveTangent;
        Vector3 curveTargetPosition = GetPointAtDistance(
            smoothCornerSamples,
            targetDistance,
            out curveTangent
        );

        curveTangent.y = 0f;
        if (pathRightOffset != 0f && curveTangent.sqrMagnitude > 0.0001f)
        {
            Vector3 rightDirection = Vector3.Cross(Vector3.up, curveTangent.normalized);
            curveTargetPosition += rightDirection * pathRightOffset;
        }

        // 진입/탈출 보간 거리도 Look Ahead와 통과 반경을 이용해 자동 결정합니다.
        float blendDistance = Mathf.Max(automaticLookAheadDistance, waypointThreshold);
        float entryWeight = Mathf.SmoothStep(0f, 1f, closestDistanceFromStart / blendDistance);
        float exitWeight = Mathf.SmoothStep(0f, 1f, (totalCurveLength - closestDistanceFromStart) / blendDistance);
        float blendWeight = Mathf.Min(entryWeight, exitWeight);

        blendedTargetPosition = Vector3.Lerp(regularTargetPosition, curveTargetPosition, blendWeight);
        return true;
    }

    private static Vector3 GetPointAtDistance(
        List<Vector3> samples,
        float targetDistance,
        out Vector3 tangent
    )
    {
        float accumulatedDistance = 0f;

        for (int sampleIndex = 0; sampleIndex < samples.Count - 1; sampleIndex++)
        {
            Vector3 segment = samples[sampleIndex + 1] - samples[sampleIndex];
            float segmentLength = segment.magnitude;
            if (segmentLength < 0.0001f)
                continue;

            if (accumulatedDistance + segmentLength >= targetDistance)
            {
                float segmentT = Mathf.Clamp01((targetDistance - accumulatedDistance) / segmentLength);
                tangent = segment;
                return Vector3.Lerp(samples[sampleIndex], samples[sampleIndex + 1], segmentT);
            }

            accumulatedDistance += segmentLength;
        }

        tangent = samples[samples.Count - 1] - samples[samples.Count - 2];
        return samples[samples.Count - 1];
    }

    private static Vector3 EvaluateCentripetalCatmullRom(
        Vector3 p0,
        Vector3 p1,
        Vector3 p2,
        Vector3 p3,
        float normalizedTime
    )
    {
        float t0 = 0f;
        float t1 = t0 + GetCatmullRomKnotInterval(p0, p1);
        float t2 = t1 + GetCatmullRomKnotInterval(p1, p2);
        float t3 = t2 + GetCatmullRomKnotInterval(p2, p3);
        float t = Mathf.Lerp(t1, t2, Mathf.Clamp01(normalizedTime));

        Vector3 a1 = InterpolateByKnot(p0, p1, t0, t1, t);
        Vector3 a2 = InterpolateByKnot(p1, p2, t1, t2, t);
        Vector3 a3 = InterpolateByKnot(p2, p3, t2, t3, t);
        Vector3 b1 = InterpolateByKnot(a1, a2, t0, t2, t);
        Vector3 b2 = InterpolateByKnot(a2, a3, t1, t3, t);
        return InterpolateByKnot(b1, b2, t1, t2, t);
    }

    private static float GetCatmullRomKnotInterval(Vector3 a, Vector3 b)
    {
        return Mathf.Sqrt(Mathf.Max(Vector3.Distance(a, b), 0.0001f));
    }

    private static Vector3 InterpolateByKnot(
        Vector3 a,
        Vector3 b,
        float knotA,
        float knotB,
        float knot
    )
    {
        float denominator = knotB - knotA;
        if (Mathf.Abs(denominator) < 0.0001f)
            return a;

        return ((knotB - knot) / denominator) * a
            + ((knot - knotA) / denominator) * b;
    }

    private static float ApplyContinuousDeadZone(float value, float deadZone)
    {
        float threshold = Mathf.Max(0f, deadZone);
        float magnitude = Mathf.Abs(value);
        if (magnitude <= threshold)
            return 0f;

        return Mathf.Sign(value) * (magnitude - threshold);
    }

    private static float SmoothInput(
        float current,
        float target,
        ref float currentVelocity,
        float smoothTime
    )
    {
        float clampedTarget = Mathf.Clamp01(target);
        float responseTime = Mathf.Max(0f, smoothTime);
        if (responseTime <= 0f)
        {
            currentVelocity = 0f;
            return clampedTarget;
        }

        return Mathf.SmoothDamp(
            current,
            clampedTarget,
            ref currentVelocity,
            responseTime,
            Mathf.Infinity,
            Time.fixedDeltaTime
        );
    }

    private void UpdateStateTimer()
    {
        if (currentState != DrivingState.Normal && stateTimer > 0f)
        {
            stateTimer -= Time.fixedDeltaTime;
            if (stateTimer <= 0f)
            {
                currentState = DrivingState.Normal;
                activeBrakeIntensity = 1.5f;
            }
        }
    }

    private void CheckWaypointEvent(int passedIndex)
    {
        foreach (var ev in waypointEvents)
        {
            if (ev.targetIndex == passedIndex)
            {
                TriggerEvent(ev.targetState, ev.targetSpeed, ev.duration, ev.brakeIntensity);
                break;
            }
        }

        foreach (var obs in obstacleEvents)
        {
            if (passedIndex == obs.obstacleIndex)
            {
                TriggerEvent(DrivingState.Acceleration, obs.targetSpeed, obs.holdTimeAfterPass, 1.5f);
                obs.isBraking = false;
                obs.hasPassed = true; 
            }
        }
    }

    private void TriggerEvent(DrivingState state, float speed, float duration, float brakePower)
    {
        currentState = state;
        currentTargetSpeed = speed;
        stateTimer = duration;
        activeBrakeIntensity = brakePower;
    }

    private void CheckUpcomingEventFeedback(float safeSpeed)
    {
        if (eventFeedbackController == null ||
            !eventFeedbackController.MasterFeedbackEnabled ||
            demoEndPending ||
            IsDemoEnded)
            return;

        foreach (var ev in waypointEvents)
        {
            NDRTFeedbackEventType fallbackType =
                GetWaypointFeedbackFallback(ev);
            NDRTFeedbackEventType feedbackType =
                NDRTEventFeedbackController.ResolveFeedbackType(
                    ev.feedbackType,
                    ev.feedbackIcon,
                    fallbackType);

            TryTriggerUpcomingFeedback(
                ev.targetIndex,
                safeSpeed,
                ev.feedbackIcon,
                feedbackType,
                ref ev.feedbackTriggered);
        }

        foreach (var obs in obstacleEvents)
        {
            NDRTFeedbackEventType feedbackType =
                NDRTEventFeedbackController.ResolveFeedbackType(
                    obs.feedbackType,
                    obs.feedbackIcon,
                    NDRTFeedbackEventType.SpeedBump);

            TryTriggerUpcomingFeedback(
                obs.obstacleIndex,
                safeSpeed,
                obs.feedbackIcon,
                feedbackType,
                ref obs.feedbackTriggered);
        }

        foreach (var corner in smoothCornerEvents)
        {
            NDRTFeedbackEventType fallbackType =
                GetTurnFeedbackType(corner.startIndex);
            NDRTFeedbackEventType feedbackType =
                NDRTEventFeedbackController.ResolveFeedbackType(
                    corner.feedbackType,
                    corner.feedbackIcon,
                    fallbackType);

            TryTriggerUpcomingFeedback(
                corner.startIndex,
                safeSpeed,
                corner.feedbackIcon,
                feedbackType,
                ref corner.feedbackTriggered);
        }
    }

    private void TryTriggerUpcomingFeedback(
        int targetIndex,
        float safeSpeed,
        Sprite feedbackIcon,
        NDRTFeedbackEventType feedbackType,
        ref bool feedbackTriggered)
    {
        if (feedbackTriggered)
            return;

        // Do not announce events that occur after the configured demo end.
        if (stopAtDemoEndWaypoint && targetIndex > demoEndWaypointIndex)
            return;

        float distance = GetDistanceToWaypoint(targetIndex);
        if (distance < 0f)
            return;

        float timeToEvent = distance / safeSpeed;
        if (timeToEvent <= feedbackLeadTimeSeconds)
        {
            feedbackTriggered = true;
            eventFeedbackController.PlayFeedback(
                feedbackType,
                feedbackIcon);
        }
    }

    private NDRTFeedbackEventType GetWaypointFeedbackFallback(
        WaypointEvent waypointEvent)
    {
        switch (waypointEvent.targetState)
        {
            case DrivingState.EmergencyStop:
                return NDRTFeedbackEventType.EmergencyStop;

            case DrivingState.SharpTurn:
                return GetTurnFeedbackType(waypointEvent.targetIndex);

            case DrivingState.Acceleration:
            case DrivingState.Normal:
            default:
                return NDRTFeedbackEventType.Acceleration;
        }
    }

    private NDRTFeedbackEventType GetTurnFeedbackType(int waypointIndex)
    {
        if (waypoints == null || waypoints.Length < 3)
            return NDRTFeedbackEventType.RightCurve;

        int pivotIndex = Mathf.Clamp(
            waypointIndex,
            1,
            waypoints.Length - 2);

        Transform previous = waypoints[pivotIndex - 1];
        Transform pivot = waypoints[pivotIndex];
        Transform next = waypoints[pivotIndex + 1];

        if (previous == null || pivot == null || next == null)
            return NDRTFeedbackEventType.RightCurve;

        Vector3 incoming = pivot.position - previous.position;
        Vector3 outgoing = next.position - pivot.position;
        incoming.y = 0f;
        outgoing.y = 0f;

        if (incoming.sqrMagnitude < 0.0001f ||
            outgoing.sqrMagnitude < 0.0001f)
        {
            return NDRTFeedbackEventType.RightCurve;
        }

        float signedTurn = Vector3.SignedAngle(
            incoming,
            outgoing,
            Vector3.up);

        return signedTurn < 0f
            ? NDRTFeedbackEventType.LeftCurve
            : NDRTFeedbackEventType.RightCurve;
    }

    private float GetDistanceToWaypoint(int targetIdx)
    {
        if (targetIdx < currentWaypointIndex || targetIdx >= waypoints.Length) return -1f;

        float distance = Vector3.Distance(transform.position, waypoints[currentWaypointIndex].position);
        
        for (int i = currentWaypointIndex; i < targetIdx; i++)
        {
            distance += Vector3.Distance(waypoints[i].position, waypoints[i+1].position);
        }
        return distance;
    }

    [ContextMenu("웨이포인트 순서 뒤집기 (Reverse)")]
    public void ReverseArrayOrder()
    {
        if (waypoints != null && waypoints.Length > 0) System.Array.Reverse(waypoints);
    }

    [ContextMenu("웨이포인트 자식들 자동 할당 (Auto Assign)")]
    public void AutoAssignWaypoints()
    {
        if (waypointParent != null)
        {
            int childCount = waypointParent.childCount;
            waypoints = new Transform[childCount];
            for (int i = 0; i < childCount; i++) waypoints[i] = waypointParent.GetChild(i);
        }
    }

    [ContextMenu("특정 인덱스에 자식들 삽입하기 (Insert Range)")]
    public void InsertChildrenRange()
    {
        if (insertParent == null) return;
        int childCount = insertParent.childCount;
        int requiredLength = insertStartIndex + childCount;

        if (waypoints == null) waypoints = new Transform[requiredLength];
        else if (waypoints.Length < requiredLength) System.Array.Resize(ref waypoints, requiredLength);

        for (int i = 0; i < childCount; i++)
        {
            int childIndex = insertReversed ? (childCount - 1 - i) : i;
            waypoints[insertStartIndex + i] = insertParent.GetChild(childIndex);
        }
    }
}
