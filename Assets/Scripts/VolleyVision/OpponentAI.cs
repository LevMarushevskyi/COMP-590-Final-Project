using UnityEngine;
using UnityEngine.AI;

[DisallowMultipleComponent]
public class OpponentAI : MonoBehaviour
{
    public enum Row { Auto, Front, Back }

    static readonly int SpeedId = Animator.StringToHash("Speed");
    static readonly int ReachId = Animator.StringToHash("Set");

    [Tooltip("Auto = front row if within 3 m of the net.")]
    [SerializeField] Row row = Row.Auto;

    public bool IsFrontRow { get; private set; }
    public float Lift { get; private set; }
    public Vector3 Position => transform.position;

    NavMeshAgent agent;
    bool useAgent;
    Animator animator;
    Transform model;
    Vector3 modelBaseLocal;
    Vector3 homePosition;
    Quaternion homeRotation;
    Vector3 directTarget;
    bool directMoving;
    float moveSpeed;
    Vector3 lastPosition;
    Vector3? lookAt;
    float jumpStart = -1f, jumpTime, jumpHeight;
    bool reachPlayed;

    public void Init(float frontRowMaxFromNet, float agentRadius, float acceleration)
    {
        homePosition = transform.position;
        homeRotation = transform.rotation;
        lastPosition = homePosition;

        animator = GetComponentInChildren<Animator>();
        if (animator != null)
        {
            animator.applyRootMotion = false;
            model = animator.transform != transform ? animator.transform : null;
            if (model != null) modelBaseLocal = model.localPosition;
        }

        var court = CourtBounds.Instance;
        float fromNet = court != null && court.EnsureBuilt() ? Mathf.Abs(transform.position.z - court.NetZ) : 99f;
        IsFrontRow = row == Row.Front || (row == Row.Auto && fromNet < frontRowMaxFromNet);

        if (NavMesh.SamplePosition(transform.position, out var hit, 0.3f, NavMesh.AllAreas))
        {
            agent = GetComponent<NavMeshAgent>();
            if (agent == null) agent = gameObject.AddComponent<NavMeshAgent>();
            agent.radius = agentRadius;
            agent.acceleration = acceleration;
            agent.angularSpeed = 720f;
            agent.stoppingDistance = 0.05f;
            agent.baseOffset = 0f;
            agent.updateRotation = false;
            agent.autoBraking = true;
            useAgent = agent.isOnNavMesh;
            if (!useAgent) agent.enabled = false;
        }
        if (!useAgent)
            Debug.Log($"[OpponentAI] {name}: no NavMesh here, moving directly. Bake the NavMesh over their half to use pathfinding.", this);
    }

    public void MoveTo(Vector3 point, float speed)
    {
        moveSpeed = speed;
        point.y = homePosition.y;
        if (useAgent)
        {
            agent.speed = speed;
            agent.isStopped = false;
            agent.SetDestination(point);
        }
        else
        {
            directTarget = point;
            directMoving = true;
        }
    }

    public void Stop()
    {
        if (useAgent && agent.isOnNavMesh) agent.isStopped = true;
        directMoving = false;
    }

    public void LookAt(Vector3? point) => lookAt = point;

    public void ResetHome()
    {
        Stop();
        jumpStart = -1f;
        SetLift(0f);
        if (useAgent && agent.isOnNavMesh) agent.Warp(homePosition);
        else transform.position = homePosition;
        transform.rotation = homeRotation;
        lastPosition = homePosition;
        lookAt = null;
    }

    public void ScheduleJump(float startAt, float height, float time)
    {
        jumpStart = startAt;
        jumpHeight = height;
        jumpTime = Mathf.Max(0.1f, time);
        reachPlayed = false;
    }

    public void PlayReach()
    {
        if (animator != null) animator.SetTrigger(ReachId);
    }

    void Update()
    {
        if (!useAgent && directMoving)
        {
            Vector3 p = Vector3.MoveTowards(transform.position, directTarget, moveSpeed * Time.deltaTime);
            transform.position = p;
            if ((p - directTarget).sqrMagnitude < 0.0004f) directMoving = false;
        }

        UpdateJump();
        Face();

        if (animator != null)
        {
            Vector3 delta = transform.position - lastPosition;
            delta.y = 0f;
            float speed = Time.deltaTime > 0f ? delta.magnitude / Time.deltaTime : 0f;
            animator.SetFloat(SpeedId, speed, 0.1f, Time.deltaTime);
        }
        lastPosition = transform.position;
    }

    void UpdateJump()
    {
        if (jumpStart < 0f) return;
        float e = Time.time - jumpStart;
        if (e < 0f) return;
        if (!reachPlayed) { PlayReach(); reachPlayed = true; } // arms up at takeoff
        float u = e / jumpTime;
        if (u >= 1f)
        {
            jumpStart = -1f;
            SetLift(0f);
            return;
        }
        SetLift(4f * jumpHeight * u * (1f - u));
    }

    void SetLift(float y)
    {
        Lift = y;
        if (model != null) model.localPosition = modelBaseLocal + Vector3.up * y;
    }

    void Face()
    {
        Quaternion target = homeRotation;
        if (lookAt.HasValue)
        {
            Vector3 d = lookAt.Value - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude > 0.01f) target = Quaternion.LookRotation(d, Vector3.up);
        }
        transform.rotation = Quaternion.RotateTowards(transform.rotation, target, 540f * Time.deltaTime);
    }
}
