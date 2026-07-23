// All code ©2022 Blueflame Digital Ltd. All rights reserved

using System;
using UnityEngine;
using ActuateClient;
using ActuateClient.Messages;

namespace Actuate {
	public class ActuateAgent : MonoBehaviour {
		public enum ClientType {
			UDP,
			SHARED_MEMORY,
			TCP
		}

		public ClientType clientType = ClientType.SHARED_MEMORY;
		public bool motionEnabled = false;
		public int ackTimeout = 250;

		[Header("Motion Gain")]
		[Range(0f, 4f)]
		[Tooltip("0 = 모션 없음, 1 = 원본 세기, 2 = 두 배 세기. 차량의 Yaw 방향은 유지됩니다.")]
		public float motionGain = 1f;

		[Range(0f, 4f)]
		[Tooltip("앞뒤 기울기(Pitch) 배율입니다. 1 = 원본 세기입니다.")]
		public float pitchGain = 1f;

		[Range(0f, 4f)]
		[Tooltip("좌우 기울기(Roll) 배율입니다. 1 = 원본 세기입니다.")]
		public float rollGain = 1f;

		[Header("Motion Filtering & Limits")]
		[Range(0f, 0.2f)]
		[Tooltip("속도 텔레메트리의 잔떨림을 줄이는 시간입니다. 0 = 필터 없음, 권장 시작값 0.03초.")]
		public float velocitySmoothingTime = 0.03f;

		[Min(0f)]
		[Tooltip("Actuate로 보내는 속도의 초당 최대 변화량(m/s²)입니다. 급격한 충격을 제한합니다. 0 = 제한 없음.")]
		public float maxTelemetryAcceleration = 12f;

		[Range(0f, 2f)]
		[Tooltip("이 각도보다 작은 Pitch/Roll 떨림을 무시합니다.")]
		public float tiltDeadZoneDegrees = 0.1f;

		[Range(0f, 20f)]
		[Tooltip("Actuate로 보내는 최대 Pitch 각도입니다. 0 = 제한 없음.")]
		public float maxPitchDegrees = 10f;

		[Range(0f, 20f)]
		[Tooltip("Actuate로 보내는 최대 Roll 각도입니다. 0 = 제한 없음.")]
		public float maxRollDegrees = 10f;

		[Header("Pitch Smoothing")]
		[Range(0f, 0.2f)]
		[Tooltip("차량의 Pitch를 따라갈 때의 보간 시간입니다. 값이 클수록 부드럽지만 반응이 느려집니다. 0 = 보간 없음.")]
		public float pitchFollowSmoothTime = 0.05f;

		[Range(0f, 0.2f)]
		[Tooltip("Pitch가 중앙으로 돌아올 때의 보간 시간입니다. Follow보다 작게 두면 부드럽고 빠르게 복귀합니다. 0 = 보간 없음.")]
		public float pitchReturnSmoothTime = 0.025f;

		[Min(0f)]
		[Tooltip("보간 중 Pitch가 움직일 수 있는 최대 속도(도/초)입니다. 0 = 제한 없음.")]
		public float pitchMaxSpeedDegreesPerSecond = 140f;

		[Header("Roll Smoothing")]
		[Range(0f, 0.2f)]
		[Tooltip("차량의 Roll을 따라갈 때의 보간 시간입니다. 값이 클수록 부드럽지만 반응이 느려집니다. 0 = 보간 없음.")]
		public float rollFollowSmoothTime = 0.06f;

		[Range(0f, 0.2f)]
		[Tooltip("Roll이 중앙으로 돌아올 때의 보간 시간입니다. Follow보다 작게 두면 부드럽고 빠르게 복귀합니다. 0 = 보간 없음.")]
		public float rollReturnSmoothTime = 0.035f;

		[Min(0f)]
		[Tooltip("보간 중 Roll이 움직일 수 있는 최대 속도(도/초)입니다. 0 = 제한 없음.")]
		public float rollMaxSpeedDegreesPerSecond = 120f;

