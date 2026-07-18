using UnityEngine;
using System.Collections.Generic;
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
    [Tooltip("브레이크 세기 (낮을수록 부드럽게 감속. 기본값 1.5)")]
    public float brakeIntensity = 1.5f;
    public float duration;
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

    // 내부 계산용 변수 (인스펙터에 보이지 않음)
    [HideInInspector] public bool isBraking = false;
    [HideInInspector] public bool hasPassed = false;
}

public class NWHAutonomousDriver : MonoBehaviour
{
    public VehicleController vehicleController;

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

    private float stateTimer = 0f;
    private float smoothSteering = 0f;

    private Vector3 smoothedTargetPosition;
    private bool isTargetInitialized = false;

    // 브레이크 세기 제어를 위한 내부 변수
    [HideInInspector] public float currentTargetSpeed;
    [HideInInspector] public float activeBrakeIntensity = 1.5f;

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
        if (waypoints == null || waypoints.Length == 0) return;

        UpdateStateTimer();

        Transform targetWaypoint = waypoints[currentWaypointIndex];
        if (targetWaypoint == null) return;

        Vector3 rawTargetPosition = targetWaypoint.position;

        if (pathRightOffset != 0f && waypoints.Length > 1)
        {
            Transform prevWaypoint = (currentWaypointIndex == 0) ? waypoints[waypoints.Length - 1] : waypoints[currentWaypointIndex - 1];
            
            if (prevWaypoint != null)
            {
                Vector3 pathDirection = (rawTargetPosition - prevWaypoint.position).normalized;
                pathDirection.y = 0; 
                Vector3 rightDirection = Vector3.Cross(Vector3.up, pathDirection).normalized;
                rawTargetPosition += rightDirection * pathRightOffset;
            }
        }

        if (!isTargetInitialized)
        {
            smoothedTargetPosition = rawTargetPosition;
            isTargetInitialized = true;
        }

        smoothedTargetPosition = Vector3.Lerp(smoothedTargetPosition, rawTargetPosition, Time.fixedDeltaTime * targetSmoothingSpeed);

        Vector3 smoothDirectionToTarget = smoothedTargetPosition - transform.position;
        smoothDirectionToTarget.y = 0;
        
        Vector3 realDirectionToTarget = rawTargetPosition - transform.position;
        realDirectionToTarget.y = 0;
        float distanceToTarget = realDirectionToTarget.magnitude;

        float dotProduct = Vector3.Dot(transform.forward, realDirectionToTarget.normalized);
        float angleToTarget = Vector3.SignedAngle(transform.forward, smoothDirectionToTarget, Vector3.up);

        if (Mathf.Abs(angleToTarget) < 1.5f)
        {
            angleToTarget = 0f; 
        }

        float currentSpeed = vehicleController.Speed;
        currentSpeedMeterPerSec = currentSpeed; 
        currentSpeedKmPerHour = currentSpeed * 3.6f;

        float safeSpeed = Mathf.Max(currentSpeed, 1f); 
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

        float currentSteeringSensitivity = 40f; 
        float currentSteeringSpeed = steeringSmoothness;

        if (currentState == DrivingState.SharpTurn)
        {
            currentSteeringSensitivity = 15f; 
            currentSteeringSpeed = 20f;       
        }
        else if (currentSpeed > 10f)
        {
            currentSteeringSensitivity = 60f; 
            currentSteeringSpeed = 3f;        
        }

        float targetSteering = Mathf.Clamp(angleToTarget / currentSteeringSensitivity, -1f, 1f); 
        smoothSteering = Mathf.Lerp(smoothSteering, targetSteering, Time.fixedDeltaTime * currentSteeringSpeed);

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
        
        float throttleInput = 0f;
        float brakeInput = 0f;

        if (currentState == DrivingState.EmergencyStop)
        {
            throttleInput = 0f;
            if (currentSpeed > 0.5f) brakeInput = 1f;
            else brakeInput = 0f;
        }
        else if (speedError > 0)
        {
            throttleInput = Mathf.Clamp01(speedError / 5f);
        }
        else
        {
            brakeInput = Mathf.Clamp01(-speedError / 5f);
            if (activeSpeedLimit < 0.5f && currentSpeed < 0.5f) brakeInput = 0f;
        }

        vehicleController.input.Steering = smoothSteering;
        vehicleController.input.Throttle = throttleInput;
        vehicleController.input.Brakes = brakeInput;

        if (distanceToTarget < waypointThreshold || (dotProduct < 0f && distanceToTarget < waypointThreshold * 2f))
        {
            CheckWaypointEvent(currentWaypointIndex);

            if (currentWaypointIndex == waypoints.Length - 1)
            {
                if (loopPath)
                {
                    currentWaypointIndex = 0; 
                    
                    foreach (var obs in obstacleEvents)
                    {
                        obs.isBraking = false;
                        obs.hasPassed = false;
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