using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Hands;

[DisallowMultipleComponent]
public class HandTracker : MonoBehaviour
{
    readonly List<XRHandSubsystem> subsystems = new();
    XRHandSubsystem subsystem;
    XROrigin origin;
    int lastSearchFrame = -1;

    void Awake() => origin = GetComponentInParent<XROrigin>();

    /// <summary>Returns a tracked palm pose in world space, including XR rig locomotion.</summary>
    public bool TryGetPalmPose(Handedness side, out Pose pose)
    {
        pose = default;
        if (!isActiveAndEnabled || origin == null || origin.CameraFloorOffsetObject == null)
            return false;
        if (side != Handedness.Left && side != Handedness.Right)
            return false;

        if (subsystem == null || !subsystem.running)
        {
            if (lastSearchFrame == Time.frameCount)
                return false;
            lastSearchFrame = Time.frameCount;
            SubsystemManager.GetSubsystems(subsystems);
            subsystem = subsystems.Find(candidate => candidate.running);
            if (subsystem == null)
                return false;
        }

        var hand = side == Handedness.Left ? subsystem.leftHand : subsystem.rightHand;
        if (!hand.isTracked || !hand.GetJoint(XRHandJointID.Palm).TryGetPose(out var localPose))
            return false;

        var trackingSpace = origin.CameraFloorOffsetObject.transform;
        pose = new Pose(trackingSpace.TransformPoint(localPose.position), trackingSpace.rotation * localPose.rotation);
        return true;
    }
}
