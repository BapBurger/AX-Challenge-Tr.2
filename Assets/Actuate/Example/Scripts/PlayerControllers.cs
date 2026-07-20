using UnityEngine;

public class PlayerControllers : MonoBehaviour {
	public GameObject ball;
	public ExtraData extraData;
	public Actuate.ActuateAgent actuateAgent;

	void Start () {
		if (actuateAgent == null || ball == null) {
			Debug.LogError("ActuateAgent and motion source must be assigned.", this);
			enabled = false;
			return;
		}

		// 위치만 복사하는 프록시 대신 차량을 따라 회전하는 오브젝트 자체를
		// 모션 소스로 사용하여 위치와 방향을 항상 같은 기준으로 전송합니다.
		actuateAgent.SetMotionSource(ball, extraData);
	}
}
