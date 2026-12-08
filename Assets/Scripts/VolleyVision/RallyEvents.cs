using System;
using UnityEngine;

public enum CourtSide { Ours, Theirs }

public static class RallyEvents
{
    public static event Action<Volleyball> BallPassed;
    public static event Action<Volleyball> BallSet;
    public static event Action<Volleyball, Vector3> BallHit;               // ball, velocity after the hit
    public static event Action<Vector3, CourtSide, bool> BallLanded;      // point, side, inBounds
    public static event Action<Volleyball> BallHitNet;
    public static event Action RallyReset;
    public static event Action<bool, int, int> RoundOver;                 // won, kills, attempts

    public static void RaiseBallPassed(Volleyball b) => BallPassed?.Invoke(b);
    public static void RaiseBallSet(Volleyball b) => BallSet?.Invoke(b);
    public static void RaiseBallHit(Volleyball b, Vector3 v) => BallHit?.Invoke(b, v);
    public static void RaiseBallLanded(Vector3 p, CourtSide s, bool inBounds) => BallLanded?.Invoke(p, s, inBounds);
    public static void RaiseBallHitNet(Volleyball b) => BallHitNet?.Invoke(b);
    public static void RaiseRallyReset() => RallyReset?.Invoke();
    public static void RaiseRoundOver(bool won, int kills, int attempts) => RoundOver?.Invoke(won, kills, attempts);

    // Domain reload is off in the Editor, so subscribers from the last Play session would otherwise stay attached.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ClearSubscribers()
    {
        BallPassed = null;
        BallSet = null;
        BallHit = null;
        BallLanded = null;
        BallHitNet = null;
        RallyReset = null;
        RoundOver = null;
    }
}
