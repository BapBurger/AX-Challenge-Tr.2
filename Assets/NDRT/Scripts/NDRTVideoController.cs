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
        ConfigureDirectAudioOutput();
        SetPosterVisible(showPosterOnStart);
    }

    private void OnEnable()
    {
        if (videoPlayer == null)
            videoPlayer = GetComponent<VideoPlayer>();

        ConfigureDirectAudioOutput();
        videoPlayer.sendFrameReadyEvents = true;
        videoPlayer.frameReady += HandleFrameReady;
        videoPlayer.loopPointReached += HandleVideoFinished;
    }

    private void OnDisable()
    {
        if (videoPlayer == null)
            return;

        videoPlayer.frameReady -= HandleFrameReady;
        videoPlayer.loopPointReached -= HandleVideoFinished;
    }

    public void TogglePlayPause()
    {
        if (videoPlayer == null)
            return;

        if (videoPlayer.isPlaying)
            PauseVideo();
        else
            PlayVideo();
    }

    public void PlayVideo()
    {
        if (videoPlayer == null)
            return;

        waitingForFirstFrame = posterImage != null && posterImage.activeSelf;
        videoPlayer.Play();

        if (!waitingForFirstFrame)
            SetPosterVisible(false);
    }

    public void PauseVideo()
    {
        if (videoPlayer == null)
            return;

        waitingForFirstFrame = false;
        videoPlayer.Pause();
    }

    public void StopVideo()
    {
        if (videoPlayer == null)
            return;

        waitingForFirstFrame = false;
        videoPlayer.Stop();
        SetPosterVisible(true);
    }

    private void ConfigureDirectAudioOutput()
    {
        if (videoPlayer == null)
            return;

        // Jun branch와 같은 최단 경로입니다. VideoPlayer가 디코딩한 소리를
        // Unity의 기본 출력 장치(Quest)로 바로 보냅니다.
        videoPlayer.audioOutputMode = VideoAudioOutputMode.Direct;
        videoPlayer.controlledAudioTrackCount = 1;
        videoPlayer.EnableAudioTrack(0, true);
        videoPlayer.SetDirectAudioMute(0, false);
        videoPlayer.SetDirectAudioVolume(0, 1f);
    }

    private void HandleFrameReady(VideoPlayer source, long frameIndex)
    {
        if (!waitingForFirstFrame)
            return;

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
            posterImage.SetActive(visible);
    }
}
