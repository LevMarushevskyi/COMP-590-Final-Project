using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

[DisallowMultipleComponent]
public class RoundManager : MonoBehaviour
{
    public enum State { Idle, Serving, AwaitPass, AwaitSet, AwaitAttack, AwaitLanding, Result, RoundOver }

    enum Outcome { Kill, Out, Net, Miss, Dug, Block, ReServe }

    public static RoundManager Instance { get; private set; }

    public static bool IsAwaitingPass => Instance == null || Instance.Current == State.AwaitPass;

    [Header("Rules")]
    [Tooltip("Attempts in one round.")]
    [SerializeField] int attemptsPerRound = 10;
    [Tooltip("Kills needed to win the round.")]
    [SerializeField] int killsToWin = 4;

    [Header("Timing (seconds)")]
    [Tooltip("Delay after the scene loads before the first round starts.")]
    [SerializeField] float startDelay = 3f;
    [Tooltip("How long the result shows before the reset.")]
    [SerializeField] float resultHold = 2f;
    [Tooltip("Pause after the reset (player moved back) before the next serve.")]
    [SerializeField] float resetHold = 1.5f;
    [Tooltip("If nothing happens for this long in any waiting state, the rally ends (miss, or re-serve before the set).")]
    [SerializeField] float landingTimeout = 6f;
    [Tooltip("Delay after a round ends before the next round starts.")]
    [SerializeField] float restartDelay = 5f;

    [Header("References (empty = found automatically)")]
    [Tooltip("The serve machine.")]
    [SerializeField] BallLauncher launcher;
    [Tooltip("Scoreboard text. Empty = 'North Wall Scoreboard/Score'.")]
    [SerializeField] TMP_Text scoreText;
    [Tooltip("Second scoreboard line, shows the round number. Empty = 'North Wall Scoreboard/Game Clock'.")]
    [SerializeField] TMP_Text roundText;
    [Tooltip("KILL / OUT / NET / MISS label. Empty = created above the net at runtime.")]
    [SerializeField] TMP_Text resultText;

    [Header("Scoreboard")]
    [Tooltip("{0} = kills, {1} = attempts, {2} = attempts per round")]
    [SerializeField] string playFormat = "KILLS {0}   ATT {1}/{2}";
    [Tooltip("{0} = kills, {1} = attempts")]
    [SerializeField] string winFormat = "YOU WIN {0}/{1}";
    [Tooltip("{0} = kills, {1} = attempts")]
    [SerializeField] string loseFormat = "ROUND OVER {0}/{1}";

    [Header("Result label (only used when it's created at runtime)")]
    [SerializeField] Vector3 resultTextPosition = new Vector3(0f, 3.6f, 0f);
    [SerializeField] float resultFontSize = 6f;
    [Tooltip("Seconds the KILL / OUT / NET / MISS label stays up.")]
    [SerializeField] float resultTextSeconds = 1.2f;
    [Tooltip("Keep the rally result up until the next serve crosses the net (Result Text Seconds is then ignored).")]
    [SerializeField] bool holdResultUntilServeCrosses = true;
    [Tooltip("Longest (s) a held result stays up, in case the next serve never comes.")]
    [SerializeField] float maxResultSeconds = 15f;

    public State Current { get; private set; } = State.Idle;
    public int Kills { get; private set; }
    public int Attempts { get; private set; }
    public int RoundNumber { get; private set; }
    public Volleyball CurrentBall { get; private set; }

    float stateSince;
    bool netAfterHit;
    float hideResultAt = -1f;
    bool hideWhenServeCrosses;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => Instance = null;

