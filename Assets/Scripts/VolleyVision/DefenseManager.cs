using System.Collections.Generic;
using UnityEngine;

public class DefenseManager : MonoBehaviour
{
    [Header("Team")]
    [Tooltip("Players closer than this (m) to the net count as front row (unless set on their OpponentAI).")]
    [SerializeField] float frontRowMaxFromNet = 3f;
    [SerializeField] float agentRadius = 0.3f;
    [SerializeField] float acceleration = 8f;

    [Header("Defense (digging)")]
    [Tooltip("Defender walking/running speed (m/s). Slow/medium so good spikes still get through.")]
    [SerializeField] float defenderSpeed = 2.5f;
    [Tooltip("Seconds after the spike before defenders start moving.")]
    [SerializeField] float reactionTime = 0.25f;
    [Tooltip("Defenders also chase balls landing this far (m) outside the lines.")]
    [SerializeField] float chaseOutMargin = 0.2f;
    [Tooltip("A defender digs the ball if it passes within this horizontal distance (m) of them...")]
    [SerializeField] float digReach = 0.7f;
    [Tooltip("...and no higher than this (m) above the floor.")]
    [SerializeField] float digMaxHeight = 1.8f;
    [Tooltip("Upward speed (m/s) of the dug ball, just for show.")]
    [SerializeField] float digPopSpeed = 5f;

    [Header("Block (hard mode only)")]
    [SerializeField] bool useBlock = true;
    [Tooltip("Speed (m/s) blockers shuffle along the net to line up with the hitter.")]
    [SerializeField] float blockerSpeed = 3f;
    [Tooltip("How far (m) off the net blockers stand on their side.")]
    [SerializeField] float blockOffNet = 0.35f;
    [Tooltip("Distance (m) between the two blockers' centres.")]
    [SerializeField] float blockerSpacing = 0.75f;
    [Tooltip("Each blocker covers this far (m) to each side of their centre.")]
    [SerializeField] float blockHalfWidth = 0.4f;
    [Tooltip("How high (m) a blocker's hands reach standing. A jump adds Block Jump Height.")]
    [SerializeField] float blockStandingReach = 2.25f;
    [SerializeField] float blockJumpHeight = 0.45f;
    [Tooltip("Seconds a block jump lasts.")]
    [SerializeField] float blockJumpTime = 0.8f;
    [Tooltip("Random error (s) in the blockers' jump timing, so the block isn't perfect.")]
    [SerializeField] float blockTimingError = 0.15f;
    [Tooltip("How far (m) the block's hands reach over the net onto the hitter's side.")]
    [SerializeField] float blockOverNet = 0.15f;
    [Tooltip("How far (m) behind the net on their side the block still catches the ball.")]
    [SerializeField] float blockDepth = 0.5f;

    [SerializeField] bool logEvents = true;

    readonly List<OpponentAI> players = new List<OpponentAI>();
    readonly List<OpponentAI> blockers = new List<OpponentAI>();

    Volleyball attackBall;
    bool attackLive;
    Vector3 lastBallPos;

    void Awake()
    {
        foreach (Transform child in transform)
        {
            if (child.GetComponentInChildren<Animator>(true) == null) continue;
            var ai = child.GetComponent<OpponentAI>();
            if (ai == null) ai = child.gameObject.AddComponent<OpponentAI>();
            players.Add(ai);
        }
    }

    void Start()
    {
        foreach (var p in players) p.Init(frontRowMaxFromNet, agentRadius, acceleration);
        int front = 0;
        foreach (var p in players) if (p.IsFrontRow) front++;
        Debug.Log($"[DefenseManager] {players.Count} opponents ({front} front row, {players.Count - front} back row)");
    }

    void OnEnable()
    {
        RallyEvents.BallSet += OnBallSet;
        RallyEvents.BallHit += OnBallHit;
        RallyEvents.BallLanded += OnBallLanded;
        RallyEvents.RallyReset += OnRallyReset;
    }

    void OnDisable()
    {
        RallyEvents.BallSet -= OnBallSet;
        RallyEvents.BallHit -= OnBallHit;
        RallyEvents.BallLanded -= OnBallLanded;
        RallyEvents.RallyReset -= OnRallyReset;
    }

