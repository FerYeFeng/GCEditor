using System;
using System.Collections.Generic;
using UnityEngine;

namespace GCEditor.Native
{
    // gcst.exe 0x6ED930 samples by world distance, carrying the remainder over corners.
    static class WindowsSustainPath
    {
        internal struct Sample
        {
            public Vector3 Position;
            public float Time;
        }

        internal static void Resample(Chart.TrackPoint[] track, Vector3[] points,
            float start, float end, float step, List<Sample> samples)
        {
            samples.Clear();
            if (step <= 0 || end <= start) return;
            float remaining = 0;
            for (int i = 0; i + 1 < track.Length; i++)
            {
                float t0 = track[i].Milliseconds, t1 = track[i + 1].Milliseconds;
                if (t1 <= start) continue;
                if (t0 >= end) break;
                if (t1 <= t0) continue;
                float from = Math.Max(start, t0), to = Math.Min(end, t1);
                Vector3 a = Vector3.LerpUnclamped(points[i], points[i + 1], (from - t0) / (t1 - t0));
                Vector3 b = Vector3.LerpUnclamped(points[i], points[i + 1], (to - t0) / (t1 - t0));
                Vector3 delta = b - a;
                float length = delta.magnitude;
                if (remaining >= length) { remaining -= length; continue; }
                float inverse = 1 / length, distance = remaining;
                do
                {
                    float blend = inverse * distance;
                    samples.Add(new Sample { Position = a + delta * blend, Time = from + (to - from) * blend });
                    remaining = step - (length - distance);
                    distance += step;
                } while (length > distance);
            }
        }

        // gcst.exe 0x6EEC78: yaw-aligned radial vector, then rotation about the tangent.
        internal static Vector3 StrandPoint(Vector3 point, Vector3 tangent, int index, int strand)
        {
            Vector3 direction = tangent.normalized;
            float horizontal = Mathf.Sqrt(direction.x * direction.x + direction.z * direction.z);
            Vector3 radial = horizontal == 0 ? Vector3.right :
                new Vector3(-direction.z / horizontal, 0, direction.x / horizontal);
            radial *= strand == 0 ? .2f : -.2f;
            return point + Quaternion.AngleAxis(-index * 45f, direction) * radial;
        }

        internal static int Segment(List<Sample> samples, double seconds, out Vector3 tangent)
        {
            tangent = Vector3.zero;
            if (samples == null || samples.Count < 2) return 0;
            int first = 0, last = samples.Count;
            while (first < last)
            {
                int middle = first + (last - first) / 2;
                if (samples[middle].Time <= seconds * 1000) first = middle + 1;
                else last = middle;
            }
            int segment = Mathf.Clamp(first - 1, 0, samples.Count - 2);
            tangent = samples[segment + 1].Position - samples[segment].Position;
            return segment;
        }
    }
}
