using UnityEngine;

[RequireComponent(typeof(Volleyball))]
[DisallowMultipleComponent]
public class BallContactReporter : MonoBehaviour
{
    public const string GroundTag = "Ground";
    public const string NetTag = "Net";
    public const string WallTag = "Wall";

    public static bool RallyLive = true;

    [Tooltip("Log every tagged contact to the Console.")]
    [SerializeField] bool logContacts = true;

    public bool Landed { get; private set; }

    Volleyball ball;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => RallyLive = true;

    void Awake() => ball = GetComponent<Volleyball>();

    void OnEnable() => Landed = false;

    public void ResetForRally() => Landed = false;

    bool InPlay => ball.LastTouch == BallTouch.Launched || ball.LastTouch == BallTouch.Passed || ball.LastTouch == BallTouch.Set;

    void OnCollisionEnter(Collision collision)
    {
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
