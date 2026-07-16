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
    [Tooltip("이벤트를 발동시킬 웨이포인트 오브젝트")]
    public Transform waypoint;
    
    [Tooltip("해당 웨이포인트를 지날 때 변경할 차량의 상태")]
    public DrivingState targetState;
    
    [Tooltip("해당 상태에서의 목표 속도 (m/s)")]
    public float targetSpeed;
    
    [Tooltip("이 상태를 유지할 시간 (초 단위). 0 이하로 설정하면 다음 이벤트 웨이포인트를 만날 때까지 상태가 계속 유지됩니다.")]
    public float duration;
}

public class NWHAutonomousDriver : MonoBehaviour
{
    public VehicleController vehicleController;
    
    [Header("Path Settings")]
    [Tooltip("인스펙터에서 직접 순서대로 드래그해서 넣는 웨이포인트 배열")]
    public Transform[] waypoints; 
    public int currentWaypointIndex = 0;
    public float waypointThreshold = 5f;

    [Header("Path Offset & Loop Settings")]
    [Tooltip("웨이포인트 기준 오른쪽으로 오프셋할 거리 (미터 단위). 음수 입력 시 왼쪽으로 이동합니다.")]
    public float pathRightOffset = 1.5f; 
    [Tooltip("마지막 웨이포인트에 도달했을 때 다시 첫 번째 웨이포인트로 이동하여 무한 주행할지 여부")]
    public bool loopPath = true;
    
    [Header("Speed Settings")]
    public float defaultMaxSpeed = 15f;
    public float minCornerSpeed = 5f;
    public float steeringSmoothness = 5f;

    [Header("Active State Info")]
    public DrivingState currentState = DrivingState.Normal;
    public float activeSpeedLimit;

    [Header("Auto Assign Settings")]
    [Tooltip("여기에 웨이포인트들의 부모 오브젝트(예: Way (2))를 넣고 아래 버튼을 누르세요.")]
    public Transform waypointParent;

    [Header("Range Insert Settings")]
    [Tooltip("삽입을 시작할 배열의 인덱스 (예: Element 26 이라면 26)")]
    public int insertStartIndex = 26;
    [Tooltip("삽입할 자식들을 가진 부모 오브젝트 (예: Way (1))")]
    public Transform insertParent;
    [Tooltip("역순으로 삽입할지 여부 (Way 11 -> Way 1 순서라면 체크)")]
    public bool insertReversed = true;

    [Header("Waypoint Events Configuration")]
    [Tooltip("특정 웨이포인트마다 발동할 이벤트들을 설정하는 리스트")]
    public List<WaypointEvent> waypointEvents = new List<WaypointEvent>();

    private float stateTimer = 0f;
    private float smoothSteering = 0f;

    private void Start()
    {
        activeSpeedLimit = defaultMaxSpeed;
        
        if (vehicleController != null && vehicleController.powertrain != null && vehicleController.powertrain.engine != null)
        {
            vehicleController.powertrain.engine.StartEngine();
        }

        Debug.Log("차량 주행 시작 - 현재 상태: " + currentState);
    }

