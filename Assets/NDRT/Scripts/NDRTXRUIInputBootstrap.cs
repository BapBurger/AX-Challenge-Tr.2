using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;

/// <summary>
/// Configures Unity's tracked-device UI input to use the controller aim pose.
/// The default Input System UI actions use the grip pose, which does not line up
/// with the ray shown by Quest controllers.
/// </summary>
public static class NDRTXRUIInputBootstrap
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Configure()
    {
        EventSystem eventSystem = Object.FindObjectOfType<EventSystem>();
        if (eventSystem == null)
        {
            Debug.LogWarning("[NDRT UI] EventSystem was not found.");
            return;
        }

        InputSystemUIInputModule inputModule =
            eventSystem.GetComponent<InputSystemUIInputModule>();

        if (inputModule == null)
        {
            Debug.LogWarning("[NDRT UI] InputSystemUIInputModule was not found.");
            return;
        }

        OverrideTrackedPoseBinding(
            inputModule.trackedDevicePosition?.action,
            "<XRController>/pointerPosition");

        OverrideTrackedPoseBinding(
            inputModule.trackedDeviceOrientation?.action,
            "<XRController>/pointerRotation");

        Transform trackingSpace = FindTransform("TrackingSpace");
        if (trackingSpace != null)
        {
            inputModule.xrTrackingOrigin = trackingSpace;
        }

        Camera eventCamera = null;
        Transform centerEye = FindTransform("CenterEyeAnchor");
        if (centerEye != null)
        {
            centerEye.TryGetComponent(out eventCamera);
        }

        ConfigureCanvas(FindCanvas("NDRTCanvas"), eventCamera);
        ConfigureCanvas(
            FindChildCanvas("CurvedUnityCanvas", "Unity Canvas"),
            eventCamera);
        ConfigureCanvas(FindCanvas("NDRTControlsCanvas"), eventCamera);

        inputModule.enabled = true;
        Debug.Log("[NDRT UI] Quest controller aim-pose UI input configured.");
    }

    private static void ConfigureCanvas(Canvas canvas, Camera eventCamera)
    {
        if (canvas == null)
        {
            return;
        }

        if (eventCamera != null)
        {
            canvas.worldCamera = eventCamera;
        }

        if (canvas.GetComponent<TrackedDeviceRaycaster>() == null)
        {
            canvas.gameObject.AddComponent<TrackedDeviceRaycaster>();
        }
    }

    private static void OverrideTrackedPoseBinding(
        InputAction action,
        string overridePath)
    {
        if (action == null)
        {
            return;
        }

        bool wasEnabled = action.enabled;
        if (wasEnabled)
        {
            action.Disable();
        }

        for (int i = 0; i < action.bindings.Count; i++)
        {
            InputBinding binding = action.bindings[i];
            if (binding.path != null &&
                binding.path.Contains("<XRController>"))
            {
                action.ApplyBindingOverride(
                    i,
                    new InputBinding { overridePath = overridePath });
            }
        }

        if (wasEnabled)
        {
            action.Enable();
        }
    }

    private static Transform FindTransform(string objectName)
    {
        GameObject target = GameObject.Find(objectName);
        return target != null ? target.transform : null;
    }

    private static Canvas FindCanvas(string objectName)
    {
        GameObject target = GameObject.Find(objectName);
        return target != null ? target.GetComponent<Canvas>() : null;
    }

    private static Canvas FindChildCanvas(string rootName, string canvasName)
    {
        GameObject root = GameObject.Find(rootName);
        if (root == null)
        {
            return null;
        }

        Canvas[] canvases = root.GetComponentsInChildren<Canvas>(true);
        foreach (Canvas canvas in canvases)
        {
            if (canvas.name == canvasName)
            {
                return canvas;
            }
        }

        return null;
    }
}
