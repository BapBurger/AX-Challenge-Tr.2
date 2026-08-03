using Actuate;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(ActuateAgent))]
public sealed class ActuateAgentSimpleEditor : Editor
{
    private static bool showAdvanced;

    private SerializedProperty motionEnabled;
    private SerializedProperty clientType;
    private SerializedProperty motionGain;
    private SerializedProperty pitchGain;
    private SerializedProperty rollGain;
    private SerializedProperty velocitySmoothingTime;
    private SerializedProperty velocityStopReturnSmoothingTime;
    private SerializedProperty tiltDeadZoneDegrees;
    private SerializedProperty pitchTargetUpdateThresholdDegrees;
    private SerializedProperty rollTargetUpdateThresholdDegrees;
    private SerializedProperty pitchFollowSmoothTime;
    private SerializedProperty rollFollowSmoothTime;
    private SerializedProperty pitchReturnSmoothTime;
    private SerializedProperty rollReturnSmoothTime;

    private void OnEnable()
    {
        motionEnabled = serializedObject.FindProperty("motionEnabled");
        clientType = serializedObject.FindProperty("clientType");
        motionGain = serializedObject.FindProperty("motionGain");
        pitchGain = serializedObject.FindProperty("pitchGain");
        rollGain = serializedObject.FindProperty("rollGain");
        velocitySmoothingTime = serializedObject.FindProperty("velocitySmoothingTime");
        velocityStopReturnSmoothingTime =
            serializedObject.FindProperty("velocityStopReturnSmoothingTime");
        tiltDeadZoneDegrees = serializedObject.FindProperty("tiltDeadZoneDegrees");
        pitchTargetUpdateThresholdDegrees =
            serializedObject.FindProperty("pitchTargetUpdateThresholdDegrees");
        rollTargetUpdateThresholdDegrees =
            serializedObject.FindProperty("rollTargetUpdateThresholdDegrees");
        pitchFollowSmoothTime =
            serializedObject.FindProperty("pitchFollowSmoothTime");
        rollFollowSmoothTime =
            serializedObject.FindProperty("rollFollowSmoothTime");
        pitchReturnSmoothTime =
            serializedObject.FindProperty("pitchReturnSmoothTime");
        rollReturnSmoothTime =
            serializedObject.FindProperty("rollReturnSmoothTime");
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        EditorGUILayout.LabelField("모션시트 간편 설정", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "작은 움직임을 줄일 때는 강도를 낮추지 말고 '미세 움직임 억제'를 올리세요.",
            MessageType.Info
        );

        EditorGUILayout.PropertyField(motionEnabled, new GUIContent("모션 사용"));
        EditorGUILayout.PropertyField(clientType, new GUIContent("연결 방식"));

        EditorGUILayout.Space(5f);
        EditorGUILayout.LabelField("움직임 강도", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(
            motionGain,
            new GUIContent("전체 강도", "모든 모션 출력에 적용되는 전체 배율")
        );
        EditorGUILayout.PropertyField(
            pitchGain,
            new GUIContent("앞뒤 강도 (Pitch)")
        );
        EditorGUILayout.PropertyField(
            rollGain,
            new GUIContent("좌우 강도 (Roll)")
        );

        EditorGUILayout.Space(5f);
        DrawSeatCombinedControls();

        ActuateAgent agent = (ActuateAgent)target;
        GameObject source = agent.GetMotionSource();
        EditorGUILayout.Space(5f);
        using (new EditorGUI.DisabledScope(true))
        {
            EditorGUILayout.TextField(
                "현재 모션 소스",
                source == null ? "연결 전" : source.name
            );
        }

        serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space(8f);
        showAdvanced = EditorGUILayout.Foldout(
            showAdvanced,
            "고급 설정",
            true
        );
        if (showAdvanced)
        {
            EditorGUILayout.HelpBox(
                "아래 값은 간편 슬라이더가 조정하는 원본 세부값입니다.",
                MessageType.None
            );
            DrawDefaultInspector();
        }
    }

    private void DrawSeatCombinedControls()
    {
        float smoothness = Mathf.InverseLerp(
            0.01f,
            0.06f,
            pitchFollowSmoothTime.floatValue
        );
        EditorGUI.BeginChangeCheck();
        smoothness = EditorGUILayout.Slider(
            new GUIContent(
                "움직임 부드러움",
                "높을수록 차량의 갑작스러운 움직임을 천천히 따라갑니다."
            ),
            smoothness,
            0f,
            1f
        );
        if (EditorGUI.EndChangeCheck())
            ApplySeatSmoothness(smoothness);

        float microSuppression = Mathf.InverseLerp(
            0.05f,
            0.45f,
            pitchTargetUpdateThresholdDegrees.floatValue
        );
        EditorGUI.BeginChangeCheck();
        microSuppression = EditorGUILayout.Slider(
            new GUIContent(
                "미세 움직임 억제",
                "높을수록 작은 차체 떨림을 무시해 모터 잔동작을 줄입니다."
            ),
            microSuppression,
            0f,
            1f
        );
        if (EditorGUI.EndChangeCheck())
            ApplyMicroMotionSuppression(microSuppression);

        float returnSpeed = Mathf.InverseLerp(
            0.04f,
            0.004f,
            pitchReturnSmoothTime.floatValue
        );
        EditorGUI.BeginChangeCheck();
        returnSpeed = EditorGUILayout.Slider(
            new GUIContent(
                "중앙 복귀 속도",
                "높을수록 가속·회전이 끝난 뒤 중앙으로 빠르게 돌아옵니다."
            ),
            returnSpeed,
            0f,
            1f
        );
        if (EditorGUI.EndChangeCheck())
            ApplyReturnSpeed(returnSpeed);
    }

    private void ApplySeatSmoothness(float value)
    {
        velocitySmoothingTime.floatValue = Mathf.Lerp(0.015f, 0.055f, value);
        pitchFollowSmoothTime.floatValue = Mathf.Lerp(0.01f, 0.06f, value);
        rollFollowSmoothTime.floatValue = Mathf.Lerp(0.012f, 0.07f, value);
    }

    private void ApplyMicroMotionSuppression(float value)
    {
        tiltDeadZoneDegrees.floatValue = Mathf.Lerp(0.03f, 0.30f, value);
        pitchTargetUpdateThresholdDegrees.floatValue =
            Mathf.Lerp(0.05f, 0.45f, value);
        rollTargetUpdateThresholdDegrees.floatValue =
            Mathf.Lerp(0.06f, 0.50f, value);
    }

    private void ApplyReturnSpeed(float value)
    {
        velocityStopReturnSmoothingTime.floatValue =
            Mathf.Lerp(0.03f, 0.008f, value);
        pitchReturnSmoothTime.floatValue = Mathf.Lerp(0.04f, 0.004f, value);
        rollReturnSmoothTime.floatValue = Mathf.Lerp(0.045f, 0.005f, value);
    }
}

[CustomEditor(typeof(NWHAutonomousDriver))]
public sealed class NWHAutonomousDriverSimpleEditor : Editor
{
    private static bool showAdvanced;

