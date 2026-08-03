using System.Collections;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(AudioSource))]
[AddComponentMenu("Audio/4 Channel Speaker Tester")]
public sealed class FourChannelSpeakerTester : MonoBehaviour
{
    private const int OutputChannelCount = 4;
    private const float GainRampSeconds = 0.01f;

    [Header("Speaker Channels")]
    [Tooltip("Quad 출력 채널 1: Front Left")]
    public bool frontLeftEnabled = true;

    [Tooltip("Quad 출력 채널 2: Front Right")]
    public bool frontRightEnabled = true;

    [Tooltip("Quad 출력 채널 3: Rear Left")]
    public bool rearLeftEnabled = true;

    [Tooltip("Quad 출력 채널 4: Rear Right")]
    public bool rearRightEnabled = true;

    [Header("Test Tone")]
    [Range(80f, 2000f)]
    public float testFrequency = 440f;

    [Range(0.01f, 0.5f)]
    public float testVolume = 0.15f;

    [Min(0.1f)]
    public float testDuration = 0.8f;

    [Min(0f)]
    public float sequenceGap = 0.2f;

    [Tooltip("테스트 중에는 자동차를 포함한 다른 Unity 오디오를 일시정지하고 테스트 톤만 출력합니다.")]
    public bool muteOtherAudioWhileTesting = true;

    public AudioSpeakerMode ActiveSpeakerMode => AudioSettings.GetConfiguration().speakerMode;
    public AudioSpeakerMode DriverCapabilities => AudioSettings.driverCapabilities;
    public bool IsQuadOutputActive => ActiveSpeakerMode == AudioSpeakerMode.Quad;
    public int ActiveTestChannel => activeTestChannel;

    private AudioSource testSource;
    private AudioClip testClip;
    private Coroutine sequenceCoroutine;
    private volatile int activeTestChannel = -1;
    private double testEndDspTime;
    private int outputSampleRate = 48000;
    private bool audioIsolationActive;
    private bool listenerPauseBeforeTest;

    // 아래 값들은 Unity 오디오 스레드에서만 변경합니다.
    private int renderedChannel = -1;
    private double phase;
    private float renderedGain;

    private void Awake()
    {
        EnsureTestSource();
    }

    private void Update()
    {
        int channel = activeTestChannel;
        if (channel >= 0 && (!IsChannelEnabled(channel) || AudioSettings.dspTime >= testEndDspTime))
        {
            activeTestChannel = -1;
            if (sequenceCoroutine == null)
                EndAudioIsolation();
        }
    }

    private void OnDisable()
    {
        StopTest();
        if (testSource != null)
            testSource.Stop();
    }

    private void OnDestroy()
    {
        if (testClip != null)
            Destroy(testClip);
    }

