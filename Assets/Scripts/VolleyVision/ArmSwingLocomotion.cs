using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Hands;

[DisallowMultipleComponent]
public class ArmSwingLocomotion : MonoBehaviour
{
    public enum DirectionSource { SwingAndHands, HandPointing, Head }

    [Header("Hands")]
    [Tooltip("Empty = found on the XR Origin. Used whenever a palm is tracked.")]
    [SerializeField] HandTracker handTracker;
    [Tooltip("Fallback when hands aren't tracked. Empty = children named Left/Right Controller.")]
    [SerializeField] Transform leftHand;
    [SerializeField] Transform rightHand;
    [Tooltip("Frames used to smooth hand velocity.")]
    [Range(2, 8)] [SerializeField] int smoothingFrames = 4;

    [Header("Detecting the run")]
    [Tooltip("Arm swing speed (m/s, each hand relative to the other, halved) below which you don't move.")]
    [SerializeField] float minSwingSpeed = 0.6f;
    [Tooltip("Out-of-phase motion must be this many times stronger than in-phase motion. Rejects the jump swing and the pass.")]
    [SerializeField] float antiphaseRatio = 1.5f;
    [Tooltip("Both hands must be at least this far (m) below the head, so arms raised to hit don't count.")]
    [SerializeField] float minHandDropBelowHead = 0.25f;
    [Tooltip("Seconds the swing reading takes to fade, so the speed holds through the turn at the end of each swing.")]
    [SerializeField] float swingFadeTime = 0.3f;

    [Header("Speed")]
    [Tooltip("Travel speed (m/s) per m/s of arm swing above Min Swing Speed.")]
    [SerializeField] float speedPerSwing = 2f;
    [Tooltip("Top running speed (m/s).")]
    [SerializeField] float maxSpeed = 4.5f;
    [Tooltip("How fast you speed up (m/s per second).")]
    [SerializeField] float acceleration = 8f;
    [Tooltip("How fast you slow down when the arms stop (m/s per second).")]
    [SerializeField] float deceleration = 6f;

    [Header("Direction")]
    [Tooltip("SwingAndHands: the line the arms swing along, pointed where the hands point. HandPointing: where the hands point. Head: where you look.")]
    [SerializeField] DirectionSource directionSource = DirectionSource.SwingAndHands;
    [Tooltip("How fast (degrees per second) the run direction turns toward the new direction.")]
    [SerializeField] float turnRate = 240f;

    [Header("Jumping and the net")]
    [Tooltip("Share of running speed carried through a swing-jump (0 = stop dead, 1 = full speed).")]
    [Range(0f, 1f)] [SerializeField] float airCarry = 0.5f;
    [Tooltip("Extra forward speed (m/s) during every swing-jump, in the direction the headset faced at takeoff, like a real approach jump. 1.4 m/s over the 0.7 s jump is about 1 m forward. 0 = straight up.")]
    [SerializeField] float jumpForwardSpeed = 1.4f;
    [Tooltip("Never run closer than this (m) to the net.")]
    [SerializeField] float netBuffer = 0.5f;

    [Header("Fallbacks")]
    [Tooltip("Hold Up Arrow to run where the head faces at this speed (m/s). Editor testing.")]
    [SerializeField] float keyboardSpeed = 3f;
    [Tooltip("Log when running starts and stops.")]
    [SerializeField] bool logState = true;

    public bool IsRunning => speed > 0.05f;
    public float NetBuffer => netBuffer;
    public float Speed => speed;
    public Vector3 Direction => moveDir;

    class HandState
    {
        public Transform t;
        public Handedness side;
        public bool valid;
        public Vector3 world;
        public Vector3 pointing;
        public readonly Queue<(float time, Vector3 pos)> samples = new Queue<(float, Vector3)>();
        public Vector3 velocity; // origin space
    }

    XROrigin origin;
    Transform head;
    CharacterController body;
    HandState left, right;
    float swing, speed;
    Vector3 moveDir, swingAxis;
    bool wasJumping, wasRunning;
    Vector3 jumpDir;

    void Awake()
    {
        origin = GetComponentInParent<XROrigin>();
        body = GetComponentInParent<CharacterController>();
    }

    void OnEnable() => RallyEvents.RallyReset += OnRallyReset;
    void OnDisable() => RallyEvents.RallyReset -= OnRallyReset;

    void OnRallyReset()
    {
        speed = 0f;
        swing = 0f;
    }

    void Start()
    {
        Transform root = Root;
        if (leftHand == null) leftHand = FindChild(root, "Left Controller");
        if (rightHand == null) rightHand = FindChild(root, "Right Controller");
        head = origin != null && origin.Camera != null ? origin.Camera.transform : Camera.main != null ? Camera.main.transform : null;

        if (handTracker == null) handTracker = root.GetComponentInChildren<HandTracker>(true);
        if (handTracker == null) handTracker = FindAnyObjectByType<HandTracker>();

        left = new HandState { t = leftHand, side = Handedness.Left };
        right = new HandState { t = rightHand, side = Handedness.Right };

        moveDir = head != null ? Flat(head.forward) : Vector3.forward;
        if (moveDir == Vector3.zero) moveDir = Vector3.forward;
        swingAxis = moveDir;

        if (head == null || (handTracker == null && (leftHand == null || rightHand == null)))
            Debug.LogWarning("[ArmSwingLocomotion] Missing hands or the head camera; only Up Arrow will work.", this);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f || head == null) return;
        float now = Time.time;
        Track(left, now);
        Track(right, now);

        bool jumping = SwingJump.Instance != null && SwingJump.Instance.IsJumping;
        if (jumping && !wasJumping)
        {
            speed *= airCarry;
            jumpDir = Flat(head.forward);
        }
        wasJumping = jumping;

