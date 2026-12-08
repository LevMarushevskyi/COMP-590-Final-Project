using System.Collections;
using UnityEngine;

public class AudioRecovery : MonoBehaviour
{
    const float StartupDelay = 1.5f;
    static AudioRecovery instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (Application.isEditor || instance != null) return;
        var go = new GameObject("Audio Recovery (runtime)");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<AudioRecovery>();
    }

    IEnumerator Start()
    {
        yield return new WaitForSecondsRealtime(StartupDelay);
        Restart("startup");
    }

    void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus && Time.realtimeSinceStartup > StartupDelay) Restart("focus regained");
    }

    void OnApplicationPause(bool paused)
    {
        if (!paused && Time.realtimeSinceStartup > StartupDelay) Restart("resumed");
    }

    static void Restart(string why)
    {
        var config = AudioSettings.GetConfiguration();
        bool ok = AudioSettings.Reset(config);
        AudioListener.pause = false;
        AudioListener.volume = 1f;
        Debug.Log($"[AudioRecovery] Restarted audio ({why}): {(ok ? "ok" : "FAILED")}, {config.sampleRate} Hz, {config.speakerMode}");
    }
}