    private void FixedUpdate()
    {
        if (waypoints == null || waypoints.Length == 0) return;

        UpdateStateTimer();

        Transform targetWaypoint = waypoints[currentWaypointIndex];
        if (targetWaypoint == null) return;

        // --- [핵심 추가] 우측 오프셋 위치 계산 ---
        Vector3 targetPosition = targetWaypoint.position;

        if (pathRightOffset != 0f && waypoints.Length > 1)
        {
            Transform prevWaypoint;
            if (currentWaypointIndex == 0)
            {
                // 첫 번째 웨이포인트일 때는 마지막 웨이포인트를 이전 지점으로 활용
                prevWaypoint = waypoints[waypoints.Length - 1];
            }
            else
            {
                prevWaypoint = waypoints[currentWaypointIndex - 1];
            }

            if (prevWaypoint != null)
            {
                // 도로 세그먼트의 진행 방향 벡터를 구합니다.
                Vector3 pathDirection = (targetWaypoint.position - prevWaypoint.position).normalized;
                pathDirection.y = 0; // 평면상의 수평 오프셋만 계산하기 위함

                // 외적(Cross Product)을 활용해 도로 진행 방향 대비 수직인 우측 방향 벡터 산출
                Vector3 rightDirection = Vector3.Cross(Vector3.up, pathDirection).normalized;

                // 목표 웨이포인트 위치에서 오른쪽으로 지정한 오프셋만큼 평행 이동
                targetPosition += rightDirection * pathRightOffset;
            }
        }

        Vector3 directionToTarget = targetPosition - transform.position;
        directionToTarget.y = 0;
        float distanceToTarget = directionToTarget.magnitude;

        // 조향 (Steering) 계산
        float angleToTarget = Vector3.SignedAngle(transform.forward, directionToTarget, Vector3.up);
        float targetSteering = Mathf.Clamp(angleToTarget / 40f, -1f, 1f); 
        smoothSteering = Mathf.Lerp(smoothSteering, targetSteering, Time.fixedDeltaTime * steeringSmoothness);

        // 상태별 속도 결정
        float targetStateSpeed = defaultMaxSpeed;

        switch (currentState)
        {
            case DrivingState.Normal:
                float cornerSeverity = Mathf.Clamp01(Mathf.Abs(angleToTarget) / 90f);
                targetStateSpeed = Mathf.Lerp(defaultMaxSpeed, minCornerSpeed, cornerSeverity);
                break;

            case DrivingState.Acceleration:
                targetStateSpeed = activeSpeedLimit; 
                break;

            case DrivingState.EmergencyStop:
                targetStateSpeed = 0f;
                break;

            case DrivingState.SharpTurn:
                targetStateSpeed = activeSpeedLimit;
                break;
        }

        // 가감속 보간 연산
        float interpolationSpeed;
        if (currentState == DrivingState.EmergencyStop)
        {
            interpolationSpeed = 20f;
        }
        else if (activeSpeedLimit > targetStateSpeed)
        {
            interpolationSpeed = 1.5f;
        }
        else
        {
            interpolationSpeed = 8f;
        }

        if (currentState != DrivingState.Acceleration && currentState != DrivingState.SharpTurn)
        {
            activeSpeedLimit = Mathf.Lerp(activeSpeedLimit, targetStateSpeed, Time.fixedDeltaTime * interpolationSpeed);
        }

        float currentSpeed = vehicleController.Speed;
        float speedError = activeSpeedLimit - currentSpeed;
        
        float throttleInput = 0f;
        float brakeInput = 0f;

        if (currentState == DrivingState.EmergencyStop)
        {
            throttleInput = 0f;
            brakeInput = 1f;
        }
        else if (speedError > 0)
        {
            throttleInput = Mathf.Clamp01(speedError / 5f);
        }
        else
        {
            brakeInput = Mathf.Clamp01(-speedError / 5f);
        }

        vehicleController.input.Steering = smoothSteering;
        vehicleController.input.Throttle = throttleInput;
        vehicleController.input.Brakes = brakeInput;

        // --- [핵심 수정] 웨이포인트 갱신 및 루프 처리 ---
        if (distanceToTarget < waypointThreshold)
        {
            CheckWaypointEvent(waypoints[currentWaypointIndex]);

            if (currentWaypointIndex == waypoints.Length - 1)
            {
                if (loopPath)
                {
                    currentWaypointIndex = 0; // 무한 반복을 위해 처음(index 0)으로 복귀
                    Debug.Log("마지막 웨이포인트를 통과했습니다. 처음 경로로 루프 주행을 시작합니다.");
                }
                else
                {
                    currentState = DrivingState.EmergencyStop; // 루프가 꺼져 있으면 비상 정지
                    Debug.Log("마지막 웨이포인트에 도달하여 정지합니다.");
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
                Debug.Log("이벤트 지속시간 종료 - Normal 상태로 복구 시작 (서서히 감속)");
                currentState = DrivingState.Normal;
            }
        }
    }

    private void CheckWaypointEvent(Transform passedWaypoint)
    {
        foreach (var ev in waypointEvents)
        {
            if (ev.waypoint == passedWaypoint)
            {
                TriggerEvent(ev);
                break;
            }
        }
    }

    private void TriggerEvent(WaypointEvent ev)
    {
        currentState = ev.targetState;
        stateTimer = ev.duration;
        activeSpeedLimit = ev.targetSpeed;

        Debug.Log("이벤트 발동! - 웨이포인트: " + ev.waypoint.name + " | 현재 상태: " + currentState + " | 목표 속도: " + ev.targetSpeed + "m/s | 지속 시간: " + ev.duration + "초");
    }

    [ContextMenu("웨이포인트 순서 뒤집기 (Reverse)")]
    public void ReverseArrayOrder()
    {
        if (waypoints != null && waypoints.Length > 0)
        {
            System.Array.Reverse(waypoints);
            Debug.Log("웨이포인트 배열 순서가 완벽하게 거꾸로 변경되었습니다!");
        }
    }

    [ContextMenu("웨이포인트 자식들 자동 할당 (Auto Assign)")]
    public void AutoAssignWaypoints()
    {
        if (waypointParent != null)
        {
            int childCount = waypointParent.childCount;
            waypoints = new Transform[childCount];

            for (int i = 0; i < childCount; i++)
            {
                waypoints[i] = waypointParent.GetChild(i);
            }
            
            Debug.Log(childCount + "개의 웨이포인트가 자동으로 할당되었습니다!");
        }
        else
        {
            Debug.LogWarning("먼저 인스펙터의 Waypoint Parent 칸에 부모 오브젝트를 넣어주세요.");
        }
    }

    [ContextMenu("특정 인덱스에 자식들 삽입하기 (Insert Range)")]
    public void InsertChildrenRange()
    {
        if (insertParent == null)
        {
            Debug.LogWarning("먼저 인스펙터의 Insert Parent 칸에 부모 오브젝트를 넣어주세요.");
            return;
        }

        int childCount = insertParent.childCount;
        int requiredLength = insertStartIndex + childCount;

        if (waypoints == null)
        {
            waypoints = new Transform[requiredLength];
        }
        else if (waypoints.Length < requiredLength)
        {
            System.Array.Resize(ref waypoints, requiredLength);
        }

        for (int i = 0; i < childCount; i++)
        {
            int childIndex = insertReversed ? (childCount - 1 - i) : i;
            waypoints[insertStartIndex + i] = insertParent.GetChild(childIndex);
        }

        Debug.Log("Element " + insertStartIndex + "부터 " + childCount + "개의 자식 오브젝트가 순서대로 삽입되었습니다.");
    }
}