		private const float GainChangeSpeed = 2f;
		private float appliedMotionGain;
		private float appliedPitchGain;
		private float appliedRollGain;
		private float smoothedPitch;
		private float pitchSmoothVelocity;
		private bool pitchFilterInitialized;
		private float smoothedRoll;
		private float rollSmoothVelocity;
		private bool rollFilterInitialized;
		private Vector3 filteredVelocity;
		private bool velocityFilterInitialized;
		private GameObject motionSource;
		private Rigidbody motionSourceRigidbody;
		private IActuateExtrasSource extrasSource;
		private ActuateClientBase ActuateClient;
		private Vector3 currentPosition;
		private Vector3 previousPosition;
		private Quaternion currentRotation;

		private TelemetryMessage telemetryMessage = new TelemetryMessage (
			0, 
			Quaternion.identity, 
			new Vector3()
		);

		private ActuateExtraData extraData = new ActuateExtraData {
			engineRpm = 0f,
			fuelLevel = 0f,
			temperature = 0f,
			tripCounter = 0f,
			gearIndicator = ' ',
			dashLights = (DashLights)0
		};

		void Awake() {
			appliedMotionGain = Mathf.Max(0f, motionGain);
			appliedPitchGain = Mathf.Max(0f, pitchGain);
			appliedRollGain = Mathf.Max(0f, rollGain);
			Connect();
		}

		public void Connect() {
			if (!motionEnabled)
				return;
			
			FindSelectedActuateClient();
			if (ActuateClient == null)
				Debug.LogError("Unable to find selected ActuateClient");

			ActuateClient.Connect();
		}

		public void Disconnect() {
			if (!motionEnabled)
				return;
			
			SetMotionSource(null);
			ActuateClient.Disconnect();
		}

		private void FindSelectedActuateClient() {
			switch (clientType) {
				case ClientType.UDP:
					ActuateClient = GetComponentInChildren<ActuateUdpClient>();
					break;
				case ClientType.TCP:
					ActuateClient = GetComponentInChildren<ActuateTcpClient>();
					break;					
				default:
					ActuateClient = GetComponentInChildren<ActuateShmemClient>();
					break;
			}
		}

		public GameObject GetMotionSource() {
			return motionSource;
		}

		public void SetMotionSource(GameObject motionSource, IActuateExtrasSource extrasSource = null) {
			if (!motionEnabled)
				return;

			try {
				// stop posting data
				if (ActuateClient.PostAndAckMessage(new StopMessage(), ackTimeout) < 0)
					Debug.Log("Timeout posting Stop message");

			} 
			catch (DllNotFoundException) {
				LibraryNotFound();
				return;
			}
			catch (Exception) {}

			// switch source object(s)
			this.motionSource = motionSource;
			this.motionSourceRigidbody = motionSource != null
				? motionSource.GetComponentInParent<Rigidbody>()
				: null;
			this.extrasSource = extrasSource;
			velocityFilterInitialized = false;
			pitchFilterInitialized = false;
			pitchSmoothVelocity = 0f;
			rollFilterInitialized = false;
			rollSmoothVelocity = 0f;

			// no motionSource so we're done here
			if (this.motionSource == null)
				return;

			previousPosition = motionSource.transform.position;
			filteredVelocity = (motionSourceRigidbody != null
				? motionSourceRigidbody.velocity
				: Vector3.zero) * appliedMotionGain;
			velocityFilterInitialized = true;

			// tell the server that we're using velocity telemetry
			try {
				ConfigureTelemTypeMessage configureMessage = new ConfigureTelemTypeMessage(Message.TelemetryType.VELOCITY);
				if (ActuateClient.PostAndAckMessage(configureMessage, ackTimeout) < 0)
					Debug.Log("Timeout posting Reconfigure message");
			} 
			catch (DllNotFoundException) {
				LibraryNotFound();
				return;
			}
			catch (Exception ex) {
				Debug.Log(string.Format("Error sending Reconfigure message: {0}", ex.Message));
			}

			try {
				// start posting data
				if (ActuateClient.PostAndAckMessage(new StartMessage(), ackTimeout) < 0)
					Debug.Log("Timeout posting Start message");
			}
			catch (DllNotFoundException) {
				LibraryNotFound();
				return;
			}
			catch (Exception) { }
		}

