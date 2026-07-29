using UnityEngine;
using UnityEngine.Video;

[RequireComponent(typeof(VideoPlayer))]
public class NDRTVideoController : MonoBehaviour
{
    [Header("Poster")]
    [Tooltip("영상이 시작되기 전과 정지된 후 표시할 캡처 이미지 오브젝트입니다.")]
    [SerializeField] private GameObject posterImage;

    [SerializeField] private bool showPosterOnStart = true;

    private VideoPlayer videoPlayer;
    private bool waitingForFirstFrame;

    private void Awake()
    {
        videoPlayer = GetComponent<VideoPlayer>();
        SetPosterVisible(showPosterOnStart);
    }

    private void OnEnable()
    {
        if (videoPlayer == null)
        {
            videoPlayer = GetComponent<VideoPlayer>();
        }

        videoPlayer.sendFrameReadyEvents = true;
        videoPlayer.frameReady += HandleFrameReady;
        videoPlayer.loopPointReached += HandleVideoFinished;
    }

    private void OnDisable()
    {
        if (videoPlayer == null)
        {
            return;
        }

        videoPlayer.frameReady -= HandleFrameReady;
        videoPlayer.loopPointReached -= HandleVideoFinished;
    }

    public void TogglePlayPause()
    {
        if (videoPlayer == null)
            return;

        if (videoPlayer.isPlaying)
        {
            PauseVideo();
        }
        else
        {
            PlayVideo();
        }
    }

    public void PlayVideo()
    {
        if (videoPlayer == null)
        {
            return;
        }

        // Keep the poster visible while the first decoded frame is prepared.
        // This prevents the RenderTexture's initial black frame from flashing.
        waitingForFirstFrame = posterImage != null && posterImage.activeSelf;
        videoPlayer.Play();

        if (!waitingForFirstFrame)
        {
            SetPosterVisible(false);
        }
    }

    public void PauseVideo()
    {
        if (videoPlayer == null)
        {
            return;
        }

        waitingForFirstFrame = false;
        videoPlayer.Pause();
    }

    public void StopVideo()
    {
        if (videoPlayer == null)
        {
            return;
        }

        waitingForFirstFrame = false;
        videoPlayer.Stop();
        SetPosterVisible(true);
    }

    private void HandleFrameReady(VideoPlayer source, long frameIndex)
    {
        if (!waitingForFirstFrame)
        {
            return;
        }

        waitingForFirstFrame = false;
        SetPosterVisible(false);
    }

    private void HandleVideoFinished(VideoPlayer source)
    {
        if (!source.isLooping)
        {
            waitingForFirstFrame = false;
            SetPosterVisible(true);
        }
    }

    private void SetPosterVisible(bool visible)
    {
        if (posterImage != null)
        {
            posterImage.SetActive(visible);
        }
    }
}
