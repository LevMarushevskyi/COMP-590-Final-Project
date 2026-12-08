using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;

public class RackVolleyball : XRGrabInteractable
{
    [SerializeField] private Transform rackSpot;
    [SerializeField, Min(1f)] private float returnDelay = 6f;

    [SerializeField] private SphereCollider pickupZone;
    [SerializeField] private Renderer pickupOutline;

    private Rigidbody ball;
    private XRInputModalityManager modality;
    private float returnAt = float.PositiveInfinity;

    protected override void Awake()
    {
        base.Awake();
        ball = GetComponent<Rigidbody>();
        modality = FindAnyObjectByType<XRInputModalityManager>();
        if (rackSpot != null)
            ReturnToRack();
    }

    protected override void OnSelectEntering(SelectEnterEventArgs args)
    {
        returnAt = float.PositiveInfinity;
        ball.isKinematic = false;
        base.OnSelectEntering(args);
    }

    protected override void SetupRigidbodyGrab(Rigidbody body)
    {
        // XR may make the held ball kinematic, which requires a compatible CCD mode.
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        base.SetupRigidbodyGrab(body);
        if (!body.isKinematic)
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
    }

    protected override void SetupRigidbodyDrop(Rigidbody body)
    {
        base.SetupRigidbodyDrop(body);
        if (!body.isKinematic)
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
    }

    protected override void OnSelectExited(SelectExitEventArgs args)
    {
        base.OnSelectExited(args);
        if (!isSelected && rackSpot != null)
            returnAt = Time.time + returnDelay;
    }

    private void LateUpdate()
    {
        if (pickupOutline == null || pickupZone == null) return;
        pickupOutline.enabled = !isSelected && HasHandInPickupRange();
    }

    private bool HasHandInPickupRange()
    {
        if (modality == null) return false;
        foreach (var hover in interactorsHovering)
        {
            if (hover is not NearFarInteractor hand || hand.hasSelection ||
                hand.nearInteractionCaster is not SphereInteractionCaster caster)
                continue;

            var group = hand.handedness == InteractorHandedness.Left ? modality.leftHand : modality.rightHand;
            if (group == null || !hand.transform.IsChildOf(group.transform)) continue;

            var origin = caster.effectiveCastOrigin.position;
            var reach = caster.castRadius * caster.transform.lossyScale.x;
            if ((pickupZone.ClosestPoint(origin) - origin).sqrMagnitude <= reach * reach)
                return true;
        }
        return false;
    }

    protected override void OnDisable()
    {
        if (pickupOutline != null) pickupOutline.enabled = false;
        base.OnDisable();
    }

    private void FixedUpdate()
    {
        if (Time.time >= returnAt)
            ReturnToRack();
    }

    private void ReturnToRack()
    {
        returnAt = float.PositiveInfinity;
        if (!ball.isKinematic)
        {
            ball.linearVelocity = Vector3.zero;
            ball.angularVelocity = Vector3.zero;
        }
        ball.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        ball.isKinematic = true;
        ball.position = rackSpot.position;
        ball.rotation = rackSpot.rotation;
    }
}
