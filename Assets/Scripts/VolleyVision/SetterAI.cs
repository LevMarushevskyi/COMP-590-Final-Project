using UnityEngine;
using UnityEngine.AI;

[RequireComponent(typeof(NavMeshAgent))]
[DisallowMultipleComponent]
public class SetterAI : MonoBehaviour
{
    [Header("Points (empty = found or created automatically)")]
    [Tooltip("Where the set goes. Empty = 'HitSpot' in the scene, or one is created at left front, 1.5 m in from the left sideline, just in front of where the player is stopped at the net.")]
    [SerializeField] Transform hitSpot;
    [Tooltip("Where the ball leaves the setter's hands. Empty = SetterAnimator's ReleasePoint, or a child named ReleasePoint.")]
    [SerializeField] Transform releasePoint;
    [Tooltip("Height (m) above the court for an auto-created HitSpot.")]
    [SerializeField] float hitSpotHeight = 2.9f;
    [Tooltip("Auto-created HitSpot: how far (m) in from the left sideline (attacker's view), along the net. Change it during Play to move the hitting lane; it applies on the next set. Easy mode puts the player here too.")]
    [SerializeField] float hitLaneAlongNet = 2f;
    [Tooltip("Auto-created HitSpot: how far (m) in front of the player's head the ball arrives, with the player stopped at ArmSwingLocomotion's net barrier.")]
    [SerializeField] float hitInFrontOfPlayer = 0.25f;
    [Tooltip("Auto-created HitSpot: never closer than this (m) to the net, so the ball clears the net tape.")]
    [SerializeField] float minHitSpotFromNet = 0.2f;

    [Header("Movement (applied to the NavMeshAgent)")]
    [SerializeField] float speed = 4f;
    [SerializeField] float acceleration = 20f;
    [SerializeField] float angularSpeed = 720f;
    [SerializeField] float stoppingDistance = 0.05f;
    [SerializeField] float agentRadius = 0.3f;
    [Tooltip("Top speed (m/s) when the setter has to hurry to reach a pass.")]
    [SerializeField] float maxSpeed = 8f;
    [Tooltip("Aim to arrive this many seconds before the ball.")]
    [SerializeField] float arriveEarly = 0.2f;
    [Tooltip("How fast the setter turns to face the ball (degrees per second).")]
    [SerializeField] float turnSpeed = 540f;

    [Header("Where the setter may go")]
    [Tooltip("Closest the setter gets to the net (m).")]
    [SerializeField] float minFromNet = 0.3f;
    [Tooltip("Farthest the setter goes from the net (m).")]
    [SerializeField] float maxFromNet = 2.5f;
    [Tooltip("Keep this far inside the sidelines (m).")]
    [SerializeField] float sidelineMargin = 0.3f;
    [Tooltip("If the pass comes down more than this far (m) outside the allowed area, it's unreachable: the setter doesn't move.")]
    [SerializeField] float unreachableSlack = 1.0f;

    [Header("Set")]
    [Tooltip("Height (m) above the setter's feet where the ball is met. ReleasePoint should be about here.")]
    [SerializeField] float setHeight = 2.3f;
    [Tooltip("Ball must be within this horizontal distance (m) of ReleasePoint to be set.")]
    [SerializeField] float setReach = 0.6f;
    [Tooltip("Ball may be this far (m) above setHeight and still be set.")]
    [SerializeField] float setAboveSlack = 0.2f;
    [Tooltip("Peak height (m) of the set above the setter's feet. Higher = more hang time to run in and jump. The gym ceiling is about 7 m up. Tune this first, 0.25 m at a time, before moving HitSpot.")]
    [SerializeField] float setPeakHeight = 6.2f;
    [Tooltip("Gravity on the set while it's in the air (1 = normal). Lower = slower, floatier set with more time to get under it, without going higher. Applies until the ball is hit, lands or the rally resets.")]
    [Range(0.2f, 1f)] [SerializeField] float setGravityScale = 0.55f;
    [Tooltip("Highest the set may peak (m above the setter's feet), so it never touches the ceiling.")]
    [SerializeField] float maxPeakHeight = 6.6f;

