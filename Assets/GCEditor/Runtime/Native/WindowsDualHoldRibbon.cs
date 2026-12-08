using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GCEditor.Native
{
    // 0x6FFE10: two camera-facing rims, between half-widths 0.5 and 0.2.
    sealed class WindowsDualHoldRibbon : IDisposable
    {
        readonly GameObject root;
        readonly Mesh mesh = new Mesh { name = "Native dual hold ribbon" };
        readonly MeshRenderer renderer;
        readonly List<Vector3> outer = new List<Vector3>(), inner = new List<Vector3>(),
            vertices = new List<Vector3>();
        readonly List<Color32> colors = new List<Color32>();
        readonly List<int> triangles = new List<int>();

        public WindowsDualHoldRibbon(Transform parent, Material material)
        {
            root = new GameObject("Dual hold ribbon");
            root.transform.SetParent(parent, false);
            mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = 9;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        internal static void Build(Chart.TrackPoint[] track, Vector3[] points, Vector3 eye,
            float start, float end, List<Vector3> outer, List<Vector3> inner, List<Vector3> vertices, float size = 1)
        {
            WindowsHoldRibbon.Build(track, points, eye, start, end, size, outer);
            WindowsHoldRibbon.Build(track, points, eye, start, end, .4f * size, inner);
            vertices.Clear();
            if (outer.Count == 0) return;
            for (int i = 0; i < outer.Count; i += 2)
            {
                vertices.Add(outer[i]);
                vertices.Add(inner[i]);
            }
            vertices.Add(inner[inner.Count - 2]);
            vertices.Add(inner[1]);
            for (int i = 1; i < outer.Count; i += 2)
            {
                vertices.Add(inner[i]);
                vertices.Add(outer[i]);
            }
        }

        public void Update(Chart.TrackPoint[] track, Vector3[] points, Camera camera, double start,
            double end, float phase, Color32 tint, bool visible, float size = 1)
        {
            renderer.enabled = visible;
            if (!visible) return;
            Build(track, points, camera.transform.position, (float)(start * 1000),
                (float)(end * 1000), outer, inner, vertices, size);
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
