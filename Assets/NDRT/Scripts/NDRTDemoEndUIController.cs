using UnityEngine;
using UnityEngine.Video;

[DisallowMultipleComponent]
public sealed class NDRTDemoEndUIController : MonoBehaviour
{
    [Header("UI Transition")]
    [Tooltip("데모가 종료될 때 숨길 기존 화면, 버튼, 토글 오브젝트입니다.")]
    [SerializeField] private GameObject[] objectsToHide;

    [Tooltip("데모가 종료된 후 표시할 World Space UI입니다.")]
    [SerializeField] private GameObject demoEndUI;

    [Header("Video")]
    [Tooltip("종료 시 재생을 멈출 NDRT VideoPlayer입니다.")]
    [SerializeField] private VideoPlayer videoPlayer;

    [SerializeField] private bool stopVideoOnDemoEnd = true;

    public bool IsDemoEndUIVisible { get; private set; }

    private void Awake()
    {
        SetDemoEndUIVisible(false);
    }

    public void ShowDemoEndUI()
    {
        if (IsDemoEndUIVisible)
        {
            return;
        }

        if (stopVideoOnDemoEnd && videoPlayer != null)
        {
            NDRTVideoController videoController =
                videoPlayer.GetComponent<NDRTVideoController>();

            if (videoController != null)
            {
                videoController.StopVideo();
            }
            else
            {
                videoPlayer.Stop();
            }
        }

        SetObjectsActive(objectsToHide, false);
        SetDemoEndUIVisible(true);

        Debug.Log("[NDRT UI] Demo End UI displayed.", this);
    }

    public void ResetDemoEndUI()
    {
        SetDemoEndUIVisible(false);
        SetObjectsActive(objectsToHide, true);
    }

    private void SetDemoEndUIVisible(bool visible)
    {
        IsDemoEndUIVisible = visible;

        if (demoEndUI != null)
        {
            demoEndUI.SetActive(visible);
        }
    }

    private static void SetObjectsActive(GameObject[] objects, bool active)
    {
        if (objects == null)
        {
            return;
        }

        foreach (GameObject target in objects)
        {
            if (target != null)
            {
                target.SetActive(active);
            }
        }
    }
}
