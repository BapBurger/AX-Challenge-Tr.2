using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Attach this component to a Button that is outside the feedback panel.
/// The button remains visible while the assigned panel is hidden.
/// </summary>
[RequireComponent(typeof(Button))]
public sealed class NDRTFeedbackPanelToggleButton : MonoBehaviour
{
    [Header("Target")]
    [SerializeField] private GameObject feedbackPanel;
    [Tooltip("Master feedback controller enabled and disabled together with the panel.")]
    [SerializeField] private NDRTEventFeedbackController feedbackController;

    [Header("Initial State")]
    [SerializeField] private bool showPanelOnStart = true;

    [Header("Optional Button Images")]
    [Tooltip("Optional Image on this button. Leave empty to find it automatically.")]
    [SerializeField] private Image buttonImage;
    [Tooltip("Optional image used while the feedback panel is visible.")]
    [SerializeField] private Sprite panelVisibleSprite;
    [Tooltip("Optional image used while the feedback panel is hidden.")]
    [SerializeField] private Sprite panelHiddenSprite;

    [Header("Button Transparency")]
    [Range(0f, 1f)]
    [Tooltip("Button alpha while the feedback panel is visible. 1 is fully opaque.")]
    [SerializeField] private float panelVisibleButtonAlpha = 1f;
    [Range(0f, 1f)]
    [Tooltip("Button alpha while the feedback panel is hidden. 0 is fully transparent.")]
    [SerializeField] private float panelHiddenButtonAlpha = 0.35f;

    private Button toggleButton;
    private CanvasGroup buttonCanvasGroup;
    private bool panelVisible;

    public bool PanelVisible => panelVisible;

    private void Awake()
    {
        toggleButton = GetComponent<Button>();

        if (buttonImage == null)
        {
            buttonImage = GetComponent<Image>();
        }

        buttonCanvasGroup = GetComponent<CanvasGroup>();
        if (buttonCanvasGroup == null)
        {
            buttonCanvasGroup = gameObject.AddComponent<CanvasGroup>();
        }

        if (feedbackController == null)
        {
            feedbackController =
                FindObjectOfType<NDRTEventFeedbackController>();
        }

        toggleButton.onClick.AddListener(ToggleFeedbackPanel);
        SetPanelVisible(showPanelOnStart);
    }

    private void OnDestroy()
    {
        if (toggleButton != null)
        {
            toggleButton.onClick.RemoveListener(ToggleFeedbackPanel);
        }
    }

    public void ToggleFeedbackPanel()
    {
        SetPanelVisible(!panelVisible);
    }

    public void ShowFeedbackPanel()
    {
        SetPanelVisible(true);
    }

    public void HideFeedbackPanel()
    {
        SetPanelVisible(false);
    }

    public void SetPanelVisible(bool visible)
    {
        panelVisible = visible;

        if (feedbackPanel != null)
        {
            feedbackPanel.SetActive(visible);
        }

        if (feedbackController != null)
        {
            feedbackController.SetMasterFeedbackEnabled(visible);
        }

        UpdateButtonAppearance();
    }

    private void UpdateButtonAppearance()
    {
        if (buttonImage != null)
        {
            Sprite targetSprite =
                panelVisible
                    ? panelVisibleSprite
                    : panelHiddenSprite;

            if (targetSprite != null)
            {
                buttonImage.sprite = targetSprite;
            }
        }

        if (buttonCanvasGroup != null)
        {
            buttonCanvasGroup.alpha = panelVisible
                ? panelVisibleButtonAlpha
                : panelHiddenButtonAlpha;
        }
    }
}