		void FixedUpdate() 
		{
			if (!motionEnabled || ActuateClient == null || motionSource == null)
				return;

			if (extrasSource != null)
				extraData = extrasSource.GetExtras();

			currentPosition = motionSource.transform.position;
			currentRotation = motionSource.transform.rotation;

			// Actuate에는 회전과 속도를 같은 월드 좌표계로 전달해야 합니다.
			// Rigidbody가 있으면 물리 엔진의 월드 속도를 사용하고,
			// 없을 때만 위치 차분으로 월드 속도를 계산합니다.
			Vector3 worldVelocity = motionSourceRigidbody != null
				? motionSourceRigidbody.velocity
				: (currentPosition - previousPosition) / Time.fixedDeltaTime;

			// 플레이 중 게인을 변경해도 의자가 갑자기 튀지 않도록 완만하게 반영합니다.
			appliedMotionGain = Mathf.MoveTowards(
				appliedMotionGain,
				Mathf.Max(0f, motionGain),
				GainChangeSpeed * Time.fixedDeltaTime
			);
			appliedPitchGain = Mathf.MoveTowards(
				appliedPitchGain,
				Mathf.Max(0f, pitchGain),
				GainChangeSpeed * Time.fixedDeltaTime
			);
			appliedRollGain = Mathf.MoveTowards(
				appliedRollGain,
				Mathf.Max(0f, rollGain),
				GainChangeSpeed * Time.fixedDeltaTime
			);

			Vector3 targetVelocity = worldVelocity * appliedMotionGain;
			Vector3 gainedVelocity = FilterAndLimitVelocity(targetVelocity);
			Quaternion gainedRotation = ApplyPitchRollGainKeepingYaw(
				currentRotation,
				appliedMotionGain * appliedPitchGain,
				appliedMotionGain * appliedRollGain
			);

			telemetryMessage.SetValues(
					Convert.ToUInt64((Time.fixedTime * 1000)),
					gainedRotation, 
					gainedVelocity,
					extraData.engineRpm,
					extraData.fuelLevel,
					extraData.temperature,
					extraData.tripCounter,
					extraData.gearIndicator,
					extraData.dashLights 
			);

			ActuateClient.PostMessage(telemetryMessage);
			previousPosition = currentPosition;
		}

		private Vector3 FilterAndLimitVelocity(Vector3 targetVelocity) {
			if (!velocityFilterInitialized) {
				filteredVelocity = targetVelocity;
				velocityFilterInitialized = true;
				return filteredVelocity;
			}

			float smoothingTime = Mathf.Max(0f, velocitySmoothingTime);
			float alpha = smoothingTime <= 0f
				? 1f
				: 1f - Mathf.Exp(-Time.fixedDeltaTime / smoothingTime);
			Vector3 smoothedTarget = Vector3.Lerp(filteredVelocity, targetVelocity, alpha);

			float accelerationLimit = Mathf.Max(0f, maxTelemetryAcceleration);
			filteredVelocity = accelerationLimit <= 0f
				? smoothedTarget
				: Vector3.MoveTowards(
					filteredVelocity,
					smoothedTarget,
					accelerationLimit * Time.fixedDeltaTime
				);

			return filteredVelocity;
		}

