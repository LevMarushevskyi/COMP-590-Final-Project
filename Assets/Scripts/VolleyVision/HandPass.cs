using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.Hands;

[DefaultExecutionOrder(-100)]
public class HandPass : MonoBehaviour
{
    [Header("Hand pose")]
    [Tooltip("Empty = found on the XR Origin.")]
    [SerializeField] HandTracker handTracker;
    [Tooltip("Palms must be closer together than this (m).")]
    [SerializeField] float maxPalmGap = 0.20f;
    [Tooltip("Palm midpoint must be at least this far below the head (m).")]
    [SerializeField] float minBelowHead = 0.4f;
    [Tooltip("Palm midpoint must be at most this far below the head (m).")]
    [SerializeField] float maxBelowHead = 1.0f;
    [Tooltip("Palm midpoint must be at least this far in front of the head, along the flat forward direction (m).")]
    [SerializeField] float minInFront = 0.1f;
    [Tooltip("The contact spot is the palm midpoint moved this far back toward the body (m), roughly the forearms.")]
    [SerializeField] float forearmBack = 0.15f;
    [Tooltip("A ball this close to the forearm spot gets passed (m).")]
    [SerializeField] float contactRadius = 0.35f;

    [Header("Easy mode")]
    [Tooltip("Easy: palms closer than this (m) count as clasped.")]
    [SerializeField] float easyPalmGap = 0.3f;
    [Tooltip("Easy: clasped hands must be at least this far below the head (m). No in-front check.")]
    [SerializeField] float easyMinBelowHead = 0.15f;
    [SerializeField] float easyMaxBelowHead = 1.3f;
    [Tooltip("Easy: a ball this close (m) to the platform gets passed, always straight to the setter.")]
    [SerializeField] float easyContactRadius = 0.6f;

    [Header("Fallback input (Editor and controllers)")]
    [Tooltip("Leave with no bindings to use either trigger plus P on the keyboard.")]
    [SerializeField] InputActionProperty passAction;
    [Tooltip("Seconds the arms stay out after a press.")]
    [SerializeField] float timingWindow = 0.3f;
    [Tooltip("Contact this soon after the press = perfect pass.")]
    [SerializeField] float perfectWindow = 0.1f;
    [Tooltip("Largest miss (m) for a press made at the very start of the timing window.")]
    [SerializeField] float maxAimError = 1.2f;
    [Tooltip("Reach (m) for button passes. Bigger than the hand reach, since the head-based spot is only a guess.")]
    [SerializeField] float buttonContactRadius = 0.7f;
    [SerializeField] float buttonBelowHead = 0.75f;
    [SerializeField] float buttonInFront = 0.35f;

    [Header("Timing")]
    [Tooltip("Seconds after a pass or press before another one can happen.")]
    [SerializeField] float cooldown = 0.5f;

    [Header("Where the pass goes")]
    [Tooltip("Where the setter takes the ball. Empty = 'SetterTarget' in the scene, or one is created 1 m off the net between middle and right front.")]
    [SerializeField] Transform aimAssistTarget;
    [Tooltip("Facing within this angle of the target sends the pass to it.")]
    [SerializeField] float aimAssistAngle = 45f;
    [Tooltip("Seconds the pass is in the air.")]
    [SerializeField] float passFlightTime = 1.3f;
    [Tooltip("Without aim assist: how far ahead the pass lands, and how high above the forearms.")]
    [SerializeField] float freePassDistance = 4f;
    [SerializeField] float freePassHeight = 1.5f;
    [Tooltip("Height (m) above the court for an auto-created SetterTarget.")]
    [SerializeField] float setterTargetHeight = 2.3f;

    [Header("Feedback (optional)")]
    [Tooltip("Play RallyFeedback's contact sound on each pass.")]
    [SerializeField] bool playPassSound = true;
    [Range(0f, 1f)] [SerializeField] float hapticAmplitude = 0.7f;
    [SerializeField] float hapticDuration = 0.12f;
    [Tooltip("The 'arms' platform from the serve-receive puzzle. Shown on each button press, and held on the forearms while hands are clasped in easy mode. Empty = a child named 'Pass Arms'.")]
    [SerializeField] GameObject platformVisual;
    [SerializeField] float platformShowSeconds = 0.25f;

    public bool HandsArmed { get; private set; }

    InputAction action;
    bool ownsAction;
    Transform head;
    bool buttonArmed;
    float buttonArmedAt, cooldownUntil, hidePlatformAt;
    Vector3 palmMidpoint;
    bool wasHandsArmed;

