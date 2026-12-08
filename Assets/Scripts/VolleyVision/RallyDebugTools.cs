using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Editor test helper. Logs every RallyEvents event and drops test balls with the keyboard:
/// 6 = deep in (their side), 7 = on their sideline, 8 = past their end line, 9 = our side, 0 = into their back wall.
/// L = fire one serve from the BallLauncher.
/// </summary>
public class RallyDebugTools : MonoBehaviour
{
    [Tooltip("Ball used for test drops. Empty = Volleyball.prefab must be assigned, or the first Volleyball in the scene is borrowed.")]
    [SerializeField] GameObject ballPrefab;
    [Tooltip("Height above the court the test ball is dropped from (m).")]
    [SerializeField] float dropHeight = 1.5f;
    [Tooltip("Log every RallyEvents event to the Console.")]
    [SerializeField] bool logEvents = true;

    Volleyball testBall;

    void OnEnable()
    {
        RallyEvents.BallPassed += OnPassed;
        RallyEvents.BallSet += OnSet;
        RallyEvents.BallHit += OnHit;
        RallyEvents.BallLanded += OnLanded;
        RallyEvents.BallHitNet += OnNet;
        RallyEvents.RallyReset += OnReset;
        RallyEvents.RoundOver += OnRoundOver;
    }

    void OnDisable()
    {
        RallyEvents.BallPassed -= OnPassed;
        RallyEvents.BallSet -= OnSet;
        RallyEvents.BallHit -= OnHit;
        RallyEvents.BallLanded -= OnLanded;
        RallyEvents.BallHitNet -= OnNet;
        RallyEvents.RallyReset -= OnReset;
        RallyEvents.RoundOver -= OnRoundOver;
    }

    void OnPassed(Volleyball b) { if (logEvents) Debug.Log($"[RallyDebug] BallPassed {b.name}"); }
    void OnSet(Volleyball b) { if (logEvents) Debug.Log($"[RallyDebug] BallSet {b.name}"); }
    void OnHit(Volleyball b, Vector3 v) { if (logEvents) Debug.Log($"[RallyDebug] BallHit {b.name} v={v:F1} ({v.magnitude:F1} m/s)"); }
    void OnLanded(Vector3 p, CourtSide s, bool inBounds) { if (logEvents) Debug.Log($"[RallyDebug] BallLanded {p:F2} side={s} {(inBounds ? "IN" : "OUT")}"); }
    void OnNet(Volleyball b) { if (logEvents) Debug.Log($"[RallyDebug] BallHitNet {b.name}"); }
    void OnReset() { if (logEvents) Debug.Log("[RallyDebug] RallyReset"); }
    void OnRoundOver(bool won, int kills, int attempts) { if (logEvents) Debug.Log($"[RallyDebug] RoundOver won={won} {kills}/{attempts}"); }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb == null) return;

        if (kb.digit6Key.wasPressedThisFrame) DropTest("deep in", Spot(0.3f, 0.8f), Vector3.zero);
        if (kb.digit7Key.wasPressedThisFrame) DropTest("on sideline", OnSideline(), Vector3.zero);
        if (kb.digit8Key.wasPressedThisFrame) DropTest("past end line", PastEndLine(), Vector3.zero);
        if (kb.digit9Key.wasPressedThisFrame) DropTest("our side", Spot(0f, -0.4f), Vector3.zero);
        if (kb.digit0Key.wasPressedThisFrame) WallTest();
        if (kb.lKey.wasPressedThisFrame) FireServe();
    }

    void FireServe()
    {
        var launcher = FindAnyObjectByType<BallLauncher>();
        if (launcher == null) { Debug.LogWarning("[RallyDebug] No active BallLauncher in the scene."); return; }
        launcher.FireOnce();
        Debug.Log("[RallyDebug] FireOnce");
    }

    CourtBounds Court
    {
        get
        {
            var c = CourtBounds.Instance;
            if (c == null) Debug.LogWarning("[RallyDebug] No CourtBounds in the scene.");
            return c;
        }
    }

    float CourtY => Court != null ? Court.transform.position.y : 0f;

    /// <summary>x01: -1..1 across the court. depth: 0 = net, 1 = their end line, negative = our side.</summary>
    Vector3 Spot(float x01, float depth)
    {
        var c = Court;
        if (c == null) return Vector3.up * dropHeight;
        float midX = (c.MinX + c.MaxX) * 0.5f, halfW = (c.MaxX - c.MinX) * 0.5f;
        float theirEnd = c.OurSign > 0 ? c.MinZ : c.MaxZ;
        float z = Mathf.LerpUnclamped(c.NetZ, theirEnd, depth);
        return new Vector3(midX + x01 * halfW, CourtY + dropHeight, z);
    }

    // Ball centre 2 cm inside the outer edge of the east sideline, so its bottom touches the line.
    Vector3 OnSideline()
    {
        var p = Spot(0f, 0.5f);
        if (Court != null) p.x = Court.MaxX - 0.02f;
        return p;
    }

    Vector3 PastEndLine()
    {
        // Off to the side: the serve machine sits behind the middle of their end line.
        var p = Spot(-0.6f, 1f);
        if (Court != null) p.z -= Court.OurSign * 0.5f; // 0.5 m beyond their end line
        return p;
    }

    void WallTest()
    {
        var c = Court;
        if (c == null) return;
        var p = Spot(0f, 1f);
        p.y = CourtY + 2.5f;
        Vector3 v = new Vector3(0f, 1f, -c.OurSign * 12f); // straight at their back wall
        DropTest("into wall", p, v);
    }

    void DropTest(string label, Vector3 position, Vector3 velocity)
    {
        var ball = GetTestBall();
        if (ball == null) return;

        // Re-enable so BallContactReporter resets its landed flag.
        ball.gameObject.SetActive(false);
        ball.transform.SetPositionAndRotation(position, Quaternion.identity);
        ball.gameObject.SetActive(true);

        var body = ball.Body;
        body.isKinematic = false;
        body.position = position;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        body.linearVelocity = velocity;
        ball.MarkLaunched();

        Debug.Log($"[RallyDebug] Test drop '{label}' from {position:F2}");
    }

    Volleyball GetTestBall()
    {
        if (testBall != null) return testBall;
        if (ballPrefab != null)
        {
            var go = Instantiate(ballPrefab);
            go.name = "Debug Test Ball";
            testBall = go.GetComponent<Volleyball>();
        }
        if (testBall == null)
        {
            Debug.LogWarning("[RallyDebug] Assign Ball Prefab (Volleyball.prefab) on RallyDebugTools.");
            return null;
        }
        if (testBall.GetComponent<BallContactReporter>() == null)
            Debug.LogWarning("[RallyDebug] The test ball has no BallContactReporter. Run Tools > VolleyVision > Lev: Set Up Rules Scene.");
        return testBall;
    }
}
