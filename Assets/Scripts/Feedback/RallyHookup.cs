using UnityEngine;


public class RallyHookup : MonoBehaviour
{
    [Tooltip("Count kills/attempts here. Turn off if Lev's round manager keeps the score.")]
    [SerializeField] bool countScore = true;

    bool playerHitThisRally;
    bool attemptCounted;

    void OnEnable()
    {
        RallyEvents.BallSet += OnSet;
        RallyEvents.BallHit += OnHit;
        RallyEvents.BallHitNet += OnNet;
        RallyEvents.BallLanded += OnLanded;
        RallyEvents.RallyReset += OnReset;
    }

    void OnDisable()
    {
        RallyEvents.BallSet -= OnSet;
        RallyEvents.BallHit -= OnHit;
        RallyEvents.BallHitNet -= OnNet;
        RallyEvents.BallLanded -= OnLanded;
        RallyEvents.RallyReset -= OnReset;
    }

    void OnSet(Volleyball ball)
    {
        if (RallyFeedback.Instance != null && ball != null) RallyFeedback.Instance.PlaySetAt(ball.transform.position);
        if (SwingJump.Instance != null) SwingJump.Instance.SetAttackPhase(true);
    }

    void OnHit(Volleyball ball, Vector3 velocity)
    {
        playerHitThisRally = true;
        if (RallyFeedback.Instance != null && ball != null)
            RallyFeedback.Instance.PlayContactAt(ball.transform.position, velocity.magnitude);
    }

    void OnNet(Volleyball ball)
    {
        if (RallyFeedback.Instance != null && ball != null) RallyFeedback.Instance.PlayNetAt(ball.transform.position);
    }

    void OnLanded(Vector3 point, CourtSide side, bool inBounds)
    {
        if (RallyFeedback.Instance != null) RallyFeedback.Instance.PlayLandingAt(point);
        if (SwingJump.Instance != null) SwingJump.Instance.SetAttackPhase(false);

        if (countScore && playerHitThisRally && !attemptCounted && RallyFeedback.Instance != null)
        {
            attemptCounted = true;
            RallyFeedback.Instance.RecordAttempt(side == CourtSide.Theirs && inBounds);
        }
    }

    void OnReset()
    {
        playerHitThisRally = false;
        attemptCounted = false;
        if (SwingJump.Instance != null) SwingJump.Instance.SetAttackPhase(false);
        var resetter = FindAnyObjectByType<RallyResetter>();
        if (resetter != null) resetter.ResetToStart();
    }
}