		private Quaternion ApplyPitchRollGainKeepingYaw(
			Quaternion rotation,
			float pitchMultiplier,
			float rollMultiplier
		) {
			Vector3 forward = rotation * Vector3.forward;
			Vector3 flatForward = Vector3.ProjectOnPlane(forward, Vector3.up);
			if (flatForward.sqrMagnitude < 0.0001f)
				return rotation;

			// 물리 Yaw 축은 없어도 차량의 전방 기준에는 Yaw가 필요합니다.
			// Yaw를 유지한 채 A3가 출력하는 Pitch와 Roll만 각각 조절합니다.
			Quaternion yawRotation = Quaternion.LookRotation(flatForward.normalized, Vector3.up);
			Vector3 localForward = Quaternion.Inverse(yawRotation) * forward;
			float pitch = Mathf.Atan2(-localForward.y, localForward.z) * Mathf.Rad2Deg;

			Quaternion rotationWithoutRoll =
				yawRotation * Quaternion.AngleAxis(pitch, Vector3.right);
			float roll = Vector3.SignedAngle(
				rotationWithoutRoll * Vector3.up,
				rotation * Vector3.up,
				forward
			);
			float gainedPitch = ApplyDeadZone(pitch * pitchMultiplier, tiltDeadZoneDegrees);
			float gainedRoll = ApplyDeadZone(roll * rollMultiplier, tiltDeadZoneDegrees);

			if (maxPitchDegrees > 0f)
				gainedPitch = Mathf.Clamp(gainedPitch, -maxPitchDegrees, maxPitchDegrees);
			if (maxRollDegrees > 0f)
				gainedRoll = Mathf.Clamp(gainedRoll, -maxRollDegrees, maxRollDegrees);

			gainedPitch = SmoothPitch(gainedPitch);
			gainedRoll = SmoothRoll(gainedRoll);

			return yawRotation
				* Quaternion.AngleAxis(gainedPitch, Vector3.right)
				* Quaternion.AngleAxis(gainedRoll, Vector3.forward);
		}

		private float SmoothPitch(float targetPitch) {
			if (!pitchFilterInitialized) {
				smoothedPitch = targetPitch;
				pitchSmoothVelocity = 0f;
				pitchFilterInitialized = true;
				return smoothedPitch;
			}

			bool returningToCenter = Mathf.Abs(targetPitch) < Mathf.Abs(smoothedPitch);
			float smoothTime = returningToCenter
				? Mathf.Max(0f, pitchReturnSmoothTime)
				: Mathf.Max(0f, pitchFollowSmoothTime);

			if (smoothTime <= 0f) {
				smoothedPitch = targetPitch;
				pitchSmoothVelocity = 0f;
				return smoothedPitch;
			}

			float configuredMaxSpeed = Mathf.Max(0f, pitchMaxSpeedDegreesPerSecond);
			float maxSpeed = configuredMaxSpeed <= 0f
				? Mathf.Infinity
				: configuredMaxSpeed;

			smoothedPitch = Mathf.SmoothDampAngle(
				smoothedPitch,
				targetPitch,
				ref pitchSmoothVelocity,
				smoothTime,
				maxSpeed,
				Time.fixedDeltaTime
			);

			return smoothedPitch;
		}

		private float SmoothRoll(float targetRoll) {
			if (!rollFilterInitialized) {
				smoothedRoll = targetRoll;
				rollSmoothVelocity = 0f;
				rollFilterInitialized = true;
				return smoothedRoll;
			}

			bool returningToCenter = Mathf.Abs(targetRoll) < Mathf.Abs(smoothedRoll);
			float smoothTime = returningToCenter
				? Mathf.Max(0f, rollReturnSmoothTime)
				: Mathf.Max(0f, rollFollowSmoothTime);

			if (smoothTime <= 0f) {
				smoothedRoll = targetRoll;
				rollSmoothVelocity = 0f;
				return smoothedRoll;
			}

			float configuredMaxSpeed = Mathf.Max(0f, rollMaxSpeedDegreesPerSecond);
			float maxSpeed = configuredMaxSpeed <= 0f
				? Mathf.Infinity
				: configuredMaxSpeed;

			smoothedRoll = Mathf.SmoothDampAngle(
				smoothedRoll,
				targetRoll,
				ref rollSmoothVelocity,
				smoothTime,
				maxSpeed,
				Time.fixedDeltaTime
			);

			return smoothedRoll;
		}

		private static float ApplyDeadZone(float value, float deadZone) {
			float threshold = Mathf.Max(0f, deadZone);
			if (Mathf.Abs(value) <= threshold)
				return 0f;

			return value - Mathf.Sign(value) * threshold;
		}

		void OnDestroy() {
			Disconnect();
		}

		private void LibraryNotFound() {
			Debug.LogWarning("Unable to find library, is Actuate installed?");
			Debug.LogWarning("Disabling Motion.");
			motionEnabled = false;
		}
	}
}