        float target = 0f;
        Vector3 desired = moveDir;

        if (!jumping)
        {
            float raw = ReadSwing();
            swing = raw > swing ? Mathf.Lerp(swing, raw, 1f - Mathf.Exp(-dt * 15f))
                                : Mathf.Lerp(swing, raw, 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, swingFadeTime)));
            target = Mathf.Clamp((swing - minSwingSpeed) * speedPerSwing, 0f, maxSpeed);
            if (target > 0f && TryGetDirection(out Vector3 d)) desired = d;

            var kb = Keyboard.current;
            if (kb != null && kb.upArrowKey.isPressed)
            {
                target = keyboardSpeed;
                desired = Flat(head.forward);
            }

            float rate = target > speed ? acceleration : deceleration;
            speed = Mathf.MoveTowards(speed, target, rate * dt);
        }

        if (desired != Vector3.zero)
            moveDir = Vector3.RotateTowards(moveDir, desired, turnRate * Mathf.Deg2Rad * dt, 0f).normalized;

        LogState();
        Vector3 step = moveDir * speed * dt;
        if (jumping) step += jumpDir * jumpForwardSpeed * dt;
        if (step.sqrMagnitude < 1e-8f) return;

        Vector3 delta = KeepOffNet(step);
        if (delta == Vector3.zero) return;

        if (body != null && body.enabled) body.Move(delta);
        else Root.position += delta;
    }

    float ReadSwing()
    {
        if (!left.valid || !right.valid) return 0f;

        float maxHandY = head.position.y - minHandDropBelowHead;
        if (left.world.y > maxHandY || right.world.y > maxHandY) return 0f;

        float anti = 0.5f * (left.velocity - right.velocity).magnitude;
        float inPhase = 0.5f * (left.velocity + right.velocity).magnitude;
        return anti > inPhase * antiphaseRatio ? anti : 0f;
    }

    bool TryGetDirection(out Vector3 dir)
    {
        dir = Vector3.zero;
        Vector3 pointing = Flat(left.pointing, false) + Flat(right.pointing, false);
        bool havePointing = left.valid && right.valid && pointing.sqrMagnitude > 0.04f;

        switch (directionSource)
        {
            case DirectionSource.Head:
                dir = Flat(head.forward);
                break;

            case DirectionSource.HandPointing:
                if (havePointing) dir = pointing.normalized;
                break;

            default: // SwingAndHands
                Vector3 rel = Flat(Root.TransformDirection(left.velocity - right.velocity), false);
                if (rel.sqrMagnitude > 0.01f)
                {
                    if (Vector3.Dot(rel, swingAxis) < 0f) rel = -rel;
                    swingAxis = Vector3.Slerp(swingAxis, rel.normalized, 0.2f).normalized;
                }
                Vector3 forwardHint = havePointing ? pointing : Flat(head.forward);
                dir = Vector3.Dot(swingAxis, forwardHint) >= 0f ? swingAxis : -swingAxis;
                break;
        }
        return dir != Vector3.zero;
    }

    Vector3 KeepOffNet(Vector3 delta)
    {
        var court = CourtBounds.Instance;
        if (court == null || !court.EnsureBuilt()) return delta;

        Vector3 next = head.position + delta;
        if (court.DistanceFromNetOnOurSide(next) >= netBuffer) return delta;

        Vector3 awayFromNet = new Vector3(0f, 0f, court.OurSign);
        float towardNet = -Vector3.Dot(delta, awayFromNet);
        if (towardNet > 0f) delta += awayFromNet * towardNet;
        return delta;
    }

    void Track(HandState h, float now)
    {
        if (!TryGetHandPose(h, out Vector3 world, out Vector3 pointing))
        {
            h.valid = false;
            h.samples.Clear();
            h.velocity = Vector3.zero;
            return;
        }
        h.valid = true;
        h.world = world;
        h.pointing = pointing;

        Vector3 p = Root.InverseTransformPoint(world);
        h.samples.Enqueue((now, p));
        while (h.samples.Count > smoothingFrames) h.samples.Dequeue();
        if (h.samples.Count >= 2)
        {
            var oldest = h.samples.Peek();
            float dt = now - oldest.time;
            h.velocity = dt > 1e-4f ? (p - oldest.pos) / dt : Vector3.zero;
        }
    }

    bool TryGetHandPose(HandState h, out Vector3 world, out Vector3 pointing)
    {
        if (handTracker != null && handTracker.TryGetPalmPose(h.side, out Pose pose))
        {
            world = pose.position;
            pointing = pose.rotation * Vector3.forward;
            return true;
        }
        if (h.t != null && h.t.gameObject.activeInHierarchy)
        {
            world = h.t.position;
            pointing = h.t.forward;
            return true;
        }
        world = pointing = Vector3.zero;
        return false;
    }

    void LogState()
    {
        bool running = IsRunning;
        if (running == wasRunning) return;
        wasRunning = running;
        if (logState) Debug.Log(running ? "[ArmSwingLocomotion] Running" : "[ArmSwingLocomotion] Stopped");
    }

    Transform Root => origin != null ? origin.transform : transform;

    static Vector3 Flat(Vector3 v, bool normalize = true)
    {
        v.y = 0f;
        if (!normalize) return v;
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.zero;
    }

    static Transform FindChild(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    void OnDrawGizmosSelected()
    {
        if (head == null) return;
        Vector3 from = new Vector3(head.position.x, Root.position.y + 0.05f, head.position.z);
        Gizmos.color = IsRunning ? Color.green : Color.gray;
        Gizmos.DrawLine(from, from + moveDir * (0.5f + speed * 0.3f));
    }
}