    void OnBallSet(Volleyball ball)
    {
        blockers.Clear();
        var court = CourtBounds.Instance;
        var setter = SetterAI.Instance;
        if (!useBlock || GameDifficulty.IsEasy || court == null || !court.EnsureBuilt() || setter == null || setter.HitSpot == null) return;

        Vector3 hit = setter.HitSpot.position;
        var front = players.FindAll(p => p.IsFrontRow);
        front.Sort((a, b) => Mathf.Abs(a.Position.x - hit.x).CompareTo(Mathf.Abs(b.Position.x - hit.x)));
        for (int i = 0; i < front.Count && i < 2; i++) blockers.Add(front[i]);
        if (blockers.Count == 0) return;

        float theirSign = -court.OurSign;
        float z = court.NetZ + theirSign * blockOffNet;
        blockers.Sort((a, b) => a.Position.x.CompareTo(b.Position.x));
        float arrival = setter.LastSetTime + setter.LastSetFlightTime;
        for (int i = 0; i < blockers.Count; i++)
        {
            float offset = blockers.Count == 1 ? 0f : (i == 0 ? -0.5f : 0.5f) * blockerSpacing;
            blockers[i].MoveTo(new Vector3(hit.x + offset, 0f, z), blockerSpeed);
            blockers[i].LookAt(hit);
            float startAt = arrival - blockJumpTime * 0.5f + Random.Range(-blockTimingError, blockTimingError);
            blockers[i].ScheduleJump(startAt, blockJumpHeight, blockJumpTime);
        }
        if (logEvents) Debug.Log($"[DefenseManager] Block: {string.Join(", ", blockers.ConvertAll(b => b.name))} at x {hit.x:F1}");
    }

    // ------------------------------------------------------------------ defense: chase the spike

    void OnBallHit(Volleyball ball, Vector3 velocity)
    {
        var rm = RoundManager.Instance;
        if (attackLive || ball == null) return;
        if (rm != null && rm.Current != RoundManager.State.AwaitAttack && rm.Current != RoundManager.State.AwaitLanding) return;

        var court = CourtBounds.Instance;
        if (court == null || !court.EnsureBuilt()) return;

        attackBall = ball;
        attackLive = true;
        lastBallPos = ball.transform.position;

        Vector3 landing = PredictLanding(ball.transform.position, velocity, ball.Body.linearDamping, court.transform.position.y);
        bool theirSide = court.SideOf(landing) == CourtSide.Theirs;
        bool nearlyIn = landing.x >= court.MinX - chaseOutMargin && landing.x <= court.MaxX + chaseOutMargin
                     && landing.z >= court.MinZ - chaseOutMargin && landing.z <= court.MaxZ + chaseOutMargin;

        foreach (var p in players)
        {
            p.LookAt(landing);
            if (blockers.Contains(p)) continue;
            if (theirSide && nearlyIn) StartCoroutineChase(p, ClampToTheirHalf(landing, court));
        }
        if (logEvents) Debug.Log($"[DefenseManager] Attack heading to {landing:F1} ({(theirSide && nearlyIn ? "defending" : "letting it go")})");
    }

    void StartCoroutineChase(OpponentAI p, Vector3 target) => StartCoroutine(ChaseAfterDelay(p, target));

    System.Collections.IEnumerator ChaseAfterDelay(OpponentAI p, Vector3 target)
    {
        yield return new WaitForSeconds(reactionTime);
        if (attackLive) p.MoveTo(target, defenderSpeed);
    }

    Vector3 ClampToTheirHalf(Vector3 p, CourtBounds court)
    {
        float theirSign = -court.OurSign;
        float theirEnd = theirSign > 0f ? court.MaxZ : court.MinZ;
        float zNear = court.NetZ + theirSign * 0.3f;
        float zFar = theirEnd + theirSign * 1f;
        p.x = Mathf.Clamp(p.x, court.MinX - 1f, court.MaxX + 1f);
        p.z = Mathf.Clamp(p.z, Mathf.Min(zNear, zFar), Mathf.Max(zNear, zFar));
        return p;
    }

    static Vector3 PredictLanding(Vector3 p, Vector3 v, float damping, float floorY)
    {
        float dt = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
        float keep = Mathf.Max(0f, 1f - damping * dt);
        for (int i = 0; i < 500; i++)
        {
            v += Physics.gravity * dt;
            v *= keep;
            p += v * dt;
            if (p.y <= floorY + 0.11f) break;
        }
        return p;
    }