    public void TestSpeaker(int channelIndex)
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("4채널 스피커 테스트는 Play Mode에서 실행해 주세요.", this);
            return;
        }

        CancelSequence();
        PlaySpeakerInternal(channelIndex);
    }

    public void TestEnabledSpeakersSequentially()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("4채널 스피커 테스트는 Play Mode에서 실행해 주세요.", this);
            return;
        }

        CancelSequence();
        sequenceCoroutine = StartCoroutine(TestSequence());
    }

    public void StopTest()
    {
        CancelSequence();
        activeTestChannel = -1;
        EndAudioIsolation();
    }

    public bool IsChannelEnabled(int channelIndex)
    {
        switch (channelIndex)
        {
            case 0: return frontLeftEnabled;
            case 1: return frontRightEnabled;
            case 2: return rearLeftEnabled;
            case 3: return rearRightEnabled;
            default: return false;
        }
    }

    private void EnsureTestSource()
    {
        testSource = GetComponent<AudioSource>();
        testSource.playOnAwake = false;
        testSource.loop = true;
        testSource.spatialBlend = 0f;
        testSource.spatialize = false;
        testSource.dopplerLevel = 0f;
        testSource.ignoreListenerPause = true;
        testSource.bypassEffects = true;
        testSource.bypassListenerEffects = true;
        testSource.bypassReverbZones = true;

        outputSampleRate = Mathf.Max(8000, AudioSettings.outputSampleRate);
        testClip = AudioClip.Create(
            "Four Channel Speaker Test Tone",
            outputSampleRate * 2,
            OutputChannelCount,
            outputSampleRate,
            true,
            FillTestTone,
            ResetTestTonePosition
        );
        testSource.clip = testClip;
    }

    private void PlaySpeakerInternal(int channelIndex)
    {
        if (channelIndex < 0 || channelIndex >= OutputChannelCount)
            return;

        if (!IsChannelEnabled(channelIndex))
        {
            Debug.LogWarning($"Speaker {channelIndex + 1} 채널이 인스펙터에서 꺼져 있습니다.", this);
            return;
        }

        if (testSource == null || testClip == null)
            EnsureTestSource();

        if (!IsQuadOutputActive)
        {
            Debug.LogWarning(
                $"현재 Unity 출력 모드는 {ActiveSpeakerMode}입니다. Quad가 아니면 채널이 다른 스피커로 다운믹스될 수 있습니다.",
                this
            );
        }

        BeginAudioIsolation();
        activeTestChannel = channelIndex;
        testEndDspTime = AudioSettings.dspTime + Mathf.Max(0.1f, testDuration);

        if (!testSource.isPlaying)
            testSource.Play();
    }

    private IEnumerator TestSequence()
    {
        for (int channelIndex = 0; channelIndex < OutputChannelCount; channelIndex++)
        {
            if (!IsChannelEnabled(channelIndex))
                continue;

            PlaySpeakerInternal(channelIndex);
            yield return new WaitForSecondsRealtime(Mathf.Max(0.1f, testDuration) + Mathf.Max(0f, sequenceGap));
        }

        activeTestChannel = -1;
        sequenceCoroutine = null;
        EndAudioIsolation();
    }

    private void CancelSequence()
    {
        if (sequenceCoroutine == null)
            return;

        StopCoroutine(sequenceCoroutine);
        sequenceCoroutine = null;
    }

    private void BeginAudioIsolation()
    {
        if (!muteOtherAudioWhileTesting || audioIsolationActive)
            return;

        listenerPauseBeforeTest = AudioListener.pause;
        AudioListener.pause = true;
        audioIsolationActive = true;
    }

    private void EndAudioIsolation()
    {
        if (!audioIsolationActive)
            return;

        AudioListener.pause = listenerPauseBeforeTest;
        audioIsolationActive = false;
    }

    private void FillTestTone(float[] data)
    {
        int channel = activeTestChannel;
        if (channel != renderedChannel)
        {
            renderedChannel = channel;
            phase = 0.0;
        }

        double phaseStep = 2.0 * System.Math.PI * Mathf.Clamp(testFrequency, 80f, 2000f) / outputSampleRate;
        float targetGain = channel >= 0 ? Mathf.Clamp(testVolume, 0f, 0.5f) : 0f;
        float gainStep = 1f / Mathf.Max(1f, outputSampleRate * GainRampSeconds);
        int frameCount = data.Length / OutputChannelCount;

        System.Array.Clear(data, 0, data.Length);

        for (int frameIndex = 0; frameIndex < frameCount; frameIndex++)
        {
            renderedGain = Mathf.MoveTowards(renderedGain, targetGain, gainStep);
            float sample = (float)System.Math.Sin(phase) * renderedGain;

            if (channel >= 0 && channel < OutputChannelCount)
                data[frameIndex * OutputChannelCount + channel] = sample;

            phase += phaseStep;
            if (phase >= 2.0 * System.Math.PI)
                phase -= 2.0 * System.Math.PI;
        }
    }

    private void ResetTestTonePosition(int position)
    {
        phase = 0.0;
        renderedGain = 0f;
    }
}
