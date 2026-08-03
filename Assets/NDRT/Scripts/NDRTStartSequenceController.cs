using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// Holds a fixed exterior MainScene camera while the vehicle arrives, then
/// hands control to the existing demo UI after CALM RIDE Play is pressed.
/// Vehicle driving remains controlled exclusively by the scene's original
/// StartVehicleButton.
/// </summary>
[DisallowMultipleComponent]
public sealed class NDRTStartSequenceController : MonoBehaviour
{
    [Header("Scene References")]
    [SerializeField] private Transform cameraRig;
    [SerializeField] private Camera gameplayCamera;
    [SerializeField] private Transform vehicleRoot;
    [SerializeField] private NWHAutonomousDriver autonomousDriver;
    [SerializeField] private GameObject[] gameplayUiRoots;

    [Header("Fixed Intro Camera")]
    [Tooltip("Fixed camera position relative to the vehicle's parked pose. " +
        "X=side, Y=up, Z=front.")]
    [SerializeField] private Vector3 fixedCameraVehicleLocalOffset =
        new Vector3(-3.8f, 0.8f, 0.6f);

    [Header("Vehicle Arrival")]
    [Min(3f)]
    [SerializeField] private float vehicleArrivalDuration = 5.5f;

    [Min(3f)]
    [Tooltip("How far behind its parked pose the vehicle begins the intro.")]
    [SerializeField] private float vehicleArrivalDistance = 7.5f;

    [Min(0f)]
    [Tooltip("How far in front of the original demo start pose the vehicle " +
        "stops for the CALM RIDE screen.")]
    [SerializeField] private float introStopForwardOffset = 2.5f;

    [Header("CALM RIDE Panel")]
    [Min(0.1f)]
    [SerializeField] private float panelFadeInDuration = 0.7f;

    [Min(0.1f)]
    [SerializeField] private float panelFadeOutDuration = 0.35f;

    [Min(0.2f)]
    [SerializeField] private float panelDistanceFromCamera = 1.2f;

    [Min(0.0001f)]
    [SerializeField] private float panelWorldScale = 0.00082f;

    private readonly List<GameObject> hiddenGameplayUi = new List<GameObject>();

    private Transform originalRigParent;
    private Vector3 originalRigLocalPosition;
    private Quaternion originalRigLocalRotation;
    private Vector3 originalRigLocalScale;
    private float originalFarClipPlane;
    private bool originalOcclusionCulling;

    private CanvasGroup startPanelCanvasGroup;
    private GameObject startPanelRoot;
    private Vector3 introCameraPosition;
    private Quaternion introCameraRotation;
    private Vector3 parkedVehiclePosition;
    private Quaternion parkedVehicleRotation;
    private Vector3 introVehicleStopPosition;
    private Quaternion introVehicleStopRotation;
    private Rigidbody vehicleRigidbody;
    private bool originalVehicleIsKinematic;
    private bool originalVehicleDetectCollisions;
    private bool originalVehicleControllerEnabled;
    private bool vehicleIntroStateCaptured;
    private bool vehicleIntroPhysicsPrepared;
    private bool holdVehicleAtIntroStop;
    private bool introRunning;
    private bool waitingForPlay;
    private bool playRequested;
    private bool enteredMainDemo;

    private void Awake()
    {
        ResolveMissingReferences();

        if (cameraRig != null)
        {
            originalRigParent = cameraRig.parent;
            originalRigLocalPosition = cameraRig.localPosition;
            originalRigLocalRotation = cameraRig.localRotation;
            originalRigLocalScale = cameraRig.localScale;
        }

        if (gameplayCamera != null)
        {
            originalFarClipPlane = gameplayCamera.farClipPlane;
            originalOcclusionCulling = gameplayCamera.useOcclusionCulling;
        }
    }

    private void LateUpdate()
    {
        if (holdVehicleAtIntroStop && !playRequested)
        {
            SetVehicleIntroPose(
                introVehicleStopPosition,
                introVehicleStopRotation);
        }
    }

