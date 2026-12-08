using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

[RequireComponent(typeof(HandTracker))]
public class HandColliders : MonoBehaviour
{
    [Header("Contact")]
    [Tooltip("Palm sweep radius in meters. Increase to make contact easier.")]
    [SerializeField, Min(0.01f)] float handRadius = 0.10f;
    [Tooltip("Palm speed toward the ball in m/s needed to register a swing.")]
    [SerializeField, Min(0.05f)] float minimumSwingSpeed = 0.55f;
    [Tooltip("Seconds before either hand can score another contact.")]
    [SerializeField, Min(0f)] float hitCooldown = 0.20f;
    [Tooltip("Seconds to ignore this hand after releasing a grab.")]
    [SerializeField, Min(0f)] float afterReleaseDelay = 0.2f;
    [Tooltip("Layers containing physical volleyball colliders. Empty uses Ball.")]
    [SerializeField] LayerMask hitLayers;

    [Header("Shot tuning")]
    [Tooltip("Multiply the swing speed measured perpendicular to the palm.")]
    [SerializeField, Min(0f)] float speedMultiplier = 3f;
    [Tooltip("Minimum launch speed in m/s before court assistance.")]
    [SerializeField, Min(0f)] float minimumShotSpeed = 8f;
    [Tooltip("Maximum final ball speed in m/s.")]
    [SerializeField, Min(0.1f)] float speedCap = 15f;
    [Tooltip("Forward rotation in radians per second.")]
    [SerializeField, Min(0f)] float topspin = 9f;
    [Tooltip("0 follows the palm exactly. 1 aims the full shot into the opponent's court.")]
    [SerializeField, Range(0f, 1f)] float courtAssist = 0.9f;

    class Hand
    {
        public Handedness side;
        public GameObject group;
        public XRBaseInteractor[] interactors;
        public Vector3 previousLocal;
        public bool hasSample;
        public float releasedUntil;
    }

    readonly Collider[] overlaps = new Collider[16];
    readonly RaycastHit[] hits = new RaycastHit[16];
    Hand[] hands;
    HandTracker tracker;
    float nextHitTime;

    void Start()
    {
        tracker = GetComponent<HandTracker>();
        var modality = GetComponentInChildren<XRInputModalityManager>(true);
        if (hitLayers.value == 0) hitLayers = LayerMask.GetMask("Ball");
        hands = new[] {
            MakeHand(Handedness.Left, modality != null ? modality.leftHand : null),
            MakeHand(Handedness.Right, modality != null ? modality.rightHand : null)
        };
    }

    static Hand MakeHand(Handedness side, GameObject group) => new Hand
    {
        side = side,
        group = group,
        interactors = group != null ? group.GetComponentsInChildren<XRBaseInteractor>(true) : System.Array.Empty<XRBaseInteractor>()
    };

    void FixedUpdate()
    {
        foreach (var hand in hands)
        {
            foreach (var interactor in hand.interactors)
                if (interactor != null && interactor.isActiveAndEnabled && interactor.hasSelection)
                {
                    hand.releasedUntil = Time.fixedTime + afterReleaseDelay;
                    hand.hasSample = false;
                    break;
                }

            if (Time.fixedTime <= hand.releasedUntil || (hand.group != null && !hand.group.activeInHierarchy)
                || !tracker.TryGetPalmPose(hand.side, out var pose))
            {
                hand.hasSample = false;
                continue;
            }

            // Transport the previous sample with the rig so locomotion cannot generate a swing.
            Vector3 start = transform.TransformPoint(hand.previousLocal);
            if (hand.hasSample && Time.fixedTime >= nextHitTime)
                TryStrike(start, pose);
            hand.previousLocal = transform.InverseTransformPoint(pose.position);
            hand.hasSample = true;
        }
    }

    void TryStrike(Vector3 start, Pose palm)
    {
        Vector3 delta = palm.position - start;
        Vector3 normal = palm.rotation * Vector3.down;
        float speed = Vector3.Dot(delta, normal) / Time.fixedDeltaTime;
        if (speed < minimumSwingSpeed) return;

        // A cast alone can miss a ball already touching the palm at the start of the tick.
        Volleyball ball = null;
        float nearest = float.PositiveInfinity;
        int count = Physics.OverlapSphereNonAlloc(start, handRadius, overlaps, hitLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            Consider(overlaps[i], 0f, start, delta, ref ball, ref nearest);

        count = Physics.SphereCastNonAlloc(start, handRadius, delta.normalized, hits, delta.magnitude,
            hitLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            Consider(hits[i].collider, hits[i].distance, start, delta, ref ball, ref nearest);

        if (ball == null) return;
        float launchSpeed = Mathf.Min(speedCap, Mathf.Max(minimumShotSpeed, speed * speedMultiplier));
        Vector3 velocity = AssistShot(ball.Body.worldCenterOfMass, normal * launchSpeed);
        var body = ball.Body;
        body.linearVelocity = Vector3.ClampMagnitude(velocity, speedCap);
        body.maxAngularVelocity = Mathf.Max(body.maxAngularVelocity, topspin);
        body.angularVelocity = Vector3.Cross(Vector3.up, velocity).normalized * topspin;
        nextHitTime = Time.fixedTime + hitCooldown;
        RallyEvents.RaiseBallHit(ball, body.linearVelocity);
    }

    static void Consider(Collider collider, float distance, Vector3 start, Vector3 delta,
        ref Volleyball nearestBall, ref float nearest)
    {
        var body = collider.attachedRigidbody;
        if (distance >= nearest || body == null || body.isKinematic ||
            Vector3.Dot(body.worldCenterOfMass - start, delta) < 0f ||
            !body.TryGetComponent<Volleyball>(out var ball) || ball.IsHeld) return;
        nearest = distance;
        nearestBall = ball;
    }

    Vector3 AssistShot(Vector3 start, Vector3 raw)
    {
        var court = CourtBounds.Instance;
        if (courtAssist <= 0f || court == null || !court.IsBuilt || court.SideOf(start) != CourtSide.Ours)
            return raw;

        float baseline = court.OurEnd == CourtBounds.End.South ? court.MaxZ : court.MinZ;
        float targetZ = Mathf.Lerp(court.NetZ, baseline, 0.60f);
        float travel = Mathf.Abs(targetZ - start.z);
        float aimX = start.x + raw.normalized.x * travel;
        float targetX = Mathf.Clamp(aimX, Mathf.Lerp(court.MinX, court.MaxX, 0.12f),
            Mathf.Lerp(court.MinX, court.MaxX, 0.88f));
        float floor = court.transform.position.y;
        Vector3 target = new Vector3(targetX, floor + 0.1f, targetZ);
        float flight = Mathf.Max(0.35f, Vector3.ProjectOnPlane(target - start, Vector3.up).magnitude / Mathf.Max(0.1f, raw.magnitude));

        // Under gravity, height at fraction f is chord height + g*T²*f*(1-f)/2.
        float f = Mathf.Abs(court.NetZ - start.z) / travel;
        float lift = floor + 2.85f - Mathf.Lerp(start.y, target.y, f);
        if (lift > 0f && f > 0.001f && f < 1f && Physics.gravity.y < 0f)
            flight = Mathf.Max(flight, Mathf.Sqrt(2f * lift / (-Physics.gravity.y * f * (1f - f))));
        Vector3 assisted = (target - start) / flight - Physics.gravity * (0.5f * flight);
        return Vector3.Lerp(raw, assisted, courtAssist);
    }

    void OnDisable()
    {
        if (hands != null)
            foreach (var hand in hands) hand.hasSample = false;
    }
}
