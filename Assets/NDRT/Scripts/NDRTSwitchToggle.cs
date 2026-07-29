using System.Collections;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(Toggle))]
public sealed class NDRTSwitchToggle : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Toggle toggle;
    [SerializeField] private Image trackImage;
    [SerializeField] private RectTransform handle;

    [Header("Appearance")]
    [SerializeField] private Color onColor = new Color(0.20f, 0.75f, 0.35f, 1f);
    [SerializeField] private Color offColor = new Color(0.65f, 0.68f, 0.70f, 1f);
    [SerializeField, Min(0f)] private float horizontalPadding = 4f;

    [Header("Animation")]
    [SerializeField, Min(0f)] private float animationDuration = 0.12f;

    private Coroutine animationCoroutine;

    private void Reset()
    {
        toggle = GetComponent<Toggle>();
    }

    private void Awake()
    {
        ResolveToggleReference();
        ApplyState(toggle.isOn, false);
    }

    private void OnEnable()
    {
        ResolveToggleReference();
        toggle.onValueChanged.AddListener(HandleValueChanged);
        ApplyState(toggle.isOn, false);
    }

    private void OnDisable()
    {
        if (toggle != null)
        {
            toggle.onValueChanged.RemoveListener(HandleValueChanged);
        }

        if (animationCoroutine != null)
        {
            StopCoroutine(animationCoroutine);
            animationCoroutine = null;
        }
    }

    private void OnValidate()
    {
        ResolveToggleReference();

        if (!Application.isPlaying && toggle != null)
        {
            ApplyState(toggle.isOn, false);
        }
    }

    private void ResolveToggleReference()
    {
        if (toggle == null)
        {
            toggle = GetComponent<Toggle>();
        }
    }

    private void HandleValueChanged(bool isOn)
    {
        ApplyState(isOn, true);
    }

    private void ApplyState(bool isOn, bool animate)
    {
        if (trackImage == null || handle == null)
        {
            return;
        }

        if (animationCoroutine != null)
        {
            StopCoroutine(animationCoroutine);
            animationCoroutine = null;
        }

        float targetX = CalculateHandleX(isOn);
        Color targetColor = isOn ? onColor : offColor;

        if (!animate || animationDuration <= 0f || !isActiveAndEnabled)
        {
            SetVisuals(targetX, targetColor);
            return;
        }

        animationCoroutine = StartCoroutine(
            AnimateVisuals(handle.anchoredPosition.x, targetX, trackImage.color, targetColor));
    }

    private float CalculateHandleX(bool isOn)
    {
        RectTransform trackRect = trackImage.rectTransform;
        float travel = Mathf.Max(
            0f,
            (trackRect.rect.width - handle.rect.width) * 0.5f - horizontalPadding);

        return isOn ? travel : -travel;
    }

    private IEnumerator AnimateVisuals(
        float startX,
        float targetX,
        Color startColor,
        Color targetColor)
    {
        float elapsed = 0f;

        while (elapsed < animationDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / animationDuration);
            t = t * t * (3f - 2f * t);

            SetVisuals(
                Mathf.LerpUnclamped(startX, targetX, t),
                Color.LerpUnclamped(startColor, targetColor, t));

            yield return null;
        }

        SetVisuals(targetX, targetColor);
        animationCoroutine = null;
    }

    private void SetVisuals(float handleX, Color trackColor)
    {
        Vector2 position = handle.anchoredPosition;
        position.x = handleX;
        handle.anchoredPosition = position;
        trackImage.color = trackColor;
    }
}
