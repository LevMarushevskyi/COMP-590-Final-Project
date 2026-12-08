using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.XR.Hands;

[DisallowMultipleComponent]
public class SwingJump : MonoBehaviour
{
    public static SwingJump Instance { get; private set; }

    [Header("Hands")]
    [Tooltip("Empty = found on the XR Origin. Used whenever a palm is tracked.")]
    [SerializeField] HandTracker handTracker;
    [Tooltip("Fallback when hands aren't tracked. Empty = children named Left/Right Controller.")]
    [SerializeField] Transform leftHand;
    [SerializeField] Transform rightHand;

    public enum JumpTrigger { HandsUp, Swing, Either }

    [Header("Trigger")]
    [Tooltip("HandsUp: raise both hands above your head to jump. Swing: the two-arm back-and-up swing. Either: both work.")]
    [SerializeField] JumpTrigger jumpTrigger = JumpTrigger.HandsUp;
    [Tooltip("HandsUp: both hands must be this far (m) above the head.")]
    [SerializeField] float handsAboveHead = 0.05f;
    [Tooltip("HandsUp: hands must stay up this long (s) before the jump, so a quick flail doesn't count.")]
    [SerializeField] float handsUpHold = 0.08f;

    [Header("Swing detection")]
    [Tooltip("Upward hand speed (m/s, relative to the XR Origin) that counts as the swing.")]
    [SerializeField] float minUpSpeed = 2f;
    [Tooltip("Both hands must swing within this many seconds of each other.")]
    [SerializeField] float maxHandGap = 0.15f;
    [Tooltip("Hips are this far below the head. Hands must be below the hips during the back swing.")]
    [SerializeField] float hipDropFromHead = 0.7f;
    [Tooltip("How far behind the body (m) the hands must go during the back swing.")]
    [SerializeField] float behindBodyDistance = 0.05f;
    [Tooltip("The back swing counts for this long (s) before the forward swing must come.")]
    [SerializeField] float backSwingMemory = 0.8f;
    [Tooltip("Frames used to smooth hand velocity (3-5).")]
    [Range(2, 8)] [SerializeField] int smoothingFrames = 4;

    [Header("Jump")]
    [SerializeField] float jumpHeight = 0.7f;
    [SerializeField] float hangTime = 0.7f;
    [Tooltip("Seconds to hover at the top of the jump before coming down, to line up the hit.")]
    [SerializeField] float apexHover = 0.35f;
    [SerializeField] float cooldown = 0.4f;

    [Header("Rules")]
    [Tooltip("Off = jumps allowed any time (for testing). On = only while the round manager says it's the attack phase.")]
    [SerializeField] bool requireAttackPhase = false;
    [Tooltip("Movement components (e.g. Continuous Move Provider) to pause during a jump. Empty = found automatically.")]
    [SerializeField] Behaviour[] pauseDuringJump;

    [Header("Events")]
    public UnityEvent onJump = new UnityEvent();
    public UnityEvent onLand = new UnityEvent();

    public bool IsJumping { get; private set; }
    public bool AutoTrigger { get; set; } = true;
    public float RiseTime => Mathf.Max(0.05f, hangTime * 0.5f);
    public float ApexHover => apexHover;
    public bool AttackPhase { get; private set; }
    public Vector3 OriginVelocity { get; private set; }
    public Vector3 LeftHandVelocity => left != null ? ToWorldDir(left.velocity) : Vector3.zero;
    public Vector3 RightHandVelocity => right != null ? ToWorldDir(right.velocity) : Vector3.zero;

    class HandState
    {
        public Transform t;
        public Handedness side;
        public bool valid;
        public Vector3 world;
        public readonly Queue<(float time, Vector3 pos)> samples = new Queue<(float, Vector3)>();
        public Vector3 velocity;          // origin space
        public float lastBackSwing = -99f;
        public float lastUpSwing = -99f;
    }