    private IEnumerator Start()
    {
        if (cameraRig == null || gameplayCamera == null || vehicleRoot == null)
        {
            Debug.LogError(
                "[NDRT Start] Camera Rig, gameplay camera, or vehicle root " +
                "is missing. " +
                "The opening sequence cannot run.",
                this);
            yield break;
        }

        introRunning = true;
        SetGameplayUiVisible(false);

        // Let XR tracking, the suspension, and all scene Start methods settle
        // before capturing the parked vehicle and tracked-head poses.
        yield return null;
        yield return null;

        Transform vehicleReference = vehicleRoot;
        CaptureAndPrepareVehicleForIntro(vehicleReference);

        Vector3 vehicleForward =
            parkedVehicleRotation * Vector3.forward;
        introVehicleStopPosition = parkedVehiclePosition +
            vehicleForward * Mathf.Max(0f, introStopForwardOffset);
        introVehicleStopRotation = parkedVehicleRotation;

        introCameraPosition = vehicleReference.TransformPoint(
            fixedCameraVehicleLocalOffset) +
            vehicleForward * Mathf.Max(0f, introStopForwardOffset);
        introCameraRotation = CalculateStraightSideCameraRotation(
            vehicleReference);

        gameplayCamera.useOcclusionCulling = false;
        PlaceCameraRigAtFixedIntroPose(
            introCameraPosition,
            introCameraRotation);

        Vector3 arrivalStartPosition = introVehicleStopPosition -
            vehicleForward *
            Mathf.Max(3f, vehicleArrivalDistance);
        SetVehicleIntroPose(arrivalStartPosition, parkedVehicleRotation);

        Debug.Log(
            $"[NDRT Start] Fixed exterior camera established. " +
            $"Vehicle arrival started. Duration={vehicleArrivalDuration:F1}s, " +
            $"Distance={vehicleArrivalDistance:F1}m.",
            this);

        float elapsed = 0f;
        float duration = Mathf.Max(3f, vehicleArrivalDuration);

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float normalizedTime = Mathf.Clamp01(elapsed / duration);
            float easedTime = SmoothStepQuintic(normalizedTime);

            Vector3 vehiclePosition = Vector3.LerpUnclamped(
                arrivalStartPosition,
                introVehicleStopPosition,
                easedTime);
            SetVehicleIntroPose(vehiclePosition, introVehicleStopRotation);

            yield return null;
        }

        SetVehicleIntroPose(
            introVehicleStopPosition,
            introVehicleStopRotation);
        holdVehicleAtIntroStop = true;

        // Build the panel only after the vehicle has stopped. If UI setup
        // fails, no partial backdrop can interrupt the opening camera sequence.
        if (!BuildStartPanel())
        {
            introRunning = false;
            RestoreCameraRigPose();
            RestoreVehicleAfterIntro();
            RestoreGameplayCameraSettings();
            SetGameplayUiVisible(true);
            yield break;
        }

        yield return FadeCanvasGroup(
            startPanelCanvasGroup,
            0f,
            1f,
            panelFadeInDuration);

        startPanelCanvasGroup.interactable = true;
        startPanelCanvasGroup.blocksRaycasts = true;
        introRunning = false;
        waitingForPlay = true;

