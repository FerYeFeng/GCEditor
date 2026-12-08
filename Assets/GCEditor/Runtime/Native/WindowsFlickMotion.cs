using System;
using UnityEngine;

namespace GCEditor.Native
{
    // Keep preview timing and particle motion aligned with the gameplay renderer.
    internal static class WindowsFlickMotion
    {
        internal static double FlickDuration(float beatMilliseconds) =>
            Math.Max(.001, beatMilliseconds / 4000.0);

        internal static double AnimationFrame(double elapsed) =>
            Math.Floor(elapsed * 60 + 1e-9);

        internal static int SustainInterval(byte type) =>
            type == 3 || type == 4 || type == 15 ? 4 : type == 5 ? 3 : 0;

        internal readonly struct SustainParticle
        {
            public readonly Vector3 Offset, Displacement;
            public readonly float Speed, Size;
            public SustainParticle(Vector3 offset, Vector3 displacement, float speed = 1, float size = 1)
            { Offset = offset; Displacement = displacement; Speed = speed; Size = size; }
        }

        internal static SustainParticle SustainMotion(Chart.Event note, Vector3 tangent,
            int segment, int frame, int side = 0)
        {
            Vector3 direction = tangent.sqrMagnitude > 0 ? tangent.normalized : Vector3.forward;
            if (note.Type == 4)
            {
                Vector3 radial = WindowsSustainPath.StrandPoint(Vector3.zero, direction, segment, 0) * 20;
                return new SustainParticle(Vector3.zero, radial - direction * 4);
            }
            if (note.Type != 5)
                return new SustainParticle(Vector3.zero, -direction * 4);
            uint seed = unchecked((uint)note.RecordOffset * 1664525u +
                (uint)frame * 1013904223u + (uint)side * 747796405u);
            float speed = (75 + Next(ref seed, 50)) / 100f;
            float lateral = (200 + Next(ref seed, 500)) / 1000f * (side == 0 ? 1 : -1);
            float depth = (Next(ref seed, 800) - 400) / 1000f;
            float size = (75 + Next(ref seed, 50)) / 100f;
            Vector3 right = WindowsSustainPath.StrandPoint(Vector3.zero, direction, 0, 0) * 5;
            return new SustainParticle(right * lateral + direction * depth, -direction, speed, size);
        }

        static int Next(ref uint seed, int maximum)
        {
            seed = unchecked(seed * 1664525u + 1013904223u);
            return (int)((seed >> 1) % (uint)maximum);
        }

        internal static Vector3 HitDisplacement(Chart.Event note, Camera camera, Vector3 tangent)
        {
            if (!camera || note.Resource20 <= 0 || note.Resource20 > 2) return Vector3.zero;
            Vector3 direction = tangent.normalized;
            if (note.Resource20 == 2)
                return Vector3.Cross(direction, camera.transform.forward).normalized;
            uint seed = unchecked((uint)note.RecordOffset * 1664525u + (uint)note.Milliseconds + 1013904223u);
            return Quaternion.AngleAxis(45 + seed % 270, camera.transform.forward) * -direction;
        }

        internal static Vector3 Pixels(float yaw, double elapsed, double duration)
        {
            float progress = duration > 0 ? Mathf.Clamp01((float)(elapsed / duration)) : 1;
            float angle = yaw * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(angle), Mathf.Cos(angle), 0) * (128 * progress);
        }

        internal static Color32 EffectColor(Chart.Event note)
        {
            uint rgba = unchecked((uint)note.ParameterB);
            return new Color32((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba);
        }
    }
}