    [Header("Safety net (cut-order fallback)")]
    [Tooltip("If above 0: set the ball from ReleasePoint this many seconds after any pass, wherever it is. Use if passes are too unreliable for the demo.")]
    [SerializeField] float autoSetAfter = 0f;
    [Tooltip("Off = stand still at base (cut-order option). The set still happens when the ball comes into reach, or via Auto Set After.")]
    [SerializeField] bool moveToBall = true;

    NavMeshAgent agent;
    SetterAnimator setterAnimator;
    bool useAgent;
    Vector3 basePosition;
    Quaternion baseRotation;

    Volleyball ball;          // the pass we're chasing
    float passedAt;
    Vector3 destination;
    bool hasDestination;
    float currentSpeed;
    float faceHitSpotUntil;
    bool autoHitSpot;
    Volleyball floatingBall;

    public static SetterAI Instance { get; private set; }
    /// <summary>Where the set goes.</summary>
    public Transform HitSpot => hitSpot;
    public float LastSetTime { get; private set; } = -99f;
    public float LastSetFlightTime { get; private set; }

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        setterAnimator = GetComponent<SetterAnimator>();

        if (releasePoint == null && setterAnimator != null) releasePoint = setterAnimator.ReleasePoint;
        if (releasePoint == null) releasePoint = FindChild(transform, "ReleasePoint");

