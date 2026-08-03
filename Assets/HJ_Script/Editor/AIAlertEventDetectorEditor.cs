using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(AIAlertEventDetector))]
public sealed class AIAlertEventDetectorEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        DrawDefaultInspector();
        serializedObject.ApplyModifiedProperties();

        var detector = (AIAlertEventDetector)target;

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("Detector Status", EditorStyles.boldLabel);
        EditorGUILayout.LabelField(
            "Autonomous Driver",
            detector.AutonomousDriver == null ? "Not Found" : detector.AutonomousDriver.name
        );
        EditorGUILayout.LabelField("Last Alert", detector.LastAlertType.ToString());
        EditorGUILayout.LabelField("Last Waypoint", detector.LastAlertWaypoint.ToString());
        EditorGUILayout.LabelField("Last Distance", $"{detector.LastAlertDistance:0.0} m");
        EditorGUILayout.LabelField("Last ETA", $"{detector.LastAlertSeconds:0.00} s");

        if (detector.AutonomousDriver == null)
        {
            EditorGUILayout.HelpBox(
                "NWHAutonomousDriver was not found. Click Auto Find References after the vehicle is in the scene.",
                MessageType.Warning
            );
        }

        if (GUILayout.Button("Auto Find References", GUILayout.Height(25f)))
        {
            Undo.RecordObject(detector, "Auto Find AI Alert References");
            detector.AutoFindReferences();
            EditorUtility.SetDirty(detector);
        }

        if (GUILayout.Button("Reset Trigger State"))
            detector.ResetTriggerState();

        EditorGUILayout.Space(5f);
        EditorGUILayout.LabelField("Manual Alert Tests", EditorStyles.boldLabel);
        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            DrawTestButton(detector, AIAlertType.LeftTurn, "Test Left Turn");
            DrawTestButton(detector, AIAlertType.RightTurn, "Test Right Turn");
            DrawTestButton(detector, AIAlertType.SpeedBump, "Test Speed Bump");
            DrawTestButton(detector, AIAlertType.HardDeceleration, "Test Hard Deceleration");
            DrawTestButton(detector, AIAlertType.EmergencyStop, "Test Emergency Stop");
        }

        if (!Application.isPlaying)
            EditorGUILayout.HelpBox("Manual tests are available in Play Mode.", MessageType.None);

        if (Application.isPlaying)
            Repaint();
    }

    private static void DrawTestButton(
        AIAlertEventDetector detector,
        AIAlertType type,
        string label
    )
    {
        if (GUILayout.Button(label))
            detector.TriggerManual(type);
    }
}
