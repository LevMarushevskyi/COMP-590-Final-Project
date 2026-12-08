using System.Collections;
using Unity.XR.CoreUtils;
using UnityEngine;

public class EasyAttack : MonoBehaviour
{
    [Header("Where the player is placed")]
    [Tooltip("How far (m) off the net the player's head is placed.")]
    [SerializeField] float distanceFromNet = 0.75f;
    [Tooltip("How far (m) the ball is to the side of the head, so it's in front of the hitting shoulder.")]
    [SerializeField] float shoulderOffset = 0.2f;
    [Tooltip("On = hits with the right hand (ball to the right of the head). Off = left hand.")]
    [SerializeField] bool rightHanded = true;
    [Tooltip("On = face the setter after being moved. Off = face the net.")]
    [SerializeField] bool faceSetter = true;
    [Tooltip("Seconds after the set before the player is moved, so they see the set leave the setter.")]
    [SerializeField] float placeDelay = 0.3f;

    [Header("The jump")]
    [Tooltip("At the top of the jump the ball should be this far (m) above the head, about where raised hands reach.")]
    [SerializeField] float reachAboveHead = 0.45f;
    [Tooltip("Jump height limits (m).")]
    [SerializeField] float minJumpHeight = 0.2f;
    [SerializeField] float maxJumpHeight = 2f;
    [Tooltip("Shifts the jump earlier (+) or later (-) in seconds, if the ball keeps arriving before or after the hover.")]
    [SerializeField] float jumpEarlier = 0f;

    XROrigin origin;
    CharacterController body;
    ArmSwingLocomotion runner;
    Vector3 lastPlacedHead;
    bool placed;

    void OnEnable()
    {
        RallyEvents.BallSet += OnBallSet;
        RallyEvents.RallyReset += OnRallyReset;
        GameDifficulty.Changed += Apply;
    }

    void OnDisable()
    {
        RallyEvents.BallSet -= OnBallSet;
        RallyEvents.RallyReset -= OnRallyReset;
        GameDifficulty.Changed -= Apply;
        StopAllCoroutines();
        if (runner != null) runner.enabled = true;
    }

    void Start()
    {
        origin = FindAnyObjectByType<XROrigin>();
        if (origin != null) body = origin.GetComponentInChildren<CharacterController>();
        runner = FindAnyObjectByType<ArmSwingLocomotion>();
        if (origin == null) Debug.LogWarning("[EasyAttack] No XR Origin found.", this);
        Apply(GameDifficulty.Current);
    }

    void Apply(Difficulty d)
    {
        if (SwingJump.Instance != null) SwingJump.Instance.AutoTrigger = d == Difficulty.Hard;
    }

    void OnBallSet(Volleyball ball)
    {
        if (!GameDifficulty.IsEasy) return;
        StopAllCoroutines();
        StartCoroutine(Attack());
    }

    void OnRallyReset()
    {
        StopAllCoroutines();
        placed = false;
        if (runner != null) runner.enabled = true;
    }

    IEnumerator Attack()
    {
        var setter = SetterAI.Instance;
        var jump = SwingJump.Instance;
        if (setter == null || setter.HitSpot == null || jump == null || origin == null || origin.Camera == null)
        {
            Debug.LogWarning("[EasyAttack] Needs SetterAI with a HitSpot, SwingJump and an XR Origin.", this);
            yield break;
        }

        float arrival = setter.LastSetTime + setter.LastSetFlightTime;
        yield return new WaitForSeconds(placeDelay);

        Vector3 hit = setter.HitSpot.position;
        if (runner != null) runner.enabled = false;
        PlacePlayer(hit);

        float startAt = arrival - jump.RiseTime - jump.ApexHover * 0.5f - jumpEarlier;
        while (Time.time < startAt) yield return null;

        float headY = origin.Camera.transform.position.y;
        float height = Mathf.Clamp(hit.y - reachAboveHead - headY, minJumpHeight, maxJumpHeight);
        jump.ForceJump(height);
        Debug.Log($"[EasyAttack] Jump {height:F2} m, ball due in {arrival - Time.time:F2}s");
    }

    void PlacePlayer(Vector3 hit)
    {
        var court = CourtBounds.Instance;
        if (court == null || !court.EnsureBuilt()) return;

        Vector3 forward = new Vector3(0f, 0f, -court.OurSign);
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Vector3 headTarget = hit - right * (rightHanded ? shoulderOffset : -shoulderOffset);
        headTarget.z = court.NetZ + court.OurSign * distanceFromNet;

        if (SwingJump.Instance != null) SwingJump.Instance.CancelJump();
        bool hadBody = body != null && body.enabled;
        if (hadBody) body.enabled = false;

        Vector3 facing = forward;
        if (faceSetter && SetterAI.Instance != null)
        {
            Vector3 toSetter = SetterAI.Instance.transform.position - headTarget;
            toSetter.y = 0f;
            if (toSetter.sqrMagnitude > 0.01f) facing = toSetter.normalized;
        }

        float floorY = origin.transform.position.y;
        origin.MatchOriginUpCameraForward(Vector3.up, facing);
        float headHeight = origin.Camera.transform.position.y - origin.transform.position.y;
        origin.MoveCameraToWorldLocation(new Vector3(headTarget.x, floorY + headHeight, headTarget.z));
        var p = origin.transform.position;
        p.y = floorY;
        origin.transform.position = p;

        Physics.SyncTransforms();
        if (hadBody) body.enabled = true;

        lastPlacedHead = origin.Camera.transform.position;
        placed = true;
        Debug.Log($"[EasyAttack] Placed player at {lastPlacedHead:F2} for HitSpot {hit:F2}");
    }

    void OnDrawGizmos()
    {
        if (!placed) return;
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(lastPlacedHead, 0.15f);
    }
}
