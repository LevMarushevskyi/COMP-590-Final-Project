using System.Linq;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

[RequireComponent(typeof(HandTracker))]
public class HandColliders : MonoBehaviour
{
    [Tooltip("Size of each hand, in meters.")]
    [SerializeField] float handRadius = 0.06f;
    [Tooltip("Seconds the hand stays non-solid after letting go of something.")]
    [SerializeField] float afterReleaseDelay = 0.4f;
    [Tooltip("Layers the hands can hit. Nothing selected = the \"Ball\" layer.")]
    [SerializeField] LayerMask hitLayers;

    class Hand
    {
        public Handedness side;
        public GameObject handGroup;
        public Rigidbody body;
        public Collider collider;
        public XRBaseInteractor[] interactors;
        public float solidAgainAt;
    }

    Hand[] hands;
    HandTracker tracker;

    void Start()
    {
        tracker = GetComponent<HandTracker>();
        var modality = GetComponentInChildren<XRInputModalityManager>(true);
        if (hitLayers.value == 0) hitLayers = LayerMask.GetMask("Ball");

        foreach (var ball in FindObjectsByType<Volleyball>(FindObjectsInactive.Include))
            if ((hitLayers.value & (1 << ball.gameObject.layer)) == 0)
                Debug.LogWarning($"[HandColliders] \"{ball.name}\" isn't on a Hit Layer, so hands can't hit it.", ball);

        hands = new[]
        {
            Make(Handedness.Left, modality != null ? modality.leftHand : null),
            Make(Handedness.Right, modality != null ? modality.rightHand : null),
        };
    }

    Hand Make(Handedness side, GameObject handGroup)
    {
        var go = new GameObject($"{side} Palm Collider");
        var body = go.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

        var sphere = go.AddComponent<SphereCollider>();
        sphere.enabled = false;
        sphere.radius = handRadius;
        sphere.excludeLayers = ~hitLayers;

        return new Hand
        {
            side = side,
            handGroup = handGroup,
            body = body,
            collider = sphere,
            interactors = handGroup != null ? handGroup.GetComponentsInChildren<XRBaseInteractor>(true) : System.Array.Empty<XRBaseInteractor>(),
        };
    }

    void FixedUpdate()
    {
        if (hands == null) return;
        foreach (var h in hands)
        {
            bool holding = h.interactors.Any(i => i != null && i.isActiveAndEnabled && i.hasSelection);
            if (holding) h.solidAgainAt = Time.time + afterReleaseDelay;

            if (holding || Time.time < h.solidAgainAt ||
                (h.handGroup != null && !h.handGroup.activeInHierarchy) ||
                !tracker.TryGetPalmPose(h.side, out var palm))
            {
                h.collider.enabled = false;
                continue;
            }

            if (!h.collider.enabled)
            {
                // Tracking can resume far from its last pose. Snap before making contact.
                h.body.position = palm.position;
                h.body.rotation = palm.rotation;
                h.collider.enabled = true;
            }
            else
            {
                h.body.MovePosition(palm.position);
                h.body.MoveRotation(palm.rotation);
            }
        }
    }

    void OnDisable()
    {
        if (hands == null) return;
        foreach (var h in hands)
            h.collider.enabled = false;
    }

    void OnDestroy()
    {
        if (hands == null) return;
        foreach (var h in hands)
            if (h.body != null) Destroy(h.body.gameObject);
    }
}
