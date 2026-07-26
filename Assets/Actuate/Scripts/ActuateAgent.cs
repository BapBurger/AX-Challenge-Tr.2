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
		[Tooltip("속도 텔레메트리가 목표의 약 99%에 도달하는 시간입니다. 0 = 즉시 반영.")]
		public float velocitySmoothingTime = 0.03f;

		[Range(0f, 0.1f)]
		[Tooltip("차량 정지 시 속도 텔레메트리가 약 99%까지 0으로 복귀하는 시간입니다. 0 = 즉시 복귀.")]
		public float velocityStopReturnSmoothingTime = 0.012f;

		[Range(0f, 1f)]
		[Tooltip("이 속도(m/s) 이하를 완전 정지로 판단하여 빠른 복귀 필터를 사용합니다.")]
		public float telemetryStopSpeedThreshold = 0.2f;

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
		[Tooltip("Pitch 데드존 경계에서 원래 움직임으로 부드럽게 이어지는 전환 폭입니다. 목표값을 붙잡지 않으므로 계단식 움직임을 만들지 않습니다.")]
		public float pitchTargetUpdateThresholdDegrees = 0.18f;

		[Range(0f, 1f)]
		[Tooltip("Roll 데드존 경계에서 원래 움직임으로 부드럽게 이어지는 전환 폭입니다. 목표값을 붙잡지 않으므로 계단식 움직임을 만들지 않습니다.")]
		public float rollTargetUpdateThresholdDegrees = 0.22f;

		[Range(0f, 20f)]
		[Tooltip("Actuate로 보내는 최대 Pitch 각도입니다. 0 = 제한 없음.")]
		public float maxPitchDegrees = 10f;

		[Range(0f, 20f)]
		[Tooltip("Actuate로 보내는 최대 Roll 각도입니다. 0 = 제한 없음.")]
		public float maxRollDegrees = 10f;

		[Header("Pitch Smoothing")]
		[Range(0f, 0.2f)]
		[Tooltip("차량의 Pitch를 따라갈 때 목표의 약 99%에 도달하는 시간입니다. 0 = 즉시 반영.")]
		public float pitchFollowSmoothTime = 0.05f;

		[Range(0f, 0.2f)]
		[Tooltip("Pitch가 중앙으로 돌아올 때 목표의 약 99%에 도달하는 시간입니다. Follow보다 작게 두면 더 빠르게 복귀합니다. 0 = 즉시 반영.")]
		public float pitchReturnSmoothTime = 0.025f;

		[Header("Roll Smoothing")]
		[Range(0f, 0.2f)]
		[Tooltip("차량의 Roll을 따라갈 때 목표의 약 99%에 도달하는 시간입니다. 0 = 즉시 반영.")]
		public float rollFollowSmoothTime = 0.06f;

		[Range(0f, 0.2f)]
		[Tooltip("Roll이 중앙으로 돌아올 때 목표의 약 99%에 도달하는 시간입니다. Follow보다 작게 두면 더 빠르게 복귀합니다. 0 = 즉시 반영.")]
		public float rollReturnSmoothTime = 0.035f;

		private const float GainChangeSpeed = 2f;
		private const float NinetyNinePercentResponse = 4.6051702f;
		private float appliedMotionGain;
		private float appliedPitchGain;
		private float appliedRollGain;
		private float smoothedPitch;
		private bool pitchFilterInitialized;
		private float smoothedRoll;
		private bool rollFilterInitialized;
		private Vector3 limitedVelocity;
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
			rollFilterInitialized = false;

			// no motionSource so we're done here
			if (this.motionSource == null)
				return;

			previousPosition = motionSource.transform.position;
			filteredVelocity = (motionSourceRigidbody != null
				? motionSourceRigidbody.velocity
				: Vector3.zero) * appliedMotionGain;
			limitedVelocity = filteredVelocity;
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
				limitedVelocity = targetVelocity;
				filteredVelocity = targetVelocity;
				velocityFilterInitialized = true;
				return filteredVelocity;
			}

			float stopThreshold = Mathf.Max(0f, telemetryStopSpeedThreshold);
			bool targetIsStopped =
				targetVelocity.sqrMagnitude <= stopThreshold * stopThreshold;
			Vector3 continuousTargetVelocity = targetIsStopped
				? Vector3.zero
				: targetVelocity;

			// 속도 변화량 제한은 정지 후에도 가상의 속도를 남겨 복귀를 늦출 수 있으므로
			// 명시적으로 켠 경우에만 적용합니다.
			float accelerationLimit = useTelemetryAccelerationLimit
				? Mathf.Max(0f, maxTelemetryAcceleration)
				: 0f;
			limitedVelocity = accelerationLimit <= 0f
				? continuousTargetVelocity
				: Vector3.MoveTowards(
					limitedVelocity,
					continuousTargetVelocity,
					accelerationLimit * Time.fixedDeltaTime
				);

			bool returningAfterStop =
				targetIsStopped &&
				filteredVelocity.sqrMagnitude >
					continuousTargetVelocity.sqrMagnitude;
			float smoothingTime = returningAfterStop
				? Mathf.Max(0f, velocityStopReturnSmoothingTime)
				: Mathf.Max(0f, velocitySmoothingTime);
			float alpha = smoothingTime <= 0f
				? 1f
				: 1f - Mathf.Exp(
					-NinetyNinePercentResponse *
					Time.fixedDeltaTime /
					smoothingTime
				);

			// 추가 적분이나 2단 평활화를 사용하지 않고 목표 속도를 바로 추종합니다.
			filteredVelocity = Vector3.Lerp(
				filteredVelocity,
				limitedVelocity,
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

			gainedPitch = ApplyTiltNoiseGate(
				gainedPitch,
				tiltDeadZoneDegrees,
				pitchTargetUpdateThresholdDegrees
			);
			gainedRoll = ApplyTiltNoiseGate(
				gainedRoll,
				tiltDeadZoneDegrees,
				rollTargetUpdateThresholdDegrees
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
				ref pitchFilterInitialized,
				pitchFollowSmoothTime,
				pitchReturnSmoothTime
			);
		}

		private float SmoothRoll(float targetRoll) {
			return SmoothTiltAxis(
				targetRoll,
				ref smoothedRoll,
				ref rollFilterInitialized,
				rollFollowSmoothTime,
				rollReturnSmoothTime
			);
		}

		private static float SmoothTiltAxis(
			float targetAngle,
			ref float smoothedAngle,
			ref bool initialized,
			float followSmoothTime,
			float returnSmoothTime
		) {
			if (!initialized) {
				smoothedAngle = targetAngle;
				initialized = true;
				return smoothedAngle;
			}

			bool returningToCenter = Mathf.Abs(targetAngle) < Mathf.Abs(smoothedAngle);
			float smoothTime = returningToCenter
				? Mathf.Max(0f, returnSmoothTime)
				: Mathf.Max(0f, followSmoothTime);

			if (smoothTime <= 0f) {
				smoothedAngle = targetAngle;
				return smoothedAngle;
			}

			float deltaTime = Mathf.Max(0.0001f, Time.fixedDeltaTime);
			float alpha = 1f - Mathf.Exp(
				-NinetyNinePercentResponse * deltaTime / smoothTime
			);
			smoothedAngle = Mathf.LerpAngle(
				smoothedAngle,
				targetAngle,
				alpha
			);

			if (Mathf.Abs(Mathf.DeltaAngle(smoothedAngle, targetAngle)) < 0.001f)
				smoothedAngle = targetAngle;

			return smoothedAngle;
		}

		private static float ApplyTiltNoiseGate(
			float targetAngle,
			float deadZone,
			float transitionWidth
		) {
			float threshold = Mathf.Max(0f, deadZone);
			float magnitude = Mathf.Abs(targetAngle);
			if (magnitude <= threshold)
				return 0f;

			float width = Mathf.Max(0f, transitionWidth);
			if (width <= 0f)
				return ApplyDeadZone(targetAngle, threshold);

			// 데드존 끝에서 원래 입력까지 SmoothStep으로 이어 붙입니다.
			// 큰 움직임은 원래 세기를 유지하고, 경계에서도 값과 기울기가
			// 연속이므로 목표각이 한 번에 튀지 않습니다.
			float blend = Mathf.Clamp01((magnitude - threshold) / width);
			blend = blend * blend * (3f - 2f * blend);
			return targetAngle * blend;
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