    void Awake()
    {
        if (platformVisual == null)
        {
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t.name == "Pass Arms") { platformVisual = t.gameObject; break; }
        }
        if (platformVisual != null)
        {
            foreach (var c in platformVisual.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            platformVisual.SetActive(false);
        }

        action = passAction.action;
        if (action == null || action.bindings.Count == 0)
        {
            action = new InputAction("Pass", InputActionType.Button);
            action.AddBinding("<XRController>{LeftHand}/{TriggerButton}");
            action.AddBinding("<XRController>{RightHand}/{TriggerButton}");
            action.AddBinding("<Keyboard>/p");
            ownsAction = true;
        }
    }

    void Start()
    {
        if (handTracker == null) handTracker = FindAnyObjectByType<HandTracker>();
        if (handTracker == null) Debug.LogWarning("[HandPass] No HandTracker found; only the trigger / P fallback will work.", this);
        if (aimAssistTarget == null) aimAssistTarget = FindOrCreateSetterTarget();
    }

    void OnEnable() => action?.Enable();

    void OnDisable()
    {
        if (ownsAction) action?.Disable();
        buttonArmed = false;
        HandsArmed = false;
    }

    void OnDestroy()
    {
        if (ownsAction) action?.Dispose();
    }

    bool Allowed => RoundManager.IsAwaitingPass;

    void Update()
    {
        if (platformVisual != null && platformVisual.activeSelf && Time.time >= hidePlatformAt)
            platformVisual.SetActive(false);

        if (head == null)
        {
            if (Camera.main == null) return;
            head = Camera.main.transform;
        }

        HandsArmed = ReadHandPose();
        if (HandsArmed != wasHandsArmed)
        {
            Debug.Log($"[HandPass] Hands {(HandsArmed ? "armed" : "dropped")}");
            wasHandsArmed = HandsArmed;
        }

        if (!Allowed) { buttonArmed = false; return; }

        if (GameDifficulty.IsEasy && HandsArmed) ShowPlatformAt(HandForearmSpot(), 0.1f);

        if (action.WasPressedThisFrame() && Time.time >= cooldownUntil)
        {
            buttonArmed = true;
            buttonArmedAt = Time.time;
            cooldownUntil = Time.time + cooldown;
            ShowPlatform();
        }

        if (buttonArmed && Time.time - buttonArmedAt > timingWindow)
        {
            buttonArmed = false;
            Debug.Log("[HandPass] Whiff (button). Time it as the ball reaches you.");
        }
    }

    void FixedUpdate()
    {
        if (head == null || !Allowed || (Time.time < cooldownUntil && !buttonArmed)) return;

        if (HandsArmed)
        {
            var ball = FindBallInReach(HandForearmSpot(), GameDifficulty.IsEasy ? easyContactRadius : contactRadius);
            if (ball != null)
            {
                cooldownUntil = Time.time + cooldown;
                buttonArmed = false;
                Pass(ball, 0f, "hands");
                return;
            }
        }

        if (buttonArmed)
        {
            var ball = FindBallInReach(ButtonForearmSpot(), buttonContactRadius);
            if (ball != null)
            {
                buttonArmed = false;
                Pass(ball, Time.time - buttonArmedAt, "button");
            }
        }
    }

    bool ReadHandPose()
    {
        if (handTracker == null || head == null) return false;
        if (!handTracker.TryGetPalmPose(Handedness.Left, out var left) ||
            !handTracker.TryGetPalmPose(Handedness.Right, out var right))
            return false;

        bool easy = GameDifficulty.IsEasy;
        if (Vector3.Distance(left.position, right.position) > (easy ? easyPalmGap : maxPalmGap)) return false;

        palmMidpoint = (left.position + right.position) * 0.5f;
        float below = head.position.y - palmMidpoint.y;
        if (easy) return below >= easyMinBelowHead && below <= easyMaxBelowHead;
        if (below < minBelowHead || below > maxBelowHead) return false;

        float inFront = Vector3.Dot(palmMidpoint - head.position, FlatForward());
        return inFront >= minInFront;
    }

    Vector3 HandForearmSpot() => palmMidpoint - FlatForward() * forearmBack;

    Vector3 ButtonForearmSpot() =>
        head.position + FlatForward() * buttonInFront + Vector3.down * buttonBelowHead;

    Vector3 FlatForward()
    {
        Vector3 f = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        return f.sqrMagnitude < 1e-4f ? Vector3.forward : f.normalized;
    }

    static Volleyball FindBallInReach(Vector3 spot, float radius)
    {
        Volleyball best = null;
        float bestDist = radius;
        foreach (var b in Volleyball.Active)
        {
            if (b == null || b.IsHeld || b.LastTouch != BallTouch.Launched) continue;
            float d = Vector3.Distance(b.transform.position, spot);
            if (d <= bestDist) { best = b; bestDist = d; }
        }
        return best;
    }

