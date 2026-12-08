using UnityEngine;

namespace GCEditor.Native
{
    static class WindowsNoteDirection
    {
        // 0x6EF8AB..0x6EFCCD retains the projected depth for the hit-motion pitch.
        internal static Vector2 HitAngles(Vector3 anchor, Vector3 origin,
            Vector3 eye, Vector3 target, Vector3 up, float perspective)
        {
            Vector3 forward = (target - eye).normalized;
            Vector3 right = Vector3.Cross(up, forward).normalized;
            Vector3 vertical = Vector3.Cross(forward, right);
            float weight = Mathf.Clamp01(perspective);
            weight = weight * weight * weight;
            float distance = Vector3.Distance(eye, target);
            float cotangent = 1 / Mathf.Tan(37.5f * Mathf.Deg2Rad);
            float scale = Mathf.Lerp(cotangent / Mathf.Max(distance, .000001f), cotangent, weight);
            Vector3 ProjectPoint(Vector3 point)
            {
                Vector3 relative = point - eye;
                float depth = Vector3.Dot(relative, forward);
                float w = Mathf.Abs(1 - weight + weight * depth);
                w = Mathf.Max(w, .000001f);
                float z = (depth * (1 + 1000 * weight) - (1 + 1999 * weight)) / 999;
                return new Vector3(Vector3.Dot(relative, right) * scale * 640,
                    Vector3.Dot(relative, vertical) * scale * 640, z) / w;
            }
            Vector3 delta = ProjectPoint(anchor) - ProjectPoint(origin);
            float horizontal = new Vector2(delta.x, delta.y).magnitude;
            return new Vector2(Mathf.Atan2(delta.x, delta.y) * Mathf.Rad2Deg,
                Mathf.Atan2(delta.z, horizontal) * Mathf.Rad2Deg);
        }

        // 0x6EF892 projects anchor/origin with the camera at the note time.
        // The CPU portrait projection and its 360/640 pixel factors cancel
        // the aspect ratio, so resizing must not change the required input.
        internal static Vector2 Project(Vector3 anchor, Vector3 origin,
            Vector3 eye, Vector3 target, Vector3 up, float perspective)
        {
            Vector3 forward = (target - eye).normalized;
            Vector3 right = Vector3.Cross(up, forward).normalized;
            Vector3 vertical = Vector3.Cross(forward, right);
            float weight = Mathf.Clamp01(perspective);
            weight = weight * weight * weight;
            Vector2 ProjectPoint(Vector3 point)
            {
                Vector3 relative = point - eye;
                float w = Mathf.Abs(1 - weight + weight * Vector3.Dot(relative, forward));
                if (w < .000001f) w = .000001f;
                return new Vector2(Vector3.Dot(relative, right), Vector3.Dot(relative, vertical)) / w;
            }
            Vector2 delta = ProjectPoint(anchor) - ProjectPoint(origin);
            return delta.sqrMagnitude > .000000000001f ? delta.normalized : Vector2.up;
        }

        // 0x6FE480 rotates the native camera up around eye-minus-target.
        // Reflecting world Z reverses the axis-angle rotation.
        internal static Vector3 SlideOffset(Vector3 up, Vector3 eyeMinusTarget, float yaw)
            => Quaternion.AngleAxis(-yaw, eyeMinusTarget.normalized) * up.normalized * 2.75f;
    }
}
