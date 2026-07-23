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
        EditorGUILayout.LabelField("Routing Status", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Unity Speaker Mode", controller.ActiveSpeakerMode.ToString());
        EditorGUILayout.LabelField("Bound Audio Sources", controller.BoundSourceCount.ToString());
        EditorGUILayout.LabelField("Active Audio Listener", controller.HasActiveListener ? "Found" : "Not Found");
        EditorGUILayout.LabelField("Quest Backend", controller.QuestBackendReady ? "Ready" : "Not Connected");

        if (controller.IsQuadOutputActive)
        {
            EditorGUILayout.HelpBox(
                "Quad output is active. Front, Rear, and Front And Rear routes can use all four speaker channels.",
                MessageType.Info
            );
        }
        else
        {
            EditorGUILayout.HelpBox(
                "Unity is not currently using Quad output. Front/Rear routes can be downmixed until Windows and Unity are both configured for four channels.",
                MessageType.Warning
            );
        }

        if (controller.HasQuestRoutes && !controller.QuestBackendReady)
        {
            EditorGUILayout.HelpBox(
                controller.fallbackToExternalSpeakers
                    ? "A Quest 3 route is selected, but no Quest backend is ready. It will fall back to the external speakers."
                    : "A Quest 3 route is selected, but no Quest backend is ready. It will be muted.",
                MessageType.Warning
            );
        }

        if (controller.rearSpeakerLevel > 1f)
        {
            EditorGUILayout.HelpBox(
                $"Rear output is boosted to {controller.rearSpeakerLevel:0.00}x. Reduce it if the rear speakers crackle or distort.",
                MessageType.Warning
            );
        }

        EditorGUILayout.HelpBox(
            controller.externalSpeakerRoutingMode == ExternalSpeakerRoutingMode.DirectQuadChannels
                ? "Direct Quad Channels maps Front to channels 1/2 and Rear to channels 3/4 without relying on 3D panning. This is the recommended mode for fixed four-speaker installations."
                : "Spatial Panning places synchronized sources in front of and behind the AudioListener. Rear level can vary depending on Unity's speaker panner and driver layout.",
            MessageType.None
        );

        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            if (GUILayout.Button("Rebuild Routes Now", GUILayout.Height(28f)))
                controller.RebuildRoutes();
        }

        if (!Application.isPlaying)
            EditorGUILayout.HelpBox("Routing becomes active in Play Mode.", MessageType.None);

        if (Application.isPlaying)
            Repaint();
    }
}