    private SerializedProperty defaultMaxSpeed;
    private SerializedProperty minCornerSpeed;
    private SerializedProperty targetSmoothingSpeed;
    private SerializedProperty steeringSmoothness;
    private SerializedProperty maxSteeringChangePerSecond;
    private SerializedProperty sharpTurnMaxSteeringChangePerSecond;
    private SerializedProperty steeringDeadZoneDegrees;
    private SerializedProperty speedControlDeadZone;
    private SerializedProperty throttleRiseSmoothTime;
    private SerializedProperty throttleReleaseSmoothTime;
    private SerializedProperty brakeRiseSmoothTime;
    private SerializedProperty brakeReleaseSmoothTime;
    private SerializedProperty emergencyBrakeRiseSmoothTime;

    private void OnEnable()
    {
        defaultMaxSpeed = serializedObject.FindProperty("defaultMaxSpeed");
        minCornerSpeed = serializedObject.FindProperty("minCornerSpeed");
        targetSmoothingSpeed =
            serializedObject.FindProperty("targetSmoothingSpeed");
        steeringSmoothness = serializedObject.FindProperty("steeringSmoothness");
        maxSteeringChangePerSecond =
            serializedObject.FindProperty("maxSteeringChangePerSecond");
        sharpTurnMaxSteeringChangePerSecond = serializedObject.FindProperty(
            "sharpTurnMaxSteeringChangePerSecond"
        );
        steeringDeadZoneDegrees =
            serializedObject.FindProperty("steeringDeadZoneDegrees");
        speedControlDeadZone =
            serializedObject.FindProperty("speedControlDeadZone");
        throttleRiseSmoothTime =
            serializedObject.FindProperty("throttleRiseSmoothTime");
        throttleReleaseSmoothTime =
            serializedObject.FindProperty("throttleReleaseSmoothTime");
        brakeRiseSmoothTime =
            serializedObject.FindProperty("brakeRiseSmoothTime");
        brakeReleaseSmoothTime =
            serializedObject.FindProperty("brakeReleaseSmoothTime");
        emergencyBrakeRiseSmoothTime =
            serializedObject.FindProperty("emergencyBrakeRiseSmoothTime");
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        EditorGUILayout.LabelField("자동차 움직임 간편 설정", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "차체 잔떨림은 '잔동작 억제', 전체 반응은 조향 및 가감속 슬라이더로 조정합니다.",
            MessageType.Info
        );

        EditorGUILayout.PropertyField(
            defaultMaxSpeed,
            new GUIContent("직선 최고속도 (m/s)")
        );
        EditorGUILayout.PropertyField(
            minCornerSpeed,
            new GUIContent("코너 최저속도 (m/s)")
        );

        DrawVehicleCombinedControls();

        NWHAutonomousDriver driver = (NWHAutonomousDriver)target;
        EditorGUILayout.Space(5f);
        using (new EditorGUI.DisabledScope(true))
        {
            EditorGUILayout.IntField(
                "현재 웨이포인트",
                driver.currentWaypointIndex
            );
            EditorGUILayout.FloatField(
                "현재 속도 (km/h)",
                driver.currentSpeedKmPerHour
            );
        }

        serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space(8f);
        showAdvanced = EditorGUILayout.Foldout(
            showAdvanced,
            "고급 설정",
            true
        );
        if (showAdvanced)
        {
            EditorGUILayout.HelpBox(
                "웨이포인트, 이벤트와 개별 보간값은 여기서 확인할 수 있습니다.",
                MessageType.None
            );
            DrawDefaultInspector();
        }
    }

