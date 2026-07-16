using UnityEngine;
using System.Collections.Generic;
using NWH.VehiclePhysics2;

// 차량의 현재 주행 상태를 정의하는 열거형
public enum DrivingState
{
    Normal,
    Acceleration,
    EmergencyStop,
    SharpTurn
}

// 인스펙터에서 특정 웨이포인트와 이벤트를 직관적으로 연결하기 위한 클래스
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
    public float waypointThreshold = 5f; // 웨이포인트 도달 판정 거리
    
    [Header("Speed Settings")]
    public float defaultMaxSpeed = 15f; // 평소 일반 주행 최대 속도 (m/s)
    public float minCornerSpeed = 5f; // 평소 일반 코너 감속 최소 속도 (m/s)
    public float steeringSmoothness = 5f; // 핸들 조향 부드러움 정도

    [Header("Active State Info")]
    public DrivingState currentState = DrivingState.Normal;
    public float activeSpeedLimit; // 실시간 가변 적용되는 속도 제한값

    [Header("Waypoint Events Configuration")]
    [Tooltip("특정 웨이포인트마다 발동할 이벤트들을 설정하는 리스트")]
    public List<WaypointEvent> waypointEvents = new List<WaypointEvent>();

    private float stateTimer = 0f;
    private float smoothSteering = 0f;

    private void Start()
    {
        activeSpeedLimit = defaultMaxSpeed;
        Debug.Log("차량 주행 시작 - 현재 상태: " + currentState);
    }

    private void FixedUpdate()
    {
        if (waypoints.Length == 0) return;

        // 1. 상태 타이머 처리 (시간 제한이 있는 이벤트 복구용)
        UpdateStateTimer();

        // 2. 목표 웨이포인트 계산
        Transform targetWaypoint = waypoints[currentWaypointIndex];
        Vector3 directionToTarget = targetWaypoint.position - transform.position;
        directionToTarget.y = 0; // 높이 오차 무시
        float distanceToTarget = directionToTarget.magnitude;

        // 3. 조향 (Steering) 계산
        float angleToTarget = Vector3.SignedAngle(transform.forward, directionToTarget, Vector3.up);
        float targetSteering = Mathf.Clamp(angleToTarget / 40f, -1f, 1f); 
        smoothSteering = Mathf.Lerp(smoothSteering, targetSteering, Time.fixedDeltaTime * steeringSmoothness);

        // 4. 상태(State)별 목표 속도(targetStateSpeed) 결정
        float targetStateSpeed = defaultMaxSpeed;

        switch (currentState)
        {
            case DrivingState.Normal:
                // 일반 주행 상태: 코너 곡률에 따라 부드럽게 감속 연산 적용
                float cornerSeverity = Mathf.Clamp01(Mathf.Abs(angleToTarget) / 90f);
                targetStateSpeed = Mathf.Lerp(defaultMaxSpeed, minCornerSpeed, cornerSeverity);
                break;

            case DrivingState.Acceleration:
                // 급가속 상태: 설정된 높은 타겟 속도 유지
                targetStateSpeed = activeSpeedLimit; 
                break;

            case DrivingState.EmergencyStop:
                // 급정거 상태: 목표 속도 0
                targetStateSpeed = 0f;
                break;

            case DrivingState.SharpTurn:
                // 급커브 구간 고속 주행: 자동 감속을 우회하여 설정된 빠른 속도를 유지
                targetStateSpeed = activeSpeedLimit;
                break;
        }

        // 5. 속도 변화 보간 (가속/감속/급정거에 따른 변화율 차등 적용)
        float interpolationSpeed;
        if (currentState == DrivingState.EmergencyStop)
        {
            interpolationSpeed = 20f; // 급정거 시에는 극도로 빠르게 속도를 깎음
        }
        else if (activeSpeedLimit > targetStateSpeed)
        {
            interpolationSpeed = 1.5f; // 급가속 후 Normal 복귀 시 서서히 감속되도록 완만한 보간율 설정
        }
        else
        {
            interpolationSpeed = 8f; // 일반적인 가속은 빠르게 반응
        }

        // 실시간 속도 제한을 목표치로 서서히 변경 (가속/급커브 진입 시점에는 즉시 값 반영)
        if (currentState != DrivingState.Acceleration && currentState != DrivingState.SharpTurn)
        {
            activeSpeedLimit = Mathf.Lerp(activeSpeedLimit, targetStateSpeed, Time.fixedDeltaTime * interpolationSpeed);
        }

        // 6. NWH 차량 입력 연산 및 반영
        float currentSpeed = vehicleController.Speed;
        float speedError = activeSpeedLimit - currentSpeed;
        
        float throttleInput = 0f;
        float brakeInput = 0f;

        if (currentState == DrivingState.EmergencyStop)
        {
            // 급정거일 경우 스로틀 즉시 차단 및 브레이크 최대 입력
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

        // 7. 웨이포인트 교체 및 이벤트 검사
        if (distanceToTarget < waypointThreshold)
        {
            // 다음 웨이포인트로 넘어가기 전, 현재 도달한 웨이포인트에 걸린 이벤트가 있는지 체크
            CheckWaypointEvent(waypoints[currentWaypointIndex]);
            currentWaypointIndex = (currentWaypointIndex + 1) % waypoints.Length;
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
}