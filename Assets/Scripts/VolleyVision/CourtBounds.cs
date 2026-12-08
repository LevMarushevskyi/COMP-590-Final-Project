using UnityEngine;

/// <summary>
/// The court rectangle and the net line, built from the boundary line renderers.
/// Assumes the court is axis-aligned: sidelines run along Z, end lines along X (true in Gym.unity).
/// A ball touching a line is in, so the rectangle uses the lines' outer edges.
/// </summary>
[DisallowMultipleComponent]
public class CourtBounds : MonoBehaviour
{
    public enum End { North, South }

    public static CourtBounds Instance { get; private set; }

    [Tooltip("Which end of the court the player attacks from. North = +Z, South = -Z.")]
    [SerializeField] End ourEnd = End.South;
    [Tooltip("Extra margin (m) counted as in, for contact-point noise.")]
    [SerializeField] float tolerance = 0.03f;

    [Header("Lines (empty = found by name under this object)")]
    [SerializeField] Renderer sideLineEast;
    [SerializeField] Renderer sideLineWest;
    [SerializeField] Renderer endLineNorth;
    [SerializeField] Renderer endLineSouth;
    [SerializeField] Renderer centerLine;

    public End OurEnd => ourEnd;
    public float MinX { get; private set; }
    public float MaxX { get; private set; }
    public float MinZ { get; private set; }
    public float MaxZ { get; private set; }
    public float NetZ { get; private set; }
    /// <summary>+1 if our side is +Z of the net, -1 if -Z.</summary>
    public float OurSign => ourEnd == End.North ? 1f : -1f;
    public bool IsBuilt { get; private set; }

    void Awake()
    {
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => Instance = null;

    void Start()
    {
        if (Build())
            Debug.Log($"[CourtBounds] X {MinX:F2}..{MaxX:F2} ({MaxX - MinX:F2} m), Z {MinZ:F2}..{MaxZ:F2} ({MaxZ - MinZ:F2} m), net Z {NetZ:F2}, ours = {ourEnd}");
    }

    bool Build()
    {
        if (sideLineEast == null) sideLineEast = FindLine("SideLine_East");
        if (sideLineWest == null) sideLineWest = FindLine("SideLine_West");
        if (endLineNorth == null) endLineNorth = FindLine("EndLine_North");
        if (endLineSouth == null) endLineSouth = FindLine("EndLine_South");
        if (centerLine == null) centerLine = FindLine("CenterLine");

        if (sideLineEast == null || sideLineWest == null || endLineNorth == null || endLineSouth == null || centerLine == null)
        {
            if (Application.isPlaying)
                Debug.LogError("[CourtBounds] Missing a boundary line. Expected SideLine_East/West, EndLine_North/South, CenterLine under this object.", this);
            IsBuilt = false;
            return false;
        }

        // Outer edges, so a ball on the line counts as in.
        MinX = Mathf.Min(sideLineWest.bounds.min.x, sideLineEast.bounds.min.x);
        MaxX = Mathf.Max(sideLineWest.bounds.max.x, sideLineEast.bounds.max.x);
        MinZ = Mathf.Min(endLineSouth.bounds.min.z, endLineNorth.bounds.min.z);
        MaxZ = Mathf.Max(endLineSouth.bounds.max.z, endLineNorth.bounds.max.z);
        NetZ = centerLine.bounds.center.z;
        IsBuilt = true;
        return true;
    }

    Renderer FindLine(string lineName)
    {
        foreach (var r in GetComponentsInChildren<Renderer>(true))
            if (r.name == lineName) return r;
        return null;
    }

    public CourtSide SideOf(Vector3 p)
    {
        if (!IsBuilt) Build();
        bool onPlusZ = p.z >= NetZ;
        return onPlusZ == (ourEnd == End.North) ? CourtSide.Ours : CourtSide.Theirs;
    }

    public bool IsIn(Vector3 p)
    {
        if (!IsBuilt) Build();
        return p.x >= MinX - tolerance && p.x <= MaxX + tolerance
            && p.z >= MinZ - tolerance && p.z <= MaxZ + tolerance;
    }

    /// <summary>Distance (m) from the net plane, positive on our side, negative on theirs.</summary>
    public float DistanceFromNetOnOurSide(Vector3 p)
    {
        if (!IsBuilt) Build();
        return (p.z - NetZ) * OurSign;
    }

    void OnDrawGizmos()
    {
        if (!Build()) return;
        float y = transform.position.y + 0.05f;
        float ourZ = ourEnd == End.North ? MaxZ : MinZ;

        // Our half green, theirs red.
        Gizmos.color = new Color(0.2f, 1f, 0.3f, 0.9f);
        DrawRect(MinX, MaxX, Mathf.Min(ourZ, NetZ), Mathf.Max(ourZ, NetZ), y);
        float theirZ = ourEnd == End.North ? MinZ : MaxZ;
        Gizmos.color = new Color(1f, 0.3f, 0.2f, 0.9f);
        DrawRect(MinX, MaxX, Mathf.Min(theirZ, NetZ), Mathf.Max(theirZ, NetZ), y);

        Gizmos.color = Color.white;
        Gizmos.DrawLine(new Vector3(MinX - 0.5f, y, NetZ), new Vector3(MaxX + 0.5f, y, NetZ));
    }

    static void DrawRect(float x0, float x1, float z0, float z1, float y)
    {
        var a = new Vector3(x0, y, z0);
        var b = new Vector3(x1, y, z0);
        var c = new Vector3(x1, y, z1);
        var d = new Vector3(x0, y, z1);
        Gizmos.DrawLine(a, b);
        Gizmos.DrawLine(b, c);
        Gizmos.DrawLine(c, d);
        Gizmos.DrawLine(d, a);
    }
}
