using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
public class RallyResetter : MonoBehaviour
{
    [SerializeField] Transform startMark;
    [Tooltip("Also reset when the scene starts.")]
    [SerializeField] bool resetOnStart = true;

    public UnityEvent onReset = new UnityEvent();

    XROrigin origin;
    CharacterController body;

    void Awake()
    {
        origin = GetComponentInParent<XROrigin>();
        body = GetComponentInParent<CharacterController>();
    }

    void Start()
    {
        if (resetOnStart) Invoke(nameof(ResetToStart), 0.1f);
    }

    void Update()
    {
        if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame) ResetToStart();
    }

    public void ResetToStart()
    {
        if (origin == null || origin.Camera == null || startMark == null)
        {
            Debug.LogWarning("[RallyResetter] Needs an XR Origin with a camera and a Start Mark.", this);
            return;
        }

        if (SwingJump.Instance != null) SwingJump.Instance.CancelJump();
        float floorY = origin.transform.position.y;

        bool hadBody = body != null && body.enabled;
        if (hadBody) body.enabled = false;

        Vector3 facing = startMark.forward;
        facing.y = 0f;
        if (facing.sqrMagnitude > 1e-4f) origin.MatchOriginUpCameraForward(Vector3.up, facing.normalized);

        float headHeight = origin.Camera.transform.position.y - origin.transform.position.y;
        var target = new Vector3(startMark.position.x, startMark.position.y + headHeight, startMark.position.z);
        origin.MoveCameraToWorldLocation(target);

        var p = origin.transform.position;
        p.y = floorY;
        origin.transform.position = p;

        Physics.SyncTransforms();
        if (hadBody) body.enabled = true;
        onReset?.Invoke();
    }
}
