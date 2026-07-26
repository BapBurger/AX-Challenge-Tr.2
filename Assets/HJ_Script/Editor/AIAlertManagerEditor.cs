using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[CustomEditor(typeof(AIAlertManager))]
public sealed class AIAlertManagerEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        DrawDefaultInspector();
        serializedObject.ApplyModifiedProperties();

        var manager = (AIAlertManager)target;

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("AI Alert Status", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("System", manager.IsSystemActive ? "On" : "Off");
        EditorGUILayout.LabelField("Visual", manager.visualAlertsEnabled ? "On" : "Off");
        EditorGUILayout.LabelField("Auditory", manager.auditoryAlertsEnabled ? "On" : "Off");
        EditorGUILayout.LabelField("Haptic", manager.hapticAlertsEnabled ? "On" : "Off");

        if (manager.VisualAlertsRoot == null ||
            manager.AuditoryAlertsRoot == null ||
            manager.HapticAlertsRoot == null)
        {
            EditorGUILayout.HelpBox(
                "One or more child roots are missing. Use Auto Assign after checking the hierarchy names.",
                MessageType.Warning
            );
        }

        if (GUILayout.Button("Auto Assign Child Objects", GUILayout.Height(26f)))
        {
            Undo.RecordObject(manager, "Auto Assign AI Alert Children");
            manager.AutoAssignChildren();
            EditorUtility.SetDirty(manager);
        }

        if (Application.isPlaying && GUILayout.Button("Apply Toggle Settings Now"))
            manager.ApplySettings();
    }
}

public static class AIAlertHierarchyCreator
{
    [MenuItem("GameObject/AI Alert/Create AI Alert System", false, 10)]
    private static void CreateAIAlertSystem(MenuCommand menuCommand)
    {
        Transform centerEyeAnchor = FindSceneTransform("CenterEyeAnchor");
        Transform requestedParent = (menuCommand.context as GameObject)?.transform;
        Transform parent = centerEyeAnchor != null ? centerEyeAnchor : requestedParent;

        Transform existing = FindSceneTransform("AI Alert System");
        GameObject root;
        if (existing != null)
        {
            root = existing.gameObject;
            if (parent != null && existing.parent != parent)
                Undo.SetTransformParent(existing, parent, "Move AI Alert System");
        }
        else
        {
            root = CreateChild(parent, "AI Alert System");
        }

        Transform visual = GetOrCreateChild(root.transform, "Visual Alerts");
        GetOrCreateChild(visual, "Analysis Status");
        GetOrCreateChild(visual, "Center Event Alert");
        SetInitiallyInactive(GetOrCreateChild(visual, "Left Turn Alert"));
        SetInitiallyInactive(GetOrCreateChild(visual, "Right Turn Alert"));
        SetInitiallyInactive(GetOrCreateChild(visual, "Speed Bump Alert"));
        SetInitiallyInactive(GetOrCreateChild(visual, "Hard Deceleration Alert"));
        SetInitiallyInactive(GetOrCreateChild(visual, "Emergency Stop Alert"));

        Transform auditory = GetOrCreateChild(root.transform, "Auditory Alerts");
        GetOrCreateAudioSource(auditory, "Left Alert Audio", -1f);
        GetOrCreateAudioSource(auditory, "Right Alert Audio", 1f);
        GetOrCreateAudioSource(auditory, "Both Alert Audio", 0f);

        GetOrCreateChild(root.transform, "Haptic Alerts");

        AIAlertManager manager = root.GetComponent<AIAlertManager>();
        if (manager == null)
            manager = Undo.AddComponent<AIAlertManager>(root);

        AIAlertEventDetector detector = root.GetComponent<AIAlertEventDetector>();
        if (detector == null)
            detector = Undo.AddComponent<AIAlertEventDetector>(root);

        AIAlertFeedbackPlayer feedback = root.GetComponent<AIAlertFeedbackPlayer>();
        if (feedback == null)
            feedback = Undo.AddComponent<AIAlertFeedbackPlayer>(root);

        manager.AutoAssignChildren();
        manager.ApplySettings();
        detector.AutoFindReferences();
        feedback.AutoFindReferences();
        EditorUtility.SetDirty(manager);
        EditorUtility.SetDirty(detector);
        EditorUtility.SetDirty(feedback);

        if (root.scene.IsValid())
            EditorSceneManager.MarkSceneDirty(root.scene);

        Selection.activeGameObject = root;
        EditorGUIUtility.PingObject(root);
    }

    private static GameObject CreateChild(Transform parent, string objectName)
    {
        var child = new GameObject(objectName);
        Undo.RegisterCreatedObjectUndo(child, "Create " + objectName);
        if (parent != null)
            Undo.SetTransformParent(child.transform, parent, "Parent " + objectName);
        ResetLocalTransform(child.transform);
        return child;
    }

    private static Transform GetOrCreateChild(Transform parent, string childName)
    {
        Transform child = parent.Find(childName);
        return child != null ? child : CreateChild(parent, childName).transform;
    }

    private static AudioSource GetOrCreateAudioSource(
        Transform parent,
        string childName,
        float stereoPan
    )
    {
        Transform child = GetOrCreateChild(parent, childName);
        AudioSource source = child.GetComponent<AudioSource>();
        if (source == null)
            source = Undo.AddComponent<AudioSource>(child.gameObject);

        Undo.RecordObject(source, "Configure AI Alert Audio");
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;
        source.panStereo = stereoPan;
        EditorUtility.SetDirty(source);
        return source;
    }

    private static void SetInitiallyInactive(Transform target)
    {
        if (target == null || !target.gameObject.activeSelf)
            return;

        Undo.RecordObject(target.gameObject, "Disable AI Alert Visual");
        target.gameObject.SetActive(false);
    }

    private static Transform FindSceneTransform(string objectName)
    {
        Transform[] transforms = Resources.FindObjectsOfTypeAll<Transform>();
        for (int i = 0; i < transforms.Length; i++)
        {
            Transform candidate = transforms[i];
            if (candidate.name == objectName && candidate.gameObject.scene.IsValid())
                return candidate;
        }

        return null;
    }

    private static void ResetLocalTransform(Transform target)
    {
        target.localPosition = Vector3.zero;
        target.localRotation = Quaternion.identity;
        target.localScale = Vector3.one;
    }
}
