using UnityEngine;

public static class BallFlight
{
    public static Vector3 VelocityToHit(Vector3 start, Vector3 target, float t, Rigidbody body)
    {
        float damping = body != null ? body.linearDamping : 0f;
        return VelocityToHit(start, target, t, damping);
    }

    public static Vector3 VelocityToHit(Vector3 start, Vector3 target, float t, float damping)
        => VelocityToHit(start, target, t, damping, Physics.gravity);

    public static Vector3 VelocityToHit(Vector3 start, Vector3 target, float t, float damping, Vector3 gravity)
    {
        t = Mathf.Max(0.05f, t);
        Vector3 v = (target - start) / t - 0.5f * gravity * t;
        if (damping <= 0f) return v;

        for (int i = 0; i < 4; i++)
        {
            Vector3 end = Simulate(start, v, t, damping, gravity);
            v += (target - end) / t;
        }
        return v;
    }

    public static Vector3 Simulate(Vector3 start, Vector3 v, float t, float damping)
        => Simulate(start, v, t, damping, Physics.gravity);

    public static Vector3 Simulate(Vector3 start, Vector3 v, float t, float damping, Vector3 gravity)
    {
        float dt = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
        int steps = Mathf.Max(1, Mathf.RoundToInt(t / dt));
        float keep = Mathf.Max(0f, 1f - damping * dt);
        Vector3 p = start;
        for (int i = 0; i < steps; i++)
        {
            v += gravity * dt;
            v *= keep;
            p += v * dt;
        }
        return p;
    }
}