    // ------------------------------------------------------------------ touches

    void FixedUpdate()
    {
        if (!attackLive) return;
        if (attackBall == null || !attackBall.gameObject.activeInHierarchy) { attackLive = false; return; }

        var court = CourtBounds.Instance;
        if (court == null) return;
        Vector3 now = attackBall.transform.position;
        Vector3 mid = (now + lastBallPos) * 0.5f;
        lastBallPos = now;
        float floorY = court.transform.position.y;

        foreach (var b in blockers)
        {
            if (InBlock(now, b, court, floorY) || InBlock(mid, b, court, floorY)) { Block(b, court); return; }
        }

        if (court.SideOf(now) != CourtSide.Theirs) return;
        foreach (var p in players)
        {
            if (blockers.Contains(p)) continue;
            if (InDigReach(now, p, floorY) || InDigReach(mid, p, floorY)) { Dig(p, court); return; }
        }
    }

    bool InBlock(Vector3 ball, OpponentAI b, CourtBounds court, float floorY)
    {
        if (Mathf.Abs(ball.x - b.Position.x) > blockHalfWidth) return false;
        float intoTheirs = -court.DistanceFromNetOnOurSide(ball); // + on their side
        if (intoTheirs < -blockOverNet || intoTheirs > blockDepth) return false;
        float y = ball.y - floorY;
        return y >= 2.2f && y <= blockStandingReach + b.Lift;
    }

    bool InDigReach(Vector3 ball, OpponentAI p, float floorY)
    {
        Vector3 d = ball - p.Position;
        d.y = 0f;
        return d.magnitude <= digReach && ball.y - floorY <= digMaxHeight;
    }

    void Dig(OpponentAI p, CourtBounds court)
    {
        var ball = attackBall;
        attackLive = false;
        p.Stop();
        p.PlayReach();

        Vector3 toMiddle = new Vector3(-ball.transform.position.x * 0.3f, 0f, 0f);
        Vector3 incoming = ball.Body.linearVelocity;
        ball.Body.linearVelocity = toMiddle + Vector3.up * digPopSpeed;
        ball.Body.angularVelocity = Vector3.zero;

        if (RallyFeedback.Instance != null) RallyFeedback.Instance.PlayContactAt(ball.transform.position, incoming.magnitude);
        if (logEvents) Debug.Log($"[DefenseManager] DUG by {p.name}");
        RallyEvents.RaiseBallDug(ball);
    }

    void Block(OpponentAI b, CourtBounds court)
    {
        var ball = attackBall;
        attackLive = false;

        Vector3 incoming = ball.Body.linearVelocity;
        ball.Body.linearVelocity = new Vector3(incoming.x * 0.2f, -2f, court.OurSign * 3f);
        ball.Body.angularVelocity = Vector3.zero;

        if (RallyFeedback.Instance != null) RallyFeedback.Instance.PlayContactAt(ball.transform.position, incoming.magnitude);
        if (logEvents) Debug.Log($"[DefenseManager] BLOCKED by {b.name}");
        RallyEvents.RaiseBallBlocked(ball);
    }

    // ------------------------------------------------------------------ reset

    void OnBallLanded(Vector3 point, CourtSide side, bool inBounds)
    {
        attackLive = false;
        foreach (var p in players) p.Stop();
    }

    void OnRallyReset()
    {
        StopAllCoroutines();
        attackLive = false;
        attackBall = null;
        blockers.Clear();
        foreach (var p in players) p.ResetHome();
    }

    void OnDrawGizmos()
    {
        if (!Application.isPlaying) return;
        var court = CourtBounds.Instance;
        if (court == null) return;
        Gizmos.color = new Color(0.85f, 0.45f, 1f, 0.8f);
        float floorY = court.transform.position.y;
        foreach (var b in blockers)
        {
            float top = blockStandingReach + b.Lift;
            Vector3 c = new Vector3(b.Position.x, floorY + (2.2f + top) * 0.5f, court.NetZ + (-court.OurSign) * (blockDepth - blockOverNet) * 0.5f);
            Gizmos.DrawWireCube(c, new Vector3(blockHalfWidth * 2f, Mathf.Max(0.01f, top - 2.2f), blockDepth + blockOverNet));
        }
    }
}
