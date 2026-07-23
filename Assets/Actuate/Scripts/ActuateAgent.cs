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

		[Range(0f, 0.1f)]
		[Tooltip("차량이 완전히 멈췄을 때 남아 있는 속도 텔레메트리를 빠르게 0으로 복귀시키는 시간입니다.")]
		public float velocityStopReturnSmoothingTime = 0.012f;

		[Range(0f, 1f)]
		[Tooltip("이 속도(m/s) 이하를 완전 정지로 판단하여 빠른 복귀 필터를 사용합니다.")]
		public float telemetryStopSpeedThreshold = 0.2f;

		[Range(0f, 0.5f)]
		[Tooltip("이 값보다 작은 속도 목표 변화(m/s)는 무시합니다. 작은 속도 노이즈로 모터가 계속 움직이는 현상을 줄입니다.")]
		public float telemetryVelocityChangeThreshold = 0.05f;

		[Tooltip("속도의 초당 변화량을 강제로 제한합니다. 급정지 뒤 복귀가 늦어질 수 있으므로 일반 주행에서는 끄는 것을 권장합니다.")]
		public bool useTelemetryAccelerationLimit = false;

		[Min(0f)]
		[Tooltip("Use Telemetry Acceleration Limit가 켜졌을 때만 사용하는 속도의 초당 최대 변화량(m/s²)입니다.")]
		public float maxTelemetryAcceleration = 12f;

		[Range(0f, 2f)]
		[Tooltip("이 각도보다 작은 Pitch/Roll 떨림을 무시합니다.")]
		public float tiltDeadZoneDegrees = 0.1f;

		[Header("Tilt Noise Rejection")]
		[Range(0f, 1f)]
		[Tooltip("마지막 Pitch 목표에서 이 각도 이상 변했을 때만 새 목표를 반영합니다. 큰 움직임의 세기는 줄이지 않고 잔동작만 억제합니다.")]
		public float pitchTargetUpdateThresholdDegrees = 0.18f;

		[Range(0f, 1f)]
		[Tooltip("마지막 Roll 목표에서 이 각도 이상 변했을 때만 새 목표를 반영합니다. 큰 움직임의 세기는 줄이지 않고 잔동작만 억제합니다.")]
		public float rollTargetUpdateThresholdDegrees = 0.22f;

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
		[Tooltip("차량 Pitch를 따라갈 때의 최대 속도(도/초)입니다. 0 = 제한 없음.")]
		public float pitchMaxSpeedDegreesPerSecond = 140f;

		[Min(0f)]
		[Tooltip("차량 Pitch를 따라갈 때의 최대 각가속도(도/초²)입니다. 낮을수록 작은 차체 변화에 민감하게 반응하지 않습니다. 0 = 제한 없음.")]
		public float pitchMaxAccelerationDegreesPerSecondSquared = 350f;

		[Min(0f)]
		[Tooltip("Pitch가 중앙으로 복귀할 때의 최대 속도(도/초)입니다. 0 = 제한 없음.")]
		public float pitchReturnMaxSpeedDegreesPerSecond = 220f;

		[Min(0f)]
		[Tooltip("Pitch가 중앙으로 복귀할 때의 최대 각가속도(도/초²)입니다. Follow 값보다 높게 두면 부드러움과 빠른 복귀를 분리할 수 있습니다.")]
		public float pitchReturnMaxAccelerationDegreesPerSecondSquared = 2000f;

		[Header("Roll Smoothing")]
		[Range(0f, 0.2f)]
		[Tooltip("차량의 Roll을 따라갈 때의 보간 시간입니다. 값이 클수록 부드럽지만 반응이 느려집니다. 0 = 보간 없음.")]
		public float rollFollowSmoothTime = 0.06f;

		[Range(0f, 0.2f)]
		[Tooltip("Roll이 중앙으로 돌아올 때의 보간 시간입니다. Follow보다 작게 두면 부드럽고 빠르게 복귀합니다. 0 = 보간 없음.")]
		public float rollReturnSmoothTime = 0.035f;

		[Min(0f)]
		[Tooltip("차량 Roll을 따라갈 때의 최대 속도(도/초)입니다. 0 = 제한 없음.")]
		public float rollMaxSpeedDegreesPerSecond = 120f;

		[Min(0f)]
		[Tooltip("차량 Roll을 따라갈 때의 최대 각가속도(도/초²)입니다. 낮을수록 작은 차체 변화에 민감하게 반응하지 않습니다. 0 = 제한 없음.")]
		public float rollMaxAccelerationDegreesPerSecondSquared = 300f;

		[Min(0f)]
		[Tooltip("Roll이 중앙으로 복귀할 때의 최대 속도(도/초)입니다. 0 = 제한 없음.")]
		public float rollReturnMaxSpeedDegreesPerSecond = 180f;

		[Min(0f)]
		[Tooltip("Roll이 중앙으로 복귀할 때의 최대 각가속도(도/초²)입니다. Follow 값보다 높게 두면 부드러움과 빠른 복귀를 분리할 수 있습니다.")]
		public float rollReturnMaxAccelerationDegreesPerSecondSquared = 1400f;

		private const float GainChangeSpeed = 2f;
		private float appliedMotionGain;
		private float appliedPitchGain;
		private float appliedRollGain;
		private float heldPitchTarget;
		private bool pitchTargetInitialized;
		private float smoothedPitch;
		private float pitchSmoothVelocity;
		private bool pitchFilterInitialized;
		private float heldRollTarget;
		private bool rollTargetInitialized;
		private float smoothedRoll;
		private float rollSmoothVelocity;
		private bool rollFilterInitialized;
		private Vector3 heldVelocityTarget;
		private bool velocityTargetInitialized;
		private Vector3 limitedVelocity;
		private Vector3 smoothedVelocityTarget;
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
			velocityTargetInitialized = false;
			pitchFilterInitialized = false;
			pitchTargetInitialized = false;
			pitchSmoothVelocity = 0f;
			rollFilterInitialized = false;
			rollTargetInitialized = false;
			rollSmoothVelocity = 0f;

			// no motionSource so we're done here
			if (this.motionSource == null)
				return;

			previousPosition = motionSource.transform.position;
			filteredVelocity = (motionSourceRigidbody != null
				? motionSourceRigidbody.velocity
				: Vector3.zero) * appliedMotionGain;
			heldVelocityTarget = filteredVelocity;
			velocityTargetInitialized = true;
			limitedVelocity = filteredVelocity;
			smoothedVelocityTarget = filteredVelocity;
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
				heldVelocityTarget = targetVelocity;
				velocityTargetInitialized = true;
				limitedVelocity = targetVelocity;
				smoothedVelocityTarget = targetVelocity;
				filteredVelocity = targetVelocity;
				velocityFilterInitialized = true;
				return filteredVelocity;
			}

			float stopThreshold = Mathf.Max(0f, telemetryStopSpeedThreshold);
			bool targetIsStopped =
				targetVelocity.sqrMagnitude <= stopThreshold * stopThreshold;
			float velocityChangeThreshold = Mathf.Max(
				0f,
				telemetryVelocityChangeThreshold
			);

			if (!velocityTargetInitialized) {
				heldVelocityTarget = targetIsStopped
					? Vector3.zero
					: targetVelocity;
				velocityTargetInitialized = true;
			}
			else if (targetIsStopped) {
				heldVelocityTarget = Vector3.zero;
			}
			else if (
				(targetVelocity - heldVelocityTarget).sqrMagnitude >=
					velocityChangeThreshold * velocityChangeThreshold
			) {
				heldVelocityTarget = targetVelocity;
			}

			// 속도 변화량 제한은 정지 후에도 가상의 속도를 남겨 복귀를 늦출 수 있으므로
			// 명시적으로 켠 경우에만 적용합니다.
			float accelerationLimit = useTelemetryAccelerationLimit
				? Mathf.Max(0f, maxTelemetryAcceleration)
				: 0f;
			limitedVelocity = accelerationLimit <= 0f
				? heldVelocityTarget
				: Vector3.MoveTowards(
					limitedVelocity,
					heldVelocityTarget,
					accelerationLimit * Time.fixedDeltaTime
				);

			bool returningAfterStop =
				targetIsStopped &&
				filteredVelocity.sqrMagnitude > heldVelocityTarget.sqrMagnitude;
			float smoothingTime = returningAfterStop
				? Mathf.Max(0f, velocityStopReturnSmoothingTime)
				: Mathf.Max(0f, velocitySmoothingTime);
			float alpha = smoothingTime <= 0f
				? 1f
				: 1f - Mathf.Exp(-Time.fixedDeltaTime / smoothingTime);

			// 두 단계로 평활화하면 출력 속도의 기울기(가속도)가 한 번에 바뀌지 않아
			// 모션시트의 출발과 정지가 S자 형태로 이어집니다.
			smoothedVelocityTarget = Vector3.Lerp(
				smoothedVelocityTarget,
				limitedVelocity,
				alpha
			);
			filteredVelocity = Vector3.Lerp(
				filteredVelocity,
				smoothedVelocityTarget,
				alpha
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
			float gainedPitch = pitch * pitchMultiplier;
			float gainedRoll = roll * rollMultiplier;

			if (maxPitchDegrees > 0f)
				gainedPitch = Mathf.Clamp(gainedPitch, -maxPitchDegrees, maxPitchDegrees);
			if (maxRollDegrees > 0f)
				gainedRoll = Mathf.Clamp(gainedRoll, -maxRollDegrees, maxRollDegrees);

			gainedPitch = StabilizeTiltTarget(
				gainedPitch,
				tiltDeadZoneDegrees,
				pitchTargetUpdateThresholdDegrees,
				ref heldPitchTarget,
				ref pitchTargetInitialized
			);
			gainedRoll = StabilizeTiltTarget(
				gainedRoll,
				tiltDeadZoneDegrees,
				rollTargetUpdateThresholdDegrees,
				ref heldRollTarget,
				ref rollTargetInitialized
			);

			gainedPitch = SmoothPitch(gainedPitch);
			gainedRoll = SmoothRoll(gainedRoll);

			return yawRotation
				* Quaternion.AngleAxis(gainedPitch, Vector3.right)
				* Quaternion.AngleAxis(gainedRoll, Vector3.forward);
		}

		private float SmoothPitch(float targetPitch) {
			return SmoothTiltAxis(
				targetPitch,
				ref smoothedPitch,
				ref pitchSmoothVelocity,
				ref pitchFilterInitialized,
				pitchFollowSmoothTime,
				pitchReturnSmoothTime,
				pitchMaxSpeedDegreesPerSecond,
				pitchMaxAccelerationDegreesPerSecondSquared,
				pitchReturnMaxSpeedDegreesPerSecond,
				pitchReturnMaxAccelerationDegreesPerSecondSquared
			);
		}

		private float SmoothRoll(float targetRoll) {
			return SmoothTiltAxis(
				targetRoll,
				ref smoothedRoll,
				ref rollSmoothVelocity,
				ref rollFilterInitialized,
				rollFollowSmoothTime,
				rollReturnSmoothTime,
				rollMaxSpeedDegreesPerSecond,
				rollMaxAccelerationDegreesPerSecondSquared,
				rollReturnMaxSpeedDegreesPerSecond,
				rollReturnMaxAccelerationDegreesPerSecondSquared
			);
		}

		private static float SmoothTiltAxis(
			float targetAngle,
			ref float smoothedAngle,
			ref float angularVelocity,
			ref bool initialized,
			float followSmoothTime,
			float returnSmoothTime,
			float maximumFollowSpeed,
			float maximumFollowAcceleration,
			float maximumReturnSpeed,
			float maximumReturnAcceleration
		) {
			if (!initialized) {
				smoothedAngle = targetAngle;
				angularVelocity = 0f;
				initialized = true;
				return smoothedAngle;
			}

			bool returningToCenter = Mathf.Abs(targetAngle) < Mathf.Abs(smoothedAngle);
			float smoothTime = returningToCenter
				? Mathf.Max(0f, returnSmoothTime)
				: Mathf.Max(0f, followSmoothTime);
			float maximumSpeed = returningToCenter
				? maximumReturnSpeed
				: maximumFollowSpeed;
			float maximumAcceleration = returningToCenter
				? maximumReturnAcceleration
				: maximumFollowAcceleration;

			if (smoothTime <= 0f) {
				smoothedAngle = targetAngle;
				angularVelocity = 0f;
				return smoothedAngle;
			}

			float angleError = Mathf.DeltaAngle(smoothedAngle, targetAngle);
			float desiredVelocity = angleError / smoothTime;

			float speedLimit = Mathf.Max(0f, maximumSpeed);
			if (speedLimit > 0f)
				desiredVelocity = Mathf.Clamp(desiredVelocity, -speedLimit, speedLimit);

			float accelerationLimit = Mathf.Max(0f, maximumAcceleration);
			if (accelerationLimit > 0f) {
				// 목표각에 도달하기 전에 감속할 수 있도록 남은 각도에 따른
				// 정지 가능 속도도 함께 제한합니다.
				float stoppingSpeed = Mathf.Sqrt(
					2f * accelerationLimit * Mathf.Abs(angleError)
				);
				desiredVelocity = Mathf.Clamp(
					desiredVelocity,
					-stoppingSpeed,
					stoppingSpeed
				);
				angularVelocity = Mathf.MoveTowards(
					angularVelocity,
					desiredVelocity,
					accelerationLimit * Time.fixedDeltaTime
				);
			}
			else {
				angularVelocity = desiredVelocity;
			}

			float angleStep = angularVelocity * Time.fixedDeltaTime;
			bool reachesTarget =
				Mathf.Abs(angleStep) >= Mathf.Abs(angleError) &&
				Mathf.Sign(angleStep) == Mathf.Sign(angleError);

			if (reachesTarget) {
				smoothedAngle = targetAngle;
				angularVelocity = 0f;
			}
			else {
				smoothedAngle += angleStep;
			}

			return smoothedAngle;
		}

		private static float StabilizeTiltTarget(
			float targetAngle,
			float deadZone,
			float updateThreshold,
			ref float heldTarget,
			ref bool initialized
		) {
			float stabilizedTarget = ApplyDeadZone(targetAngle, deadZone);

			if (!initialized) {
				heldTarget = stabilizedTarget;
				initialized = true;
				return heldTarget;
			}

			// 중앙 복귀는 지연하지 않습니다. 중앙 밖에서는 누적 변화가 설정한
			// 각도 이상일 때만 목표를 갱신하여 미세 왕복 운동을 억제합니다.
			if (Mathf.Approximately(stabilizedTarget, 0f)) {
				heldTarget = 0f;
			}
			else if (
				Mathf.Abs(Mathf.DeltaAngle(heldTarget, stabilizedTarget)) >=
				Mathf.Max(0f, updateThreshold)
			) {
				heldTarget = stabilizedTarget;
			}

			return heldTarget;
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
