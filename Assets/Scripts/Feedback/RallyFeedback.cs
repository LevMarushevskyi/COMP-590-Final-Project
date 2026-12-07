using TMPro;
using UnityEngine;
using UnityEngine.Events;

public class RallyFeedback : MonoBehaviour
{
    public static RallyFeedback Instance { get; private set; }

    [Header("Clips")]
    [SerializeField] AudioClip setClip;
    [SerializeField] AudioClip contactClip;
    [SerializeField] AudioClip landingClip;
    [SerializeField] AudioClip netClip;
    [SerializeField] AudioClip cheerClip;

    [Header("Hit loudness")]
    [Tooltip("Hand speed (m/s) for the quietest hit.")]
    [SerializeField] float softHitSpeed = 2f;
    [Tooltip("Hand speed (m/s) for the loudest hit.")]
    [SerializeField] float hardHitSpeed = 14f;
    [Range(0f, 1f)] [SerializeField] float softHitVolume = 0.3f;

    [Header("2D sources (cheer, and sounds with no position)")]
    [SerializeField] AudioSource source2D;

    [Header("Scoreboard (optional)")]
    [SerializeField] TMP_Text scoreText;
    [Tooltip("{0} = kills, {1} = attempts")]
    [TextArea(2, 3)] [SerializeField] string scoreFormat = "<size=70%>KILLS        ATTEMPTS</size>\n{0}          {1}";
    [SerializeField] int attemptsPerRound = 10;
    [SerializeField] int killsToWin = 4;

    [Header("Events")]
    public UnityEvent onRoundWon = new UnityEvent();
    public UnityEvent onRoundLost = new UnityEvent();

    public int Kills { get; private set; }
    public int Attempts { get; private set; }

    void Awake()
    {
        Instance = this;
        if (source2D == null)
        {
            source2D = gameObject.AddComponent<AudioSource>();
            source2D.playOnAwake = false;
            source2D.spatialBlend = 0f;
        }
        RefreshScore();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---------------------------------------------------------------- sounds
    public void PlaySet() => Play2D(setClip, 1f);
    public void PlaySetAt(Vector3 point) => PlayAt(setClip, point, 1f);

    public void PlayContact(float handSpeed) => Play2D(contactClip, HitVolume(handSpeed));
    public void PlayContactAt(Vector3 point, float handSpeed) => PlayAt(contactClip, point, HitVolume(handSpeed));

    public void PlayLanding() => Play2D(landingClip, 1f);
    public void PlayLandingAt(Vector3 point) => PlayAt(landingClip, point, 1f);

    public void PlayNet() => Play2D(netClip, 1f);
    public void PlayNetAt(Vector3 point) => PlayAt(netClip, point, 1f);

    public void PlayCheer() => Play2D(cheerClip, 1f);

    float HitVolume(float speed) =>
        Mathf.Lerp(softHitVolume, 1f, Mathf.InverseLerp(softHitSpeed, hardHitSpeed, speed));

    void Play2D(AudioClip clip, float volume)
    {
        if (clip != null && source2D != null) source2D.PlayOneShot(clip, volume);
    }

    static void PlayAt(AudioClip clip, Vector3 point, float volume)
    {
        if (clip != null) AudioSource.PlayClipAtPoint(clip, point, volume);
    }

    
    public void RecordAttempt(bool kill)
    {
        if (Attempts >= attemptsPerRound) return;
        Attempts++;
        if (kill) { Kills++; PlayCheer(); }
        RefreshScore();

        if (Kills >= killsToWin) onRoundWon?.Invoke();
        else if (Attempts >= attemptsPerRound) onRoundLost?.Invoke();
    }

    public void AddKill() => RecordAttempt(true);
    public void AddMiss() => RecordAttempt(false);

    public void ResetScore()
    {
        Kills = 0;
        Attempts = 0;
        RefreshScore();
    }

    void RefreshScore()
    {
        if (scoreText != null) scoreText.text = string.Format(scoreFormat, Kills, Attempts);
    }
}
