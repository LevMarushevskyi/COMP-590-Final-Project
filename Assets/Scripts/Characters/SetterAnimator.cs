using UnityEngine;
using UnityEngine.AI;


public class SetterAnimator : MonoBehaviour
{
    static readonly int SpeedId = Animator.StringToHash("Speed");
    static readonly int SetId = Animator.StringToHash("Set");

    [SerializeField] Animator animator;
    [SerializeField] Transform releasePoint;
    [Tooltip("Smooths the Speed value so the run/idle blend doesn't flicker.")]
    [SerializeField] float speedDamping = 0.1f;

    public Transform ReleasePoint => releasePoint;

    NavMeshAgent agent;
    Vector3 lastPosition;

    void Awake()
    {
        if (animator == null) animator = GetComponentInChildren<Animator>();
        agent = GetComponent<NavMeshAgent>();
        lastPosition = transform.position;
    }

    void Update()
    {
        if (animator == null) return;

        float speed;
        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            speed = agent.velocity.magnitude;
        }
        else
        {
            Vector3 delta = transform.position - lastPosition;
            delta.y = 0f;
            speed = Time.deltaTime > 0f ? delta.magnitude / Time.deltaTime : 0f;
        }
        lastPosition = transform.position;
        animator.SetFloat(SpeedId, speed, speedDamping, Time.deltaTime);
    }

    public void PlaySet()
    {
        if (animator != null) animator.SetTrigger(SetId);
    }
}
