using UnityEngine;
using UnityEngine.Video;

[RequireComponent(typeof(VideoPlayer))]
public sealed class NDRTVideoController : MonoBehaviour
{
    [Header("Poster")]
    [Tooltip("영상 재생 전과 종료 후에 표시할 포스터 오브젝트입니다.")]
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
        videoPlayer.loopPointReached += HandleVideoFinished;
    }

    private void OnDisable()
    {
        if (videoPlayer == null)
            return;
        StopWaitingForFirstFrame();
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
        if (waitingForFirstFrame)
        {
            videoPlayer.sendFrameReadyEvents = true;
            videoPlayer.frameReady -= HandleFrameReady;
            videoPlayer.frameReady += HandleFrameReady;
        }

        videoPlayer.Play();
        if (!waitingForFirstFrame)
            SetPosterVisible(false);
    }

    public void PauseVideo()
    {
        if (videoPlayer == null)
            return;
        StopWaitingForFirstFrame();
        videoPlayer.Pause();
    }

    public void StopVideo()
    {
        if (videoPlayer == null)
            return;
        StopWaitingForFirstFrame();
        videoPlayer.Stop();
        SetPosterVisible(true);
    }

    private void ConfigureDirectAudioOutput()
    {
        if (videoPlayer == null)
            return;

        // Same short path as jun: decoded audio goes straight to Unity's
        // default output device (Quest) without a custom capture backend.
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
        StopWaitingForFirstFrame();
        SetPosterVisible(false);
    }

    private void StopWaitingForFirstFrame()
    {
        waitingForFirstFrame = false;
        if (videoPlayer == null)
            return;
        videoPlayer.frameReady -= HandleFrameReady;
        videoPlayer.sendFrameReadyEvents = false;
    }

    private void HandleVideoFinished(VideoPlayer source)
    {
        if (source.isLooping)
            return;
        StopWaitingForFirstFrame();
        SetPosterVisible(true);
    }

    private void SetPosterVisible(bool visible)
    {
        if (posterImage != null)
            posterImage.SetActive(visible);
    }
}
