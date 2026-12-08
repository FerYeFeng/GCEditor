using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GCEditor.Native
{
    // gcst.exe 0x7007D0 builds six triangle-strip vertices for each path segment.
    sealed class WindowsScratchRibbon : IDisposable
    {
        readonly Mesh mesh = new Mesh { name = "Native scratch ribbon" };
        readonly GameObject root;
        readonly MeshRenderer renderer;
        readonly List<Vector3> points = new List<Vector3>();
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<Color32> colors = new List<Color32>();
        readonly List<int> triangles = new List<int>();
        readonly List<WindowsSustainPath.Sample> samples = new List<WindowsSustainPath.Sample>();
        readonly Vector3[][] strands = { Array.Empty<Vector3>(), Array.Empty<Vector3>() };
        readonly WindowsScratchRibbon second;

        public WindowsScratchRibbon(Transform parent, Material material, bool paired = true)
        {
            root = new GameObject("Scratch ribbon");
            root.transform.SetParent(parent, false);
            mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = 9;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            if (paired) second = new WindowsScratchRibbon(parent, material, false);
        }

        public void Initialize(Chart.TrackPoint[] track, Vector3[] positions, double start, double end)
        {
            WindowsSustainPath.Resample(track, positions, (float)(start * 1000),
                (float)(end * 1000), .15f, samples);
            for (int strand = 0; strand < 2; strand++)
            {
                strands[strand] = new Vector3[samples.Count];
                for (int i = 0; i < samples.Count; i++)
                {
                    int a = Math.Min(i, samples.Count - 2);
                    Vector3 tangent = a < 0 ? Vector3.forward : samples[a + 1].Position - samples[a].Position;
                    strands[strand][i] = WindowsSustainPath.StrandPoint(samples[i].Position, tangent, i, strand);
                }
            }
        }

        public void Update(Vector3 reference, double start, double end, float phase, Color32 color, bool visible,
            float size = 1)
        {
            for (int strand = 0; strand < 2; strand++)
            {
                points.Clear();
                for (int i = 0; visible && i < samples.Count; i++)
                    if (samples[i].Time > start * 1000 && samples[i].Time <= end * 1000)
                        points.Add(samples[i].Position + (strands[strand][i] - samples[i].Position) * size);
                var tint = StageColorBackground.ModulateHsv(color,
                    (strand == 0 ? phase : 1 - phase) * .375f + .25f, 1);
                tint.a = color.a;
                (strand == 0 ? this : second).Draw(points, reference, tint, visible, size);
            }
        }

        void Draw(IList<Vector3> path, Vector3 reference, Color32 color, bool visible, float size)
        {
            renderer.enabled = visible;
            if (!visible)
            {
                mesh.Clear();
                return;
            }
            Build(path, reference, color, vertices, colors, triangles, size);
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
        }

        internal static void BuildPath(Chart.TrackPoint[] track, Vector3[] positions,
            double start, double end, List<Vector3> path)
        {
            path.Clear();
            if (track.Length < 2 || end <= start) return;
            path.Add(Sample(track, positions, start));
            for (int i = 0; i < track.Length; i++)
            {
                double time = track[i].Milliseconds / 1000.0;
                if (time > start && time < end) path.Add(positions[i]);
            }
            path.Add(Sample(track, positions, end));
        }

        static Vector3 Sample(Chart.TrackPoint[] track, Vector3[] positions, double seconds)
        {
            double time = seconds * 1000;
            if (time <= track[0].Milliseconds) return positions[0];
            int last = track.Length - 1;
            if (time >= track[last].Milliseconds) return positions[last];
            int first = 0;
            while (last - first > 1)
            {
                int middle = first + (last - first) / 2;
                if (track[middle].Milliseconds <= time) first = middle;
                else last = middle;
            }
            int span = track[last].Milliseconds - track[first].Milliseconds;
            float blend = span == 0 ? 0 :
                (float)((time - track[first].Milliseconds) / span);
            return Vector3.LerpUnclamped(positions[first], positions[last], blend);
        }

        internal static void Build(IList<Vector3> path, Vector3 reference, Color32 color,
            List<Vector3> vertices, List<Color32> colors, List<int> triangles, float size = 1)
        {
            vertices.Clear();
            colors.Clear();
            triangles.Clear();
            for (int i = 0; i + 1 < path.Count; i++)
            {
                Vector3 start = path[i], end = path[i + 1];
                Vector3 direction = end - start;
                float length = direction.magnitude;
                if (length == 0) continue;
                direction /= length;
                // The chart's native Z axis is reflected once for Unity.
                Vector3 offset = -Vector3.Cross(direction, reference) * (.0375f * size);
                int first = vertices.Count;
                vertices.Add(start + offset);
                vertices.Add(start + offset);
                vertices.Add(start - offset);
                vertices.Add(end + offset);
                vertices.Add(end - offset);
                vertices.Add(end - offset);
                for (int vertex = 0; vertex < 6; vertex++) colors.Add(color);
                triangles.Add(first + 1);
                triangles.Add(first + 2);
                triangles.Add(first + 3);
                triangles.Add(first + 2);
                triangles.Add(first + 3);
                triangles.Add(first + 4);
            }
        }

        public void Dispose()
        {
            second?.Dispose();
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