    private void DrawVehicleCombinedControls()
    {
        float steeringResponse = Mathf.InverseLerp(
            1f,
            5f,
            maxSteeringChangePerSecond.floatValue
        );
        EditorGUI.BeginChangeCheck();
        steeringResponse = EditorGUILayout.Slider(
            new GUIContent(
                "조향 반응",
                "높을수록 웨이포인트 방향으로 빠르게 조향합니다."
            ),
            steeringResponse,
            0f,
            1f
        );
        if (EditorGUI.EndChangeCheck())
            ApplySteeringResponse(steeringResponse);

        float drivingSmoothness = Mathf.InverseLerp(
            0.08f,
            0.35f,
            throttleRiseSmoothTime.floatValue
        );
        EditorGUI.BeginChangeCheck();
        drivingSmoothness = EditorGUILayout.Slider(
            new GUIContent(
                "가감속 부드러움",
                "높을수록 가속과 브레이크가 천천히 연결됩니다."
            ),
            drivingSmoothness,
            0f,
            1f
        );
        if (EditorGUI.EndChangeCheck())
            ApplyDrivingSmoothness(drivingSmoothness);

        float jitterSuppression = Mathf.InverseLerp(
            0.5f,
            2.5f,
            steeringDeadZoneDegrees.floatValue
        );
        EditorGUI.BeginChangeCheck();
        jitterSuppression = EditorGUILayout.Slider(
            new GUIContent(
                "차체 잔동작 억제",
                "높을수록 작은 조향·속도 오차에 반응하지 않습니다."
            ),
            jitterSuppression,
            0f,
            1f
        );
        if (EditorGUI.EndChangeCheck())
            ApplyVehicleJitterSuppression(jitterSuppression);
    }

    private void ApplySteeringResponse(float value)
    {
        targetSmoothingSpeed.floatValue = Mathf.Lerp(1.5f, 5f, value);
        steeringSmoothness.floatValue = Mathf.Lerp(2f, 8f, value);
        maxSteeringChangePerSecond.floatValue = Mathf.Lerp(1f, 5f, value);
        sharpTurnMaxSteeringChangePerSecond.floatValue =
            Mathf.Lerp(2.5f, 8f, value);
    }

    private void ApplyDrivingSmoothness(float value)
    {
        throttleRiseSmoothTime.floatValue = Mathf.Lerp(0.08f, 0.35f, value);
        throttleReleaseSmoothTime.floatValue = Mathf.Lerp(0.04f, 0.16f, value);
        brakeRiseSmoothTime.floatValue = Mathf.Lerp(0.05f, 0.25f, value);
        brakeReleaseSmoothTime.floatValue = Mathf.Lerp(0.04f, 0.16f, value);
        emergencyBrakeRiseSmoothTime.floatValue =
            Mathf.Lerp(0.02f, 0.08f, value);
    }

    private void ApplyVehicleJitterSuppression(float value)
    {
        steeringDeadZoneDegrees.floatValue = Mathf.Lerp(0.5f, 2.5f, value);
        speedControlDeadZone.floatValue = Mathf.Lerp(0.05f, 0.70f, value);
    }
}
