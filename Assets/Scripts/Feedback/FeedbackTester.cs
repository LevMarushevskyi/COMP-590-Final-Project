using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// This is only for testing, here is all you need to know.
/// 1 = set, 2 = soft hit, 3 = hard hit, 4 = landing, 5 = net, K = kill, M = miss, 0 = reset score.
/// </summary>
public class FeedbackTester : MonoBehaviour
{
    void Update()
    {
        var kb = Keyboard.current;
        var fb = RallyFeedback.Instance;
        if (kb == null || fb == null) return;

        if (kb.digit1Key.wasPressedThisFrame) fb.PlaySet();
        if (kb.digit2Key.wasPressedThisFrame) fb.PlayContact(3f);
        if (kb.digit3Key.wasPressedThisFrame) fb.PlayContact(14f);
        if (kb.digit4Key.wasPressedThisFrame) fb.PlayLanding();
        if (kb.digit5Key.wasPressedThisFrame) fb.PlayNet();
        if (kb.kKey.wasPressedThisFrame) fb.AddKill();
        if (kb.mKey.wasPressedThisFrame) fb.AddMiss();
        if (kb.digit0Key.wasPressedThisFrame) fb.ResetScore();
    }
}