    XROrigin origin;
    Transform head;
    CharacterController body;
    HandState left, right;
    float jumpStart, baseY, nextJumpAllowed;
    float handsUpSince = -1f;
    float currentJumpHeight;
    bool needHandsDown;
    bool[] pausedWasEnabled;

    void Awake()
    {
        Instance = this;
        origin = GetComponentInParent<XROrigin>();
        body = GetComponentInParent<CharacterController>();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Start()
    {
        Transform root = origin != null ? origin.transform : transform;
        if (leftHand == null) leftHand = FindChild(root, "Left Controller");
        if (rightHand == null) rightHand = FindChild(root, "Right Controller");
        head = origin != null && origin.Camera != null ? origin.Camera.transform : Camera.main != null ? Camera.main.transform : null;

        if (pauseDuringJump == null || pauseDuringJump.Length == 0)
        {
            var found = new List<Behaviour>();
            foreach (var b in root.GetComponentsInChildren<Behaviour>(true))
                if (b != null && b != this && b.GetType().Name.Contains("MoveProvider")) found.Add(b);
            pauseDuringJump = found.ToArray();
        }

        if (handTracker == null) handTracker = root.GetComponentInChildren<HandTracker>(true);
        if (handTracker == null) handTracker = FindAnyObjectByType<HandTracker>();

        left = new HandState { t = leftHand, side = Handedness.Left };
        right = new HandState { t = rightHand, side = Handedness.Right };
        if (head == null || (handTracker == null && (leftHand == null || rightHand == null)))
            Debug.LogWarning("[SwingJump] Missing hands or the head camera; only the J key will work.", this);
    }

    void Update()
    {
        float now = Time.time;
        Track(left, now);
        Track(right, now);

        if (IsJumping) { UpdateJump(now); return; }

        if (Keyboard.current != null && Keyboard.current.jKey.wasPressedThisFrame) { TryJump(); return; }

        if (head == null || !left.valid || !right.valid) return;
        if (!AutoTrigger) return;

        bool handsUp = left.world.y > head.position.y + handsAboveHead && right.world.y > head.position.y + handsAboveHead;
        if (!handsUp) { handsUpSince = -1f; needHandsDown = false; }

        bool allowed = (!requireAttackPhase || AttackPhase) && now >= nextJumpAllowed;
        if (!allowed)
        {
            if (handsUp) needHandsDown = true;
            return;
        }

        if (jumpTrigger != JumpTrigger.Swing && handsUp && !needHandsDown)
        {
            if (handsUpSince < 0f) handsUpSince = now;
            if (now - handsUpSince >= handsUpHold)
            {
                needHandsDown = true;
                Debug.Log("[SwingJump] Jump (hands up)");
                TryJump();
                return;
            }
        }

        if (jumpTrigger == JumpTrigger.HandsUp) return;

        Detect(left, now);
        Detect(right, now);

        bool bothSwungUp = Mathf.Abs(left.lastUpSwing - right.lastUpSwing) <= maxHandGap
                           && now - Mathf.Max(left.lastUpSwing, right.lastUpSwing) < 0.05f;
        if (bothSwungUp) TryJump();
    }

    bool TryGetHandPosition(HandState h, out Vector3 world)
    {
        if (handTracker != null && handTracker.TryGetPalmPose(h.side, out Pose pose))
        {
            world = pose.position;
            return true;
        }
        if (h.t != null && h.t.gameObject.activeInHierarchy)
        {
            world = h.t.position;
            return true;
        }
        world = Vector3.zero;
        return false;
    }

    void Track(HandState h, float now)
    {
        if (!TryGetHandPosition(h, out Vector3 world))
        {
            h.valid = false;
            h.samples.Clear();
            h.velocity = Vector3.zero;
            return;
        }
        h.valid = true;
        h.world = world;
        Vector3 p = ToOrigin(world);
        h.samples.Enqueue((now, p));
        while (h.samples.Count > smoothingFrames) h.samples.Dequeue();
        if (h.samples.Count >= 2)
        {
            var oldest = h.samples.Peek();
            float dt = now - oldest.time;
            h.velocity = dt > 1e-4f ? (p - oldest.pos) / dt : Vector3.zero;
        }
    }

    void Detect(HandState h, float now)
    {
        Vector3 headLocal = ToOrigin(head.position);
        Vector3 fwd = ToOriginDir(head.forward);
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) return;
        fwd.Normalize();

        Vector3 hand = ToOrigin(h.world);
        float hipY = headLocal.y - hipDropFromHead;
        Vector3 offset = hand - headLocal;
        offset.y = 0f;
        bool backSwing = hand.y < hipY && Vector3.Dot(offset, fwd) < -behindBodyDistance;
        if (backSwing) h.lastBackSwing = now;

        bool swingingUp = h.velocity.y >= minUpSpeed && Vector3.Dot(h.velocity, fwd) > -0.5f;
        if (swingingUp && now - h.lastBackSwing <= backSwingMemory && h.lastUpSwing < h.lastBackSwing)
            h.lastUpSwing = now;
    }

