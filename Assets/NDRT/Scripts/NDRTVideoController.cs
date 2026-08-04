using UnityEngine;
using UnityEngine.Video;

[RequireComponent(typeof(VideoPlayer))]
public class NDRTVideoController : MonoBehaviour
{
    [Header("Poster")]
    [Tooltip("영상이 시작되기 전과 정지된 후 표시할 캡처 이미지 오브젝트입니다.")]
    [SerializeField] private GameObject posterImage;

    [SerializeField] private bool showPosterOnStart = true;

    [Header("Audio Output Routing")]
    [Tooltip("Send video audio to the Meta Quest / Oculus Windows playback device instead of Unity's external Quad output.")]
    [SerializeField] private bool routeAudioToQuest = true;

    [Tooltip("Optional. A dedicated 2D AudioSource is created automatically when empty.")]
    [SerializeField] private AudioSource questAudioSource;

    private VideoPlayer videoPlayer;
    private QuestAudioOutputBackend questAudioBackend;
    private bool waitingForFirstFrame;

    private void Awake()
    {
        videoPlayer = GetComponent<VideoPlayer>();
        ConfigureQuestAudioOutput();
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

    private void OnDestroy()
    {
        if (questAudioBackend != null && questAudioSource != null)
            questAudioBackend.UnregisterSource(questAudioSource);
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

    private void ConfigureQuestAudioOutput()
    {
        if (!routeAudioToQuest || videoPlayer == null)
            return;

        if (questAudioSource == null)
            questAudioSource = GetComponent<AudioSource>();

        if (questAudioSource == null)
            questAudioSource = gameObject.AddComponent<AudioSource>();

        questAudioSource.playOnAwake = false;
        questAudioSource.loop = false;
        questAudioSource.spatialBlend = 0f;

        videoPlayer.audioOutputMode = VideoAudioOutputMode.AudioSource;
        videoPlayer.controlledAudioTrackCount = 1;
        videoPlayer.EnableAudioTrack(0, true);
        videoPlayer.SetTargetAudioSource(0, questAudioSource);

        questAudioBackend = QuestAudioOutputBackend.GetOrCreate();
        questAudioBackend.RegisterSource("NDRT Video", questAudioSource);
        questAudioBackend.SetSourceOutputEnabled(questAudioSource, true);
    }
}
