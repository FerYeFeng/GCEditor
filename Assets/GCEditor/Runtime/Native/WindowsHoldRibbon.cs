using System;
using System.Collections.Generic;
using UnityEngine;

namespace GCEditor.Native
{
    // gcst.exe 0x700C40: camera-facing triangle strip, with bisected corner tangents.
    sealed class WindowsHoldRibbon : IDisposable
    {
        readonly Mesh mesh = new Mesh { name = "Native hold ribbon" };
        readonly GameObject root;
        readonly MeshRenderer renderer;
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<Color32> colors = new List<Color32>();
        readonly List<int> triangles = new List<int>();

        public WindowsHoldRibbon(Transform parent, Material material)
        {
            root = new GameObject("Hold ribbon");
            root.transform.SetParent(parent, false);
            mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = 9;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        public void Update(Chart.TrackPoint[] track, Vector3[] points, Camera camera,
            double start, double end, float phase, Color32 tint, bool visible, float size = 1)
        {
            renderer.enabled = visible;
            if (!visible) return;
            Build(track, points, camera.transform.position, (float)(start * 1000),
                (float)(end * 1000), HoldWidth(phase) * size, vertices);
            byte opacity = tint.a;
            tint = StageColorBackground.ModulateHsv(tint, phase * .375f + .25f, 1);
            tint.a = opacity;
            colors.Clear();
            triangles.Clear();
            for (int i = 0; i < vertices.Count; i++) colors.Add(tint);
            for (int i = 2; i < vertices.Count; i++)
            {
                triangles.Add(i - 2);
                triangles.Add((i & 1) == 0 ? i - 1 : i);
                triangles.Add((i & 1) == 0 ? i : i - 1);
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
        }

        internal static float HoldWidth(float phase) => phase * .1f + .25f;

        static int Segment(Chart.TrackPoint[] track, float time)
        {
            int first = 0, last = track.Length;
            int integerTime = Math.Max(0, (int)time);
            while (first < last)
            {
                int middle = first + (last - first) / 2;
                if (track[middle].Milliseconds <= integerTime) first = middle + 1;
                else last = middle;
            }
            return Mathf.Clamp(first - 1, 0, track.Length - 2);
        }

        static Vector3 At(Chart.TrackPoint[] track, Vector3[] points, int index, float time)
        {
            int duration = track[index + 1].Milliseconds - track[index].Milliseconds;
            float blend = duration == 0 ? 0 : (time - track[index].Milliseconds) / duration;
            return points[index] + (points[index + 1] - points[index]) * blend;
        }

        static Vector3 Normalize(Vector3 value)
        {
            float length = Mathf.Sqrt(value.x * value.x + value.y * value.y + value.z * value.z);
            return length == 0 ? value : value / length;
        }

        static void Pair(List<Vector3> vertices, Vector3 point, Vector3 tangent,
            Vector3 eye, float halfWidth)
        {
            // Reflecting the native Z axis reverses the cross product.
            Vector3 offset = -Normalize(Vector3.Cross(tangent, eye - point)) * halfWidth;
            vertices.Add(point + offset);
            vertices.Add(point - offset);
        }

        internal static void Build(Chart.TrackPoint[] track, Vector3[] points, Vector3 eye,
            float start, float end, float width, List<Vector3> vertices)
        {
            vertices.Clear();
            if (track.Length < 2 || end <= start) return;
            int first = Segment(track, start), last = Segment(track, end);
            if (first < last && end == track[last].Milliseconds) last--;
            if ((last - first) * 2 + 4 >= 8192) return;
            Vector3 previous = At(track, points, first, start);
            Pair(vertices, previous, points[first + 1] - previous, eye, width * .5f);
            for (int i = first + 1; i <= last; i++)
            {
                Vector3 point = points[i];
                Vector3 tangent = Normalize(point - previous) + Normalize(points[i + 1] - point);
                Pair(vertices, point, tangent, eye, width * .5f);
                previous = point;
            }
            Vector3 final = At(track, points, last, end);
            Pair(vertices, final, final - points[last], eye, width * .5f);
        }

        public void Dispose()
        {
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(root);
                UnityEngine.Object.Destroy(mesh);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }
    }
}