    void Awake()
    {
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void OnEnable()
    {
        RallyEvents.BallPassed += OnBallPassed;
        RallyEvents.BallSet += OnBallSet;
        RallyEvents.BallHit += OnBallHit;
        RallyEvents.BallLanded += OnBallLanded;
        RallyEvents.BallHitNet += OnBallHitNet;
        RallyEvents.BallDug += OnBallDug;
        RallyEvents.BallBlocked += OnBallBlocked;
    }

    void OnDisable()
    {
        RallyEvents.BallPassed -= OnBallPassed;
        RallyEvents.BallSet -= OnBallSet;
        RallyEvents.BallHit -= OnBallHit;
        RallyEvents.BallLanded -= OnBallLanded;
        RallyEvents.BallHitNet -= OnBallHitNet;
        RallyEvents.BallDug -= OnBallDug;
        RallyEvents.BallBlocked -= OnBallBlocked;
        StopAllCoroutines();
    }

    void Start()
    {
        FindReferences();
        SetState(State.Idle);
        SetScore("GET READY");
        SetRoundText("");
        ShowResult("");
        StartCoroutine(StartRoundAfter(startDelay));
    }

    void FindReferences()
    {
        if (launcher == null) launcher = FindAnyObjectByType<BallLauncher>();
        if (launcher == null) Debug.LogError("[RoundManager] No active BallLauncher in the scene. Serves won't fire.", this);

        var board = GameObject.Find("North Wall Scoreboard");
        if (board != null)
        {
            if (scoreText == null) scoreText = FindText(board.transform, "Score");
            if (roundText == null) roundText = FindText(board.transform, "Game Clock");
        }
        if (scoreText == null) Debug.LogWarning("[RoundManager] No scoreboard text found. Assign Score Text.", this);

        if (resultText == null) resultText = CreateResultText();
    }

    static TMP_Text FindText(Transform parent, string childName)
    {
        var t = parent.Find(childName);
        return t != null ? t.GetComponent<TMP_Text>() : null;
    }

    TMP_Text CreateResultText()
    {
        var go = new GameObject("Result Text (runtime)");
        go.transform.position = resultTextPosition;
        bool oursNorth = CourtBounds.Instance != null && CourtBounds.Instance.OurEnd == CourtBounds.End.North;
        go.transform.rotation = oursNorth ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;

        var tmp = go.AddComponent<TextMeshPro>();
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.fontSize = resultFontSize;
        tmp.fontStyle = FontStyles.Bold;
        tmp.rectTransform.sizeDelta = new Vector2(8f, 2f);
        tmp.text = "";
        return tmp;
    }

    // ------------------------------------------------------------------ flow

    void Update()
    {
        if (hideWhenServeCrosses && Current == State.AwaitPass && CurrentBall != null && CourtBounds.Instance != null
            && CourtBounds.Instance.SideOf(CurrentBall.transform.position) == CourtSide.Ours)
        {
            hideWhenServeCrosses = false;
            hideResultAt = Time.time; // hide below, this frame
        }

        if (hideResultAt > 0f && Time.time >= hideResultAt)
        {
            hideResultAt = -1f;
            if (resultText != null) resultText.text = "";
        }

        float inState = Time.time - stateSince;
        switch (Current)
        {
            case State.AwaitPass:
            case State.AwaitSet:
                if (inState > landingTimeout) EndRally(Outcome.ReServe, $"no {(Current == State.AwaitPass ? "pass" : "set")} within {landingTimeout}s");
                break;
            case State.AwaitAttack:
                if (inState > landingTimeout) EndRally(Outcome.Miss, "no hit and nothing landed");
                break;
            case State.AwaitLanding:
                if (inState > landingTimeout) EndRally(Outcome.Miss, "attack never landed");
                break;
        }
    }

    IEnumerator StartRoundAfter(float delay)
    {
        yield return new WaitForSeconds(delay);

        var menu = DifficultyMenu.Instance;
        if (menu != null)
        {
            SetState(State.Idle);
            SetScore("CHOOSE MODE");
            yield return menu.Ask();
        }

        RoundNumber++;
        Kills = 0;
        Attempts = 0;
        Debug.Log($"[RoundManager] Round {RoundNumber} start ({GameDifficulty.Current})");
        SetRoundText($"ROUND {RoundNumber}  {GameDifficulty.Current.ToString().ToUpper()}");
        UpdateScore();
        yield return ResetAndServe();
    }

    IEnumerator ResetAndServe()
    {
        SetState(State.Serving);
        BallContactReporter.RallyLive = false;
        ClearBallsInPlay();
        RallyEvents.RaiseRallyReset();

        yield return new WaitForSeconds(resetHold);

        netAfterHit = false;
        CurrentBall = null;
        if (launcher == null)
        {
            Debug.LogError("[RoundManager] Can't serve: no BallLauncher.", this);
            yield break;
        }

        launcher.FireOnce();
        CurrentBall = NewestBallInPlay();
        if (CurrentBall == null) Debug.LogWarning("[RoundManager] FireOnce didn't put a ball in play (no Main Camera?).", this);
        BallContactReporter.RallyLive = true;
        SetState(State.AwaitPass);
    }

    void EndRally(Outcome outcome, string why)
    {
        if (Current == State.Result || Current == State.RoundOver) return;

        BallContactReporter.RallyLive = false;
        bool counts = outcome != Outcome.ReServe;
        if (counts)
        {
            Attempts++;
            if (outcome == Outcome.Kill)
            {
                Kills++;
                if (RallyFeedback.Instance != null) RallyFeedback.Instance.PlayCheer();
            }
        }

        Debug.Log($"[RoundManager] Result {outcome} ({why}). Kills {Kills}, attempts {Attempts}/{attemptsPerRound}");
        SetState(State.Result);
        ShowResult(Label(outcome), ResultColor(outcome));
        UpdateScore();

        StopAllCoroutines();
        StartCoroutine(AfterResult());
    }

    IEnumerator AfterResult()
    {
        yield return new WaitForSeconds(resultHold);

        bool won = Kills >= killsToWin;
        if (won || Attempts >= attemptsPerRound)
        {
            SetState(State.RoundOver);
            SetScore(string.Format(won ? winFormat : loseFormat, Kills, Attempts));
            ShowResult(won ? "YOU WIN!" : "ROUND OVER", won ? new Color(0.3f, 1f, 0.4f) : Color.white, restartDelay);
            ClearBallsInPlay();
            RallyEvents.RaiseRoundOver(won, Kills, Attempts);
            Debug.Log($"[RoundManager] Round {RoundNumber} over: {(won ? "WON" : "LOST")} {Kills}/{Attempts}. Next round in {restartDelay}s");
            yield return StartRoundAfter(restartDelay);
        }
        else
        {
            yield return ResetAndServe();
        }
    }

    // ------------------------------------------------------------------ events

    void OnBallPassed(Volleyball ball)
    {
        if (Current != State.AwaitPass) return;
        CurrentBall = ball;
        SetState(State.AwaitSet);
    }

    void OnBallSet(Volleyball ball)
    {
        if (Current != State.AwaitSet) return;
        CurrentBall = ball;
        SetState(State.AwaitAttack);
    }

    void OnBallHit(Volleyball ball, Vector3 velocity)
    {
        if (Current != State.AwaitAttack) return;
        CurrentBall = ball;
        netAfterHit = false;
        Debug.Log($"[RoundManager] Attack hit at {velocity.magnitude:F1} m/s");
        SetState(State.AwaitLanding);
    }

    void OnBallDug(Volleyball ball)
    {
        if (Current == State.AwaitLanding) EndRally(Outcome.Dug, "a defender got to it");
    }

    void OnBallBlocked(Volleyball ball)
    {
        if (Current == State.AwaitLanding) EndRally(Outcome.Block, "the block touched it");
    }

    void OnBallHitNet(Volleyball ball)
    {
        if (Current == State.AwaitLanding) netAfterHit = true;
    }

    void OnBallLanded(Vector3 point, CourtSide side, bool inBounds)
    {
        switch (Current)
        {
            case State.AwaitPass:
                EndRally(Outcome.ReServe, "serve landed without a pass");
                break;
            case State.AwaitSet:
                EndRally(Outcome.ReServe, "pass landed before the set (shanked or unreachable)");
                break;
            case State.AwaitAttack:
                EndRally(Outcome.Miss, "set landed with no hit");
                break;
            case State.AwaitLanding:
                if (side == CourtSide.Theirs && inBounds) EndRally(Outcome.Kill, $"in on their side at {point:F1}");
                else if (netAfterHit && side == CourtSide.Ours) EndRally(Outcome.Net, "into the net");
                else EndRally(Outcome.Out, inBounds ? "landed on our side" : $"out at {point:F1}");
                break;
        }
    }

    // ------------------------------------------------------------------ helpers

    void SetState(State s)
    {
        Current = s;
        stateSince = Time.time;
        Debug.Log($"[RoundManager] {s}");
    }

    static bool InPlay(Volleyball b) =>
        b.LastTouch == BallTouch.Launched || b.LastTouch == BallTouch.Passed || b.LastTouch == BallTouch.Set;

    static Volleyball NewestBallInPlay()
    {
        Volleyball best = null;
        foreach (var b in Volleyball.Active)
        {
            if (b == null || b.IsHeld || !InPlay(b)) continue;
            if (best == null || b.LastTouchTime > best.LastTouchTime) best = b;
        }
        return best;
    }

    static void ClearBallsInPlay()
    {
        var toClear = new List<Volleyball>();
        foreach (var b in Volleyball.Active)
            if (b != null && !b.IsHeld && InPlay(b)) toClear.Add(b);

        foreach (var b in toClear)
        {
            b.ClearTouch();
            var reporter = b.GetComponent<BallContactReporter>();
            if (reporter != null) reporter.ResetForRally();
            if (!b.Body.isKinematic)
            {
                b.Body.linearVelocity = Vector3.zero;
                b.Body.angularVelocity = Vector3.zero;
            }
            b.gameObject.SetActive(false);
        }
    }

    void UpdateScore() => SetScore(string.Format(playFormat, Kills, Attempts, attemptsPerRound));

    void SetScore(string text)
    {
        if (scoreText != null) scoreText.text = text;
    }

    void SetRoundText(string text)
    {
        if (roundText != null) roundText.text = text;
    }

    void ShowResult(string text) => ShowResult(text, Color.white, 0f);
    void ShowResult(string text, Color color)
    {
        ShowResult(text, color, holdResultUntilServeCrosses ? maxResultSeconds : resultTextSeconds);
        hideWhenServeCrosses = holdResultUntilServeCrosses;
    }

    void ShowResult(string text, Color color, float seconds)
    {
        hideWhenServeCrosses = false;
        if (resultText == null) return;
        resultText.text = text;
        resultText.color = color;
        hideResultAt = seconds > 0f ? Time.time + seconds : -1f;
    }

    static string Label(Outcome o) => o switch
    {
        Outcome.Kill => "KILL",
        Outcome.Out => "OUT",
        Outcome.Net => "NET",
        Outcome.Miss => "MISS",
        Outcome.Dug => "DUG",
        Outcome.Block => "BLOCKED",
        _ => "RE-SERVE",
    };

    static Color ResultColor(Outcome o) => o switch
    {
        Outcome.Kill => new Color(0.3f, 1f, 0.4f),
        Outcome.ReServe => new Color(0.7f, 0.8f, 1f),
        Outcome.Dug => new Color(1f, 0.75f, 0.25f),
        Outcome.Block => new Color(0.85f, 0.45f, 1f),
        _ => new Color(1f, 0.35f, 0.3f),
    };
}
