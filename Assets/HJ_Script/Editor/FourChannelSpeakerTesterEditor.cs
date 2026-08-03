using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(FourChannelSpeakerTester))]
public sealed class FourChannelSpeakerTesterEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        DrawDefaultInspector();
        serializedObject.ApplyModifiedProperties();

        FourChannelSpeakerTester tester = (FourChannelSpeakerTester)target;

        EditorGUILayout.Space(10f);
        EditorGUILayout.LabelField("4-Channel Output Status", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Active Speaker Mode", tester.ActiveSpeakerMode.ToString());
        EditorGUILayout.LabelField("Driver Capability", tester.DriverCapabilities.ToString());

        if (tester.IsQuadOutputActive)
        {
            EditorGUILayout.HelpBox(
                "Unity가 Quad 출력으로 동작 중입니다. 테스트 톤으로 실제 스피커 연결과 채널 순서를 확인하세요.",
                MessageType.Info
            );
        }
        else
        {
            EditorGUILayout.HelpBox(
                "현재 출력이 Quad가 아닙니다. Windows 기본 출력 장치를 4채널로 설정한 뒤 Unity를 다시 시작하세요.",
                MessageType.Warning
            );
        }

        if (!Application.isPlaying)
        {
            EditorGUILayout.HelpBox("테스트 버튼은 Play Mode에서 사용할 수 있습니다.", MessageType.None);
        }

        EditorGUILayout.Space(6f);
        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            DrawChannelButton(tester, 0, "Test 1 - Front Left");
            DrawChannelButton(tester, 1, "Test 2 - Front Right");
            DrawChannelButton(tester, 2, "Test 3 - Rear Left");
            DrawChannelButton(tester, 3, "Test 4 - Rear Right");

            EditorGUILayout.Space(4f);
            if (GUILayout.Button("Test All Enabled Speakers In Sequence", GUILayout.Height(28f)))
                tester.TestEnabledSpeakersSequentially();

            if (GUILayout.Button("Stop Test"))
                tester.StopTest();
        }

        if (Application.isPlaying && tester.ActiveTestChannel >= 0)
        {
            EditorGUILayout.HelpBox(
                $"Testing Speaker {tester.ActiveTestChannel + 1}",
                MessageType.Info
            );
            Repaint();
        }
    }

    private static void DrawChannelButton(
        FourChannelSpeakerTester tester,
        int channelIndex,
        string label
    )
    {
        using (new EditorGUI.DisabledScope(!tester.IsChannelEnabled(channelIndex)))
        {
            if (GUILayout.Button(label))
                tester.TestSpeaker(channelIndex);
        }
    }
}