    public void TryJump()
    {
        if (IsJumping || Time.time < nextJumpAllowed) return;
        if (requireAttackPhase && !AttackPhase) return;
        StartJump(jumpHeight);
    }

    public void ForceJump(float height)
    {
        if (IsJumping) return;
        needHandsDown = true;
        StartJump(Mathf.Max(0.05f, height));
    }

    void StartJump(float height)
    {
        currentJumpHeight = height;
        IsJumping = true;
        jumpStart = Time.time;
        baseY = Root.position.y;
        left.lastUpSwing = right.lastUpSwing = -99f;

        pausedWasEnabled = new bool[pauseDuringJump.Length];
        for (int i = 0; i < pauseDuringJump.Length; i++)
        {
            if (pauseDuringJump[i] == null) continue;
            pausedWasEnabled[i] = pauseDuringJump[i].enabled;
            pauseDuringJump[i].enabled = false;
        }
        if (body != null) body.enabled = false;

        onJump?.Invoke();
    }

    void UpdateJump(float now)
    {
        float half = Mathf.Max(0.05f, hangTime * 0.5f);
        float e = now - jumpStart;
        float y, vy;
        if (e < half)
        {
            float u = e / half;
            y = baseY + currentJumpHeight * (1f - (1f - u) * (1f - u));
            vy = 2f * currentJumpHeight * (1f - u) / half;
        }
        else if (e < half + apexHover)
        {
            y = baseY + currentJumpHeight;
            vy = 0f;
        }
        else
        {
            float u = Mathf.Clamp01((e - half - apexHover) / half);
            y = baseY + currentJumpHeight * (1f - u * u);
            vy = -2f * currentJumpHeight * u / half;
        }
        var p = Root.position;
        p.y = y;
        Root.position = p;
        OriginVelocity = new Vector3(0f, vy, 0f);
        if (e >= hangTime + apexHover) Land();
    }

    public void CancelJump()
    {
        if (!IsJumping) return;
        var p = Root.position;
        p.y = baseY;
        Root.position = p;
        Land();
    }

    void Land()
    {
        IsJumping = false;
        OriginVelocity = Vector3.zero;
        nextJumpAllowed = Time.time + cooldown;
        if (body != null) body.enabled = true;
        Physics.SyncTransforms();
        for (int i = 0; i < pauseDuringJump.Length; i++)
            if (pauseDuringJump[i] != null) pauseDuringJump[i].enabled = pausedWasEnabled[i];
        onLand?.Invoke();
    }

    public void SetAttackPhase(bool active) => AttackPhase = active;

    Transform Root => origin != null ? origin.transform : transform;
    Vector3 ToOrigin(Vector3 world) => Root.InverseTransformPoint(world);
    Vector3 ToOriginDir(Vector3 world) => Root.InverseTransformDirection(world);
    Vector3 ToWorldDir(Vector3 local) => Root.TransformDirection(local);

    static Transform FindChild(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }
}