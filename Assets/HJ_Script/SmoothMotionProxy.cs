using UnityEngine;

public class SmoothMotionProxy : MonoBehaviour
{
    public Transform targetCar; // NWH 자동차의 운전석 위치에 빈 오브젝트를 하나 만들어 할당
    public float positionSmoothness = 10f;
    public float rotationSmoothness = 10f;

    void FixedUpdate()
    {
        if (targetCar == null) return;

        // 1. 위치(Position)는 지연이나 필터링 없이 즉시 100% 동기화합니다.
        transform.position = targetCar.position;

        // 2. 회전(Rotation)만 Slerp를 적용하여 노이즈를 잡고 쏠림을 부드럽게 만듭니다.
        transform.rotation = Quaternion.Slerp(transform.rotation, targetCar.rotation, Time.fixedDeltaTime * rotationSmoothness);
    }
}