using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(VehicleAudioRoutingController))]
public sealed class VehicleAudioRoutingControllerEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        DrawDefaultInspector();
        serializedObject.ApplyModifiedProperties();

        var controller = (VehicleAudioRoutingController)target;
        EditorGUILayout.Space(10f);
        EditorGUILayout.LabelField("Audio Route Status", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Vehicle Sources", controller.BoundSourceCount.ToString());
        EditorGUILayout.LabelField(
            "External X4",
            controller.ExternalDeviceReady
                ? controller.ActiveExternalDeviceName
                : "Not connected");

        EditorGUILayout.HelpBox(
            "Alert와 Video는 Unity 기본 출력(Quest)으로 바로 재생됩니다. " +
            "이 컴포넌트는 차량음만 Sound Blaster X4로 보냅니다.",
            MessageType.Info);

        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            if (GUILayout.Button("Reconnect X4"))
                controller.ReconnectExternalSpeakerDevice();
            if (GUILayout.Button("Test Front / Rear Channels"))
                controller.PlayExternalSpeakerTest();
        }

        if (!Application.isPlaying)
            EditorGUILayout.HelpBox("상태와 테스트 버튼은 Play Mode에서 활성화됩니다.", MessageType.None);

        if (Application.isPlaying)
            Repaint();
    }
}