        agent.speed = speed;
        agent.acceleration = acceleration;
        agent.angularSpeed = angularSpeed;
        agent.stoppingDistance = stoppingDistance;
        agent.radius = agentRadius;
        agent.baseOffset = 0f;
        agent.updateRotation = false;
        agent.autoBraking = true;
        currentSpeed = speed;
    }

    void OnEnable()
    {
        Instance = this;
        RallyEvents.BallPassed += OnBallPassed;
        RallyEvents.BallHit += EndFloat;
        RallyEvents.BallLanded += EndFloatOnLanding;
        RallyEvents.RallyReset += OnRallyReset;
    }

    void OnDisable()
    {
        if (Instance == this) Instance = null;
        RallyEvents.BallPassed -= OnBallPassed;
        RallyEvents.BallHit -= EndFloat;
        RallyEvents.BallLanded -= EndFloatOnLanding;
        RallyEvents.RallyReset -= OnRallyReset;
    }

    void Start()
    {
        basePosition = transform.position;
        baseRotation = transform.rotation;

        useAgent = agent.isOnNavMesh;
        if (!useAgent)
        {
            agent.enabled = false;
            Debug.LogWarning("[SetterAI] Not on a baked NavMesh; moving directly instead. Bake the NavMeshSurface on Court to use the agent.", this);
        }

        if (releasePoint == null) Debug.LogError("[SetterAI] No ReleasePoint. Add a child named ReleasePoint about 2.3 m up.", this);
        if (hitSpot == null) hitSpot = FindOrCreateHitSpot();
        Debug.Log($"[SetterAI] Ready at {basePosition:F2}, {(useAgent ? "NavMesh" : "direct movement")}");
    }

    // ------------------------------------------------------------------ task 22-23: chase the pass

    void OnBallPassed(Volleyball passed)
    {
        if (passed == null || releasePoint == null) return;
        ball = passed;
        passedAt = Time.time;

        Vector3 p = passed.Body.worldCenterOfMass;
        Vector3 v = passed.Body.linearVelocity;
        float meetY = transform.position.y + setHeight;

        if (!TryTimeToHeight(p, v, meetY, out float t))
        {
            TryTimeToHeight(p, v, transform.position.y + 0.11f, out t);
            Debug.Log("[SetterAI] Pass stays below set height; heading for the landing point");
        }

        Vector3 meet = p + v * t;
        meet.y = transform.position.y;
        Vector3 releaseOffset = releasePoint.position - transform.position;
        releaseOffset.y = 0f;
        Vector3 stand = meet - releaseOffset;

        if (!ClampToOurFront(stand, out Vector3 clamped))
        {
            Debug.Log($"[SetterAI] Pass unreachable (comes down at {meet:F1}); not moving");
            return;
        }

        if (!moveToBall) return;

        float dist = Flat(clamped - transform.position).magnitude;
        float timeAvailable = Mathf.Max(0.1f, t - arriveEarly);
        currentSpeed = dist / speed > timeAvailable ? Mathf.Min(maxSpeed, dist / timeAvailable) : speed;
        GoTo(clamped);
        Debug.Log($"[SetterAI] Chasing pass: meet in {t:F2}s at {meet:F1}, {dist:F1} m at {currentSpeed:F1} m/s");
    }

    static bool TryTimeToHeight(Vector3 p, Vector3 v, float y, out float t)
    {
        float a = 0.5f * Physics.gravity.y, b = v.y, c = p.y - y;
        float disc = b * b - 4f * a * c;
        if (disc < 0f || Mathf.Approximately(a, 0f)) { t = 0f; return false; }
        t = Mathf.Max(0f, (-b - Mathf.Sqrt(disc)) / (2f * a));
        return true;
    }

    bool ClampToOurFront(Vector3 point, out Vector3 clamped)
    {
        clamped = point;
        var court = CourtBounds.Instance;
        if (court == null || !court.EnsureBuilt()) return true; // no court info: just go

        float fromNet = court.DistanceFromNetOnOurSide(point);
        float clampedFromNet = Mathf.Clamp(fromNet, minFromNet, maxFromNet);
        float x = Mathf.Clamp(point.x, court.MinX + sidelineMargin, court.MaxX - sidelineMargin);
        clamped = new Vector3(x, point.y, court.NetZ + court.OurSign * clampedFromNet);
        return Flat(clamped - point).magnitude <= unreachableSlack;
    }

    void GoTo(Vector3 target)
    {
        destination = target;
        hasDestination = true;
        if (useAgent && agent.isOnNavMesh)
        {
            agent.speed = currentSpeed;
            agent.SetDestination(target);
        }
    }

    // ------------------------------------------------------------------ task 24: the set

    void EndFloat(Volleyball b, Vector3 v) => floatingBall = null;
    void EndFloatOnLanding(Vector3 p, CourtSide s, bool inBounds) => floatingBall = null;

    Vector3 SetGravity => Physics.gravity * setGravityScale;

    void FixedUpdate()
    {
        if (floatingBall != null)
        {
            var fb = floatingBall;
            if (!fb.gameObject.activeInHierarchy || fb.LastTouch != BallTouch.Set || fb.IsHeld || fb.Body.isKinematic)
                floatingBall = null;
            else
                fb.Body.AddForce(Physics.gravity * (setGravityScale - 1f), ForceMode.Acceleration);
        }

        if (ball == null) return;

        bool rallyWaitingForSet = RoundManager.Instance == null || RoundManager.Instance.Current == RoundManager.State.AwaitSet;
        if (!ball.gameObject.activeInHierarchy || ball.LastTouch != BallTouch.Passed || !rallyWaitingForSet)
        {
            ball = null;
            return;
        }
        if (releasePoint == null || hitSpot == null) return;

        Vector3 bp = ball.Body.worldCenterOfMass;
        float meetY = transform.position.y + setHeight;
        bool falling = ball.Body.linearVelocity.y < 0f;
        bool inReach = Flat(bp - releasePoint.position).magnitude <= setReach;
        bool lowEnough = bp.y <= meetY + setAboveSlack && bp.y > transform.position.y + 0.5f;
        bool safetyNet = autoSetAfter > 0f && Time.time - passedAt >= autoSetAfter;

        if ((falling && inReach && lowEnough) || safetyNet)
            DoSet(safetyNet && !(falling && inReach && lowEnough));
    }

    void DoSet(bool fromSafetyNet)
    {
        var b = ball;
        ball = null;

        if (setterAnimator != null) setterAnimator.PlaySet();

        Vector3 from = releasePoint.position;
        var body = b.Body;
        body.isKinematic = false;
        b.transform.position = from;
        body.position = from;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;

        if (autoHitSpot) PlaceAutoHitSpot();
        SetVelocity(from, hitSpot.position, out float t);
        body.linearVelocity = BallFlight.VelocityToHit(from, hitSpot.position, t, body.linearDamping, SetGravity);
        floatingBall = b;
        body.AddForce(Physics.gravity * (setGravityScale - 1f), ForceMode.Acceleration);

        LastSetTime = Time.time;
        LastSetFlightTime = t;
        b.MarkSet();
        Stop();
        faceHitSpotUntil = Time.time + 1f;
        Debug.Log($"[SetterAI] Set{(fromSafetyNet ? " (safety net)" : "")} from {from:F2} to HitSpot {hitSpot.position:F2} (lane {hitLaneAlongNet:F1} m), {t:F1}s flight");
        RallyEvents.RaiseBallSet(b);
    }

    Vector3 SetVelocity(Vector3 from, Vector3 target, out float flightTime)
    {
        float g = -SetGravity.y;
        float floorY = transform.position.y;
        float peakY = floorY + Mathf.Min(setPeakHeight, maxPeakHeight);
        peakY = Mathf.Max(peakY, Mathf.Max(from.y, target.y) + 0.3f); // always arc above both ends

        float up = Mathf.Sqrt(2f * (peakY - from.y) / g);
        float down = Mathf.Sqrt(2f * (peakY - target.y) / g);
        flightTime = up + down;

        Vector3 flat = target - from;
        flat.y = 0f;
        return flat / flightTime + Vector3.up * (g * up);
    }

    // ------------------------------------------------------------------ task 25: back to base

    void OnRallyReset()
    {
        ball = null;
        floatingBall = null;
        currentSpeed = speed;
        if (useAgent) agent.speed = speed;
        GoTo(basePosition);
    }

    void Stop()
    {
        hasDestination = false;
        if (useAgent && agent.isOnNavMesh) agent.ResetPath();
    }

    // ------------------------------------------------------------------ per frame: movement fallback + facing

    void Update()
    {
        if (!useAgent && hasDestination)
        {
            Vector3 to = Flat(destination - transform.position);
            float step = currentSpeed * Time.deltaTime;
            if (to.magnitude <= Mathf.Max(stoppingDistance, step))
            {
                transform.position = new Vector3(destination.x, transform.position.y, destination.z);
                hasDestination = false;
            }
            else transform.position += to.normalized * step;
        }

        Vector3 look;
        if (Time.time < faceHitSpotUntil && hitSpot != null) look = hitSpot.position;
        else if (ball != null) look = ball.transform.position;
        else if (hasDestination && Flat(destination - basePosition).sqrMagnitude < 0.01f && Flat(destination - transform.position).sqrMagnitude > 0.04f)
            look = destination; // walking home
        else
        {
            transform.rotation = Quaternion.RotateTowards(transform.rotation, baseRotation, turnSpeed * Time.deltaTime);
            return;
        }

        Vector3 dir = Flat(look - transform.position);
        if (dir.sqrMagnitude > 1e-4f)
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir), turnSpeed * Time.deltaTime);
    }

    // ------------------------------------------------------------------ helpers

    Transform FindOrCreateHitSpot()
    {
        var existing = GameObject.Find("HitSpot");
        if (existing != null) return existing.transform;

        var court = CourtBounds.Instance;
        if (court == null || !court.EnsureBuilt())
        {
            Debug.LogError("[SetterAI] No HitSpot and no CourtBounds to place one.", this);
            return null;
        }

        hitSpot = new GameObject("HitSpot (auto)").transform;
        autoHitSpot = true;
        PlaceAutoHitSpot();
        Debug.Log($"[SetterAI] Created HitSpot at {hitSpot.position:F2}");
        return hitSpot;
    }

    void PlaceAutoHitSpot()
    {
        var court = CourtBounds.Instance;
        if (hitSpot == null || court == null || !court.EnsureBuilt()) return;

        Vector3 forward = new Vector3(0f, 0f, -court.OurSign);
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        float leftEdgeX = right.x > 0f ? court.MinX : court.MaxX;
        float along = Mathf.Clamp(hitLaneAlongNet, 0.3f, court.MaxX - court.MinX - 0.3f);
        var runner = FindAnyObjectByType<ArmSwingLocomotion>();
        float barrier = runner != null ? runner.NetBuffer : 0.5f;
        float fromNet = Mathf.Max(minHitSpotFromNet, barrier - hitInFrontOfPlayer);

        hitSpot.position = new Vector3(leftEdgeX + right.x * along,
                                       court.transform.position.y + hitSpotHeight,
                                       court.NetZ + court.OurSign * fromNet);
    }

    static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

    static Transform FindChild(Transform root, string childName)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == childName) return t;
        return null;
    }

    void OnDrawGizmosSelected()
    {
        if (releasePoint != null)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(releasePoint.position, setReach);
        }
        if (hitSpot != null)
        {
            Gizmos.color = Color.magenta;
            Gizmos.DrawWireSphere(hitSpot.position, 0.25f);
        }
        if (Application.isPlaying && hasDestination)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawLine(transform.position, destination);
        }
    }
}
