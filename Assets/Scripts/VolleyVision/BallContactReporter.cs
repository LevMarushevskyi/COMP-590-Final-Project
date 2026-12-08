using UnityEngine;

/// <summary>
/// On Volleyball.prefab. Turns collisions with tagged surfaces into RallyEvents:
/// Ground = BallLanded (first touch only), Net = BallHitNet (sound only), Wall = landed out on their side.
/// Untagged objects (hands, posts without tags, props) are ignored.
/// </summary>
[RequireComponent(typeof(Volleyball))]
[DisallowMultipleComponent]
public class BallContactReporter : MonoBehaviour
{
    public const string GroundTag = "Ground";
    public const string NetTag = "Net";
    public const string WallTag = "Wall";

    /// <summary>
    /// Set by RoundManager. While false, landings aren't reported (net sounds still are).
    /// Defaults to true so the ball can be tested without a RoundManager.
    /// </summary>
    public static bool RallyLive = true;

    [Tooltip("Log every tagged contact to the Console.")]
    [SerializeField] bool logContacts = true;

    public bool Landed { get; private set; }

    Volleyball ball;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => RallyLive = true;

    void Awake() => ball = GetComponent<Volleyball>();

    // Pooled balls are deactivated between rallies, so a fresh serve always starts un-landed.
    void OnEnable() => Landed = false;

    public void ResetForRally() => Landed = false;

    /// <summary>Only balls in play count: served, passed or set. Rack balls being held or thrown don't.</summary>
    bool InPlay => ball.LastTouch == BallTouch.Launched || ball.LastTouch == BallTouch.Passed || ball.LastTouch == BallTouch.Set;

    void OnCollisionEnter(Collision collision)
    {
        // String compare instead of CompareTag so a missing tag doesn't spam errors before tags are set up.
        string tag = collision.collider.tag;
        bool ground = tag == GroundTag, net = tag == NetTag, wall = tag == WallTag;
        if (!ground && !net && !wall) return;

        Vector3 point = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;

        if (net)
        {
            if (logContacts) Debug.Log($"[BallContactReporter] {name} hit the net at {point:F2}");
            RallyEvents.RaiseBallHitNet(ball);
            return;
        }

        if (Landed || !RallyLive || !InPlay) return;
        Landed = true;

        if (wall)
        {
            if (logContacts) Debug.Log($"[BallContactReporter] {name} hit wall '{collision.collider.name}' at {point:F2} -> OUT (Theirs)");
            RallyEvents.RaiseBallLanded(point, CourtSide.Theirs, false);
            return;
        }

        var court = CourtBounds.Instance;
        if (court == null)
        {
            Debug.LogWarning("[BallContactReporter] No CourtBounds in the scene; reporting landing as out on their side.", this);
            RallyEvents.RaiseBallLanded(point, CourtSide.Theirs, false);
            return;
        }

        CourtSide side = court.SideOf(point);
        bool inBounds = court.IsIn(point);
        if (logContacts) Debug.Log($"[BallContactReporter] {name} landed at {point:F2} -> {side} {(inBounds ? "IN" : "OUT")}");
        RallyEvents.RaiseBallLanded(point, side, inBounds);
    }
}