    void Pass(Volleyball ball, float secondsAfterPress, string how)
    {
        Vector3 from = ball.transform.position;
        Vector3 forward = FlatForward();
        float incomingSpeed = ball.Body.linearVelocity.magnitude;

        Vector3 target;
        bool assisted = false;
        if (aimAssistTarget != null && GameDifficulty.IsEasy)
        {
            target = aimAssistTarget.position;
            assisted = true;
        }
        else if (aimAssistTarget != null)
        {
            Vector3 toTarget = Vector3.ProjectOnPlane(aimAssistTarget.position - head.position, Vector3.up);
            if (Vector3.Angle(forward, toTarget) <= aimAssistAngle)
            {
                target = aimAssistTarget.position;
                assisted = true;
            }
            else target = from + forward * freePassDistance + Vector3.up * freePassHeight;
        }
        else target = from + forward * freePassDistance + Vector3.up * freePassHeight;

        float error = 0f;
        if (how == "button" && !GameDifficulty.IsEasy && secondsAfterPress > perfectWindow)
            error = Mathf.InverseLerp(perfectWindow, timingWindow, secondsAfterPress) * maxAimError;
        Vector2 miss = Random.insideUnitCircle.normalized * error;
        target += new Vector3(miss.x, 0f, miss.y);

        float t = Mathf.Max(0.3f, passFlightTime);
        Vector3 velocity = BallFlight.VelocityToHit(from, target, t, ball.Body);

        ball.Body.isKinematic = false;
        ball.Body.linearVelocity = velocity;
        ball.Body.angularVelocity = Vector3.Cross(Vector3.up, velocity.normalized) * -3f; // a little backspin
        ball.MarkPassed();

        Buzz();
        if (playPassSound && RallyFeedback.Instance != null)
            RallyFeedback.Instance.PlayContactAt(from, incomingSpeed);
        Debug.Log($"[HandPass] Pass ({how}) {(assisted ? "to SetterTarget" : "free, not facing the setter")}" +
                  (error > 0f ? $", off by {error:F2} m" : ""));
        RallyEvents.RaiseBallPassed(ball);
    }

    Transform FindOrCreateSetterTarget()
    {
        var existing = GameObject.Find("SetterTarget");
        if (existing != null) return existing.transform;

        var court = CourtBounds.Instance;
        if (court == null || !court.EnsureBuilt())
        {
            Debug.LogWarning("[HandPass] No SetterTarget and no CourtBounds; passes will go straight ahead.", this);
            return null;
        }

        Vector3 forward = new Vector3(0f, 0f, -court.OurSign);
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        float midX = (court.MinX + court.MaxX) * 0.5f, halfW = (court.MaxX - court.MinX) * 0.5f;
        var go = new GameObject("SetterTarget (auto)");
        go.transform.position = new Vector3(midX + right.x * halfW / 3f,
                                            court.transform.position.y + setterTargetHeight,
                                            court.NetZ + court.OurSign * 1f);
        Debug.Log($"[HandPass] Created SetterTarget at {go.transform.position:F2}");
        return go.transform;
    }

    void ShowPlatform()
    {
        if (head == null) return;
        ShowPlatformAt(ButtonForearmSpot(), platformShowSeconds);
    }

    void ShowPlatformAt(Vector3 spot, float seconds)
    {
        if (platformVisual == null || head == null) return;
        platformVisual.transform.SetPositionAndRotation(spot, Quaternion.LookRotation(FlatForward(), Vector3.up));
        platformVisual.SetActive(true);
        hidePlatformAt = Mathf.Max(hidePlatformAt, Time.time + seconds);
    }

    void Buzz()
    {
        Buzz(XRNode.LeftHand);
        Buzz(XRNode.RightHand);
    }

    void Buzz(XRNode node)
    {
        var device = InputDevices.GetDeviceAtXRNode(node);
        if (device.isValid && device.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
            device.SendHapticImpulse(0, hapticAmplitude, hapticDuration);
    }

    void OnDrawGizmos()
    {
        if (!Application.isPlaying || head == null) return;
        if (HandsArmed)
        {
            Gizmos.color = new Color(0.3f, 1f, 0.4f, 0.6f);
            Gizmos.DrawWireSphere(HandForearmSpot(), contactRadius);
        }
        else
        {
            Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.3f);
            Gizmos.DrawWireSphere(ButtonForearmSpot(), buttonContactRadius);
        }
        if (aimAssistTarget != null)
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(aimAssistTarget.position, 0.25f);
        }
    }
}
