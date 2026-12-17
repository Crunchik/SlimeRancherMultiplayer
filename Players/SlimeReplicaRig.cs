using UnityEngine;

namespace SlimeRancherMultiplayer
{
    internal sealed class SlimeReplicaRig
    {
        private readonly Transform model;
        private readonly SlimeAppearanceApplicator appearance;
        private readonly Transform[] bones = new Transform[EntityFrame.RigBoneCount];
        private readonly Vector3 restModelScale;
        private readonly Vector3[] restPos = new Vector3[EntityFrame.RigBoneCount];
        private readonly Quaternion[] restRot = new Quaternion[EntityFrame.RigBoneCount];
        private readonly Vector3[] restScale = new Vector3[EntityFrame.RigBoneCount];
        private byte[] pose;
        private bool first, dirty;

        internal bool HasPose { get { return pose != null; } }

        internal SlimeReplicaRig(Transform model, SlimeAppearanceApplicator appearance)
        {
            this.model = model;
            this.appearance = appearance;
            restModelScale = model.localScale;
            foreach (var mapping in appearance.Bones)
            {
                int index = (int)mapping.Bone - 1;
                if (index >= 0 && index < bones.Length && mapping.BoneObject != null &&
                    mapping.BoneObject.transform != model)
                {
                    var t = mapping.BoneObject.transform;
                    bones[index] = t;
                    restPos[index] = t.localPosition;
                    restRot[index] = t.localRotation;
                    restScale[index] = t.localScale;
                }
            }
        }

        internal static byte[] Capture(Transform actor, SlimeAppearanceApplicator appearance)
        {
            if (appearance.Bones == null || appearance.Bones.Length == 0) return null;
            var bytes = new byte[EntityFrame.RigPoseSize];
            WriteScale(bytes, 0, actor.lossyScale);
            foreach (var mapping in appearance.Bones)
            {
                int index = (int)mapping.Bone - 1;
                if (index < 0 || index >= EntityFrame.RigBoneCount || mapping.BoneObject == null ||
                    mapping.BoneObject.transform == actor) continue;
                var bone = mapping.BoneObject.transform;
                int at = 3 + index * 9;
                Vector3 p = bone.localPosition;
                Vector3 angles = bone.localEulerAngles;
                bytes[at] = Position(p.x);
                bytes[at + 1] = Position(p.y);
                bytes[at + 2] = Position(p.z);
                bytes[at + 3] = Angle(angles.x);
                bytes[at + 4] = Angle(angles.y);
                bytes[at + 5] = Angle(angles.z);
                WriteScale(bytes, at + 6, bone.localScale);
            }
            return bytes;
        }

        internal void SetPose(byte[] value)
        {
            if (value == null || value.Length != EntityFrame.RigPoseSize)
            {
                pose = null;
                return;
            }
            first = pose == null;
            pose = value;
            dirty = true;
        }

        internal void Render(float dt)
        {
            if (pose == null)
            {
                if (!dirty) return;
                dirty = false;
                model.localScale = restModelScale;
                for (int i = 0; i < bones.Length; i++)
                {
                    var bone = bones[i];
                    if (bone == null) continue;
                    bone.localPosition = restPos[i];
                    bone.localRotation = restRot[i];
                    bone.localScale = restScale[i];
                }
                return;
            }
            float blend = first || dt <= 0f ? 1f : 1f - Mathf.Exp(-21f * dt);
            first = false;
            model.parent.localScale = Vector3.one;
            model.parent.localPosition = Vector3.zero;
            model.parent.localRotation = Quaternion.identity;
            model.localScale = Vector3.Lerp(model.localScale, ReadScale(pose, 0), blend);
            for (int i = 0; i < bones.Length; i++)
            {
                var bone = bones[i];
                int at = 3 + i * 9;
                if (bone == null || pose[at + 6] == 0) continue;
                bone.localPosition = Vector3.Lerp(bone.localPosition, new Vector3(
                    ReadPosition(pose[at]), ReadPosition(pose[at + 1]), ReadPosition(pose[at + 2])), blend);
                bone.localRotation = Quaternion.Slerp(bone.localRotation, Quaternion.Euler(
                    pose[at + 3] * (360f / 256f), pose[at + 4] * (360f / 256f),
                    pose[at + 5] * (360f / 256f)), blend);
                bone.localScale = Vector3.Lerp(bone.localScale, ReadScale(pose, at + 6), blend);
            }
        }

        internal bool SetExpression(byte code)
        {
            var expression = (SlimeFace.SlimeExpression)code;
            if (appearance == null || appearance.SlimeExpression == expression) return false;
            var face = appearance.Appearance == null ? null : appearance.Appearance.Face;
            if (face == null || face.ExpressionFaces == null) return false;
            foreach (var candidate in face.ExpressionFaces)
            {
                if (candidate.SlimeExpression != expression) continue;
                appearance.SetExpression(expression);
                return true;
            }
            return false;
        }

        private static byte Position(float value)
        {
            return (byte)(Mathf.Clamp(Mathf.RoundToInt(value * 64f), -127, 127) + 128);
        }

        private static float ReadPosition(byte value) { return (value - 128) / 64f; }
        private static byte Angle(float value) { return (byte)(Mathf.RoundToInt(value * (256f / 360f)) & 255); }

        private static void WriteScale(byte[] output, int at, Vector3 scale)
        {
            output[at] = QuantizeScale(scale.x);
            output[at + 1] = QuantizeScale(scale.y);
            output[at + 2] = QuantizeScale(scale.z);
        }

        private static byte QuantizeScale(float value)
        {
            return (byte)Mathf.Clamp(Mathf.RoundToInt(value * 48f), 1, 255);
        }

        private static Vector3 ReadScale(byte[] data, int at)
        {
            return new Vector3(data[at], data[at + 1], data[at + 2]) / 48f;
        }
    }
}