        Debug.Log(
            "[NDRT Start] Opening complete. Waiting for CALM RIDE Play.",
            this);
    }

    /// <summary>
    /// Closes only the intro and reveals the original demo controls.
    /// It intentionally does not start autonomous driving.
    /// </summary>
    public void PlayDemo()
    {
        if (!waitingForPlay || playRequested)
        {
            return;
        }

        playRequested = true;
        waitingForPlay = false;
        startPanelCanvasGroup.interactable = false;
        startPanelCanvasGroup.blocksRaycasts = false;
        StartCoroutine(EnterMainDemo());
    }

    private IEnumerator EnterMainDemo()
    {
        yield return FadeCanvasGroup(
            startPanelCanvasGroup,
            startPanelCanvasGroup != null
                ? startPanelCanvasGroup.alpha
                : 1f,
            0f,
            panelFadeOutDuration);

        if (startPanelRoot != null)
        {
            Destroy(startPanelRoot);
        }

        RestoreCameraRigPose();
        RestoreVehicleAfterIntro();
        RestoreGameplayCameraSettings();
        SetGameplayUiVisible(true);

        enteredMainDemo = true;
        Debug.Log(
            "[NDRT Start] Intro closed. Waiting for the original " +
            "StartVehicleButton.",
            this);
    }

    private void ResolveMissingReferences()
    {
        if (gameplayCamera == null)
        {
            GameObject centerEye = GameObject.Find("CenterEyeAnchor");
            if (centerEye != null)
            {
                gameplayCamera = centerEye.GetComponent<Camera>();
            }

            if (gameplayCamera == null)
            {
                gameplayCamera = Camera.main;
            }
        }

        if (cameraRig == null)
        {
            GameObject rigObject = GameObject.Find("[BuildingBlock] Camera Rig");
            if (rigObject != null)
            {
                cameraRig = rigObject.transform;
            }
        }

        if (autonomousDriver == null)
        {
            autonomousDriver = FindObjectOfType<NWHAutonomousDriver>();
        }

        if (vehicleRoot == null)
        {
            if (cameraRig != null && cameraRig.parent != null)
            {
                vehicleRoot = cameraRig.parent;
            }
            else if (autonomousDriver != null)
            {
                vehicleRoot = autonomousDriver.transform;
            }
        }

    }

    private Quaternion CalculateStraightSideCameraRotation(
        Transform vehicleReference)
    {
        // The camera sits on one side of the vehicle and looks straight across
        // it. Removing the vertical component guarantees zero pitch and roll;
        // unlike LookAt, this direction never tilts or turns toward the car.
        Vector3 lookDirection = fixedCameraVehicleLocalOffset.x <= 0f
            ? vehicleReference.right
            : -vehicleReference.right;
        lookDirection.y = 0f;

        if (lookDirection.sqrMagnitude < 0.0001f)
        {
            lookDirection = Vector3.right;
        }

        return Quaternion.LookRotation(lookDirection.normalized, Vector3.up);
    }

    private void PlaceCameraRigAtFixedIntroPose(
        Vector3 desiredCameraPosition,
        Quaternion desiredCameraRotation)
    {
        Vector3 trackedCameraPositionInRig =
            cameraRig.InverseTransformPoint(gameplayCamera.transform.position);
        Quaternion trackedCameraRotationInRig =
            Quaternion.Inverse(cameraRig.rotation) *
            gameplayCamera.transform.rotation;

        // The normal passenger rig is parented to the vehicle. Detaching it is
        // what keeps this spectator position stationary while the car arrives.
        cameraRig.SetParent(null, true);

        cameraRig.rotation = desiredCameraRotation *
            Quaternion.Inverse(trackedCameraRotationInRig);
        cameraRig.position = desiredCameraPosition -
            cameraRig.TransformVector(trackedCameraPositionInRig);
    }

    private void CaptureAndPrepareVehicleForIntro(Transform vehicleReference)
    {
        parkedVehiclePosition = vehicleReference.position;
        parkedVehicleRotation = vehicleReference.rotation;
        vehicleIntroStateCaptured = true;

        vehicleRigidbody = vehicleReference.GetComponent<Rigidbody>();
        if (vehicleRigidbody != null)
        {
            originalVehicleIsKinematic = vehicleRigidbody.isKinematic;
            originalVehicleDetectCollisions =
                vehicleRigidbody.detectCollisions;
            vehicleRigidbody.velocity = Vector3.zero;
            vehicleRigidbody.angularVelocity = Vector3.zero;
            vehicleRigidbody.detectCollisions = false;
            vehicleRigidbody.isKinematic = true;
        }

        if (autonomousDriver != null &&
            autonomousDriver.vehicleController != null)
        {
            originalVehicleControllerEnabled =
                autonomousDriver.vehicleController.enabled;
            autonomousDriver.vehicleController.enabled = false;
        }

        vehicleIntroPhysicsPrepared = true;
    }

    private void SetVehicleIntroPose(
        Vector3 position,
        Quaternion rotation)
    {
        if (vehicleRoot == null)
        {
            return;
        }

        if (vehicleRigidbody != null && vehicleRigidbody.isKinematic)
        {
            vehicleRigidbody.position = position;
            vehicleRigidbody.rotation = rotation;
        }

        vehicleRoot.SetPositionAndRotation(position, rotation);
    }

    private void RestoreVehicleAfterIntro()
    {
        if (!vehicleIntroStateCaptured)
        {
            return;
        }

        holdVehicleAtIntroStop = false;
        SetVehicleIntroPose(parkedVehiclePosition, parkedVehicleRotation);

        if (vehicleRigidbody != null && vehicleIntroPhysicsPrepared)
        {
            vehicleRigidbody.isKinematic = originalVehicleIsKinematic;
            vehicleRigidbody.detectCollisions =
                originalVehicleDetectCollisions;

            if (!vehicleRigidbody.isKinematic)
            {
                vehicleRigidbody.velocity = Vector3.zero;
                vehicleRigidbody.angularVelocity = Vector3.zero;
                vehicleRigidbody.Sleep();
            }
        }

        if (autonomousDriver != null &&
            autonomousDriver.vehicleController != null &&
            vehicleIntroPhysicsPrepared)
        {
            autonomousDriver.vehicleController.enabled =
                originalVehicleControllerEnabled;
        }

        vehicleIntroPhysicsPrepared = false;
    }

    private bool BuildStartPanel()
    {
        Font uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (uiFont == null)
        {
            Debug.LogError(
                "[NDRT Start] Unity's LegacyRuntime font could not be loaded. " +
                "The CALM RIDE panel was not created.",
                this);
            return false;
        }

        if (gameplayCamera == null)
        {
            return false;
        }

        startPanelRoot = new GameObject(
            "CalmRideStartCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster),
            typeof(TrackedDeviceRaycaster),
            typeof(CanvasGroup));

        RectTransform canvasRect = startPanelRoot.GetComponent<RectTransform>();
        Vector3 panelForward = introCameraRotation * Vector3.forward;
        Vector3 currentCameraPosition = gameplayCamera.transform.position;
        Vector3 panelPosition = currentCameraPosition +
            panelForward *
            Mathf.Max(0.2f, panelDistanceFromCamera);
        panelPosition.y = currentCameraPosition.y;
        canvasRect.position = panelPosition;
        canvasRect.rotation = introCameraRotation;
        canvasRect.localScale = Vector3.one *
            Mathf.Max(0.0001f, panelWorldScale);
        canvasRect.sizeDelta = new Vector2(1200f, 800f);

        Canvas canvas = startPanelRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = gameplayCamera;
        canvas.sortingOrder = 1000;

        CanvasScaler canvasScaler = startPanelRoot.GetComponent<CanvasScaler>();
        canvasScaler.dynamicPixelsPerUnit = 2f;
        canvasScaler.referencePixelsPerUnit = 100f;

        // Hide the root before any visual children are created. This prevents a
        // half-built blank rectangle from becoming visible if setup ever fails.
        startPanelCanvasGroup = startPanelRoot.GetComponent<CanvasGroup>();
        startPanelCanvasGroup.alpha = 0f;
        startPanelCanvasGroup.interactable = false;
        startPanelCanvasGroup.blocksRaycasts = false;

        Image backdrop = CreateImage(
            "Backdrop",
            canvasRect,
            new Color(0.015f, 0.025f, 0.035f, 0.42f));
        StretchToParent(backdrop.rectTransform);
        backdrop.raycastTarget = false;

        Image card = CreateImage(
            "CalmRidePanel",
            canvasRect,
            new Color(0.035f, 0.07f, 0.085f, 0.94f));
        RectTransform cardRect = card.rectTransform;
        cardRect.anchorMin = new Vector2(0.5f, 0.5f);
        cardRect.anchorMax = new Vector2(0.5f, 0.5f);
        cardRect.pivot = new Vector2(0.5f, 0.5f);
        cardRect.sizeDelta = new Vector2(880f, 600f);
        cardRect.anchoredPosition = Vector2.zero;
        card.raycastTarget = false;

        Image accent = CreateImage(
            "AccentLine",
            cardRect,
            new Color(0.18f, 0.85f, 0.78f, 1f));
        RectTransform accentRect = accent.rectTransform;
        accentRect.anchorMin = new Vector2(0.5f, 1f);
        accentRect.anchorMax = new Vector2(0.5f, 1f);
        accentRect.pivot = new Vector2(0.5f, 1f);
        accentRect.sizeDelta = new Vector2(210f, 7f);
        accentRect.anchoredPosition = new Vector2(0f, -74f);
        accent.raycastTarget = false;

        Text title = CreateText(
            "Title",
            cardRect,
            "CALM RIDE",
            76,
            FontStyle.Bold,
            new Color(0.94f, 0.98f, 0.98f, 1f),
            uiFont);
        SetAnchoredRect(
            title.rectTransform,
            new Vector2(0.5f, 1f),
            new Vector2(700f, 120f),
            new Vector2(0f, -180f));

        Text subtitle = CreateText(
            "Subtitle",
            cardRect,
            "AUTONOMOUS DRIVING EXPERIENCE",
            25,
            FontStyle.Normal,
            new Color(0.58f, 0.72f, 0.74f, 1f),
            uiFont);
        SetAnchoredRect(
            subtitle.rectTransform,
            new Vector2(0.5f, 1f),
            new Vector2(700f, 55f),
            new Vector2(0f, -255f));

        GameObject buttonObject = new GameObject(
            "PlayButton",
            typeof(RectTransform),
            typeof(Image),
            typeof(Button));
        RectTransform buttonRect = buttonObject.GetComponent<RectTransform>();
        buttonRect.SetParent(cardRect, false);
        buttonRect.anchorMin = new Vector2(0.5f, 0f);
        buttonRect.anchorMax = new Vector2(0.5f, 0f);
        buttonRect.pivot = new Vector2(0.5f, 0f);
        buttonRect.sizeDelta = new Vector2(330f, 92f);
        buttonRect.anchoredPosition = new Vector2(0f, 72f);

        Image buttonImage = buttonObject.GetComponent<Image>();
        buttonImage.color = new Color(0.12f, 0.72f, 0.66f, 1f);

        Button button = buttonObject.GetComponent<Button>();
        ColorBlock buttonColors = button.colors;
        buttonColors.normalColor = Color.white;
        buttonColors.highlightedColor = new Color(1.08f, 1.08f, 1.08f, 1f);
        buttonColors.pressedColor = new Color(0.72f, 0.84f, 0.82f, 1f);
        buttonColors.selectedColor = buttonColors.highlightedColor;
        buttonColors.disabledColor = new Color(0.45f, 0.45f, 0.45f, 0.5f);
        buttonColors.colorMultiplier = 1f;
        buttonColors.fadeDuration = 0.12f;
        button.colors = buttonColors;
        button.targetGraphic = buttonImage;
        button.onClick.AddListener(PlayDemo);

        Text playLabel = CreateText(
            "Label",
            buttonRect,
            "PLAY",
            34,
            FontStyle.Bold,
            Color.white,
            uiFont);
        StretchToParent(playLabel.rectTransform);

        Shadow playLabelShadow = playLabel.gameObject.AddComponent<Shadow>();
        playLabelShadow.effectColor = new Color(0f, 0f, 0f, 0.35f);
        playLabelShadow.effectDistance = new Vector2(0f, -2f);

        return true;
    }

    private static Image CreateImage(
        string objectName,
        Transform parent,
        Color color)
    {
        GameObject imageObject = new GameObject(
            objectName,
            typeof(RectTransform),
            typeof(Image));
        RectTransform rectTransform = imageObject.GetComponent<RectTransform>();
        rectTransform.SetParent(parent, false);

        Image image = imageObject.GetComponent<Image>();
        image.color = color;
        return image;
    }

    private static Text CreateText(
        string objectName,
        Transform parent,
        string content,
        int fontSize,
        FontStyle fontStyle,
        Color color,
        Font font)
    {
        GameObject textObject = new GameObject(
            objectName,
            typeof(RectTransform),
            typeof(Text));
        RectTransform rectTransform = textObject.GetComponent<RectTransform>();
        rectTransform.SetParent(parent, false);

        Text text = textObject.GetComponent<Text>();
        text.font = font;
        text.text = content;
        text.fontSize = fontSize;
        text.fontStyle = fontStyle;
        text.color = color;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;
        return text;
    }

    private static void StretchToParent(RectTransform rectTransform)
    {
        rectTransform.anchorMin = Vector2.zero;
        rectTransform.anchorMax = Vector2.one;
        rectTransform.pivot = new Vector2(0.5f, 0.5f);
        rectTransform.offsetMin = Vector2.zero;
        rectTransform.offsetMax = Vector2.zero;
    }

    private static void SetAnchoredRect(
        RectTransform rectTransform,
        Vector2 anchor,
        Vector2 size,
        Vector2 anchoredPosition)
    {
        rectTransform.anchorMin = anchor;
        rectTransform.anchorMax = anchor;
        rectTransform.pivot = anchor;
        rectTransform.sizeDelta = size;
        rectTransform.anchoredPosition = anchoredPosition;
    }

    private IEnumerator FadeCanvasGroup(
        CanvasGroup canvasGroup,
        float from,
        float to,
        float duration)
    {
        if (canvasGroup == null)
        {
            yield break;
        }

        float elapsed = 0f;
        float safeDuration = Mathf.Max(0.01f, duration);
        canvasGroup.alpha = from;

        while (elapsed < safeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float normalizedTime = Mathf.Clamp01(elapsed / safeDuration);
            canvasGroup.alpha = Mathf.Lerp(
                from,
                to,
                Mathf.SmoothStep(0f, 1f, normalizedTime));
            yield return null;
        }

        canvasGroup.alpha = to;
    }

    private void SetGameplayUiVisible(bool visible)
    {
        if (!visible)
        {
            hiddenGameplayUi.Clear();
        }

        if (gameplayUiRoots == null)
        {
            return;
        }

        foreach (GameObject uiRoot in gameplayUiRoots)
        {
            if (uiRoot == null)
            {
                continue;
            }

            if (!visible)
            {
                if (uiRoot.activeSelf)
                {
                    hiddenGameplayUi.Add(uiRoot);
                    uiRoot.SetActive(false);
                }
            }
            else if (hiddenGameplayUi.Contains(uiRoot))
            {
                uiRoot.SetActive(true);
            }
        }
    }

    private void RestoreCameraRigPose()
    {
        if (cameraRig == null)
        {
            return;
        }

        cameraRig.SetParent(originalRigParent, false);
        cameraRig.localPosition = originalRigLocalPosition;
        cameraRig.localRotation = originalRigLocalRotation;
        cameraRig.localScale = originalRigLocalScale;
    }

    private void RestoreGameplayCameraSettings()
    {
        if (gameplayCamera == null)
        {
            return;
        }

        gameplayCamera.farClipPlane = originalFarClipPlane;
        gameplayCamera.useOcclusionCulling = originalOcclusionCulling;
    }

    private void OnDestroy()
    {
        if (!Application.isPlaying || enteredMainDemo)
        {
            return;
        }

        if (introRunning || waitingForPlay || playRequested)
        {
            if (startPanelRoot != null)
            {
                Destroy(startPanelRoot);
            }

            RestoreCameraRigPose();
            RestoreVehicleAfterIntro();
            RestoreGameplayCameraSettings();
            SetGameplayUiVisible(true);
        }
    }

    private static float SmoothStepQuintic(float value)
    {
        float t = Mathf.Clamp01(value);
        return t * t * t * (t * (t * 6f - 15f) + 10f);
    }
}
