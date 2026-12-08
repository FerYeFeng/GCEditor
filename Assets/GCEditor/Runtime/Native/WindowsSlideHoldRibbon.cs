using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GCEditor.Native
{
    // gcst.exe 0x700940: six strip vertices per clipped track segment.
    sealed class WindowsSlideHoldRibbon : IDisposable
    {
        readonly GameObject root;
        readonly Mesh mesh = new Mesh { name = "Native slide hold side band" };
        readonly MeshRenderer renderer;
        readonly List<Vector3> path = new List<Vector3>(), vertices = new List<Vector3>();
        readonly List<Color32> colors = new List<Color32>();
        readonly List<int> triangles = new List<int>();

        public WindowsSlideHoldRibbon(Transform parent, Material material)
        {
            root = new GameObject("Slide hold side band");
            root.transform.SetParent(parent, false);
            mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = 8;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        internal static Vector3 BandOffset(Vector3 right,Vector3 up,float directionDegrees,float size)
        {
            // The side band follows the visible arrow, independently of note motion.
            double angle=directionDegrees*Math.PI/180;
            return (right*(float)Math.Sin(angle)+up*(float)Math.Cos(angle))*(2.75f*size);
        }

        internal static void Build(Chart.TrackPoint[] track, Vector3[] positions, double start,
            double end, Vector3 offset, List<Vector3> path, List<Vector3> vertices)
        {
            WindowsScratchRibbon.BuildPath(track, positions, start, end, path);
            vertices.Clear();
            for (int i = 0; i + 1 < path.Count; i++)
            {
                Vector3 a = path[i], b = path[i + 1];
                vertices.Add(a);
                vertices.Add(a);
                vertices.Add(a + offset);
                vertices.Add(b);
                vertices.Add(b + offset);
                vertices.Add(b + offset);
            }
        }

        public void Update(Chart.TrackPoint[] track, Vector3[] positions, Vector3 offset,
            double start, double end, float phase, Color32 tint, bool visible)
        {
            renderer.enabled = visible;
            if (!visible) return;
            Build(track, positions, start, end, offset, path, vertices);
            byte opacity = tint.a;
            tint = StageColorBackground.ModulateHsv(tint, phase * .375f + .25f, 1);
            tint.a = opacity;
            colors.Clear();
            triangles.Clear();
            for (int i = 0; i < vertices.Count; i++) colors.Add(tint);
            for (int i = 0; i + 5 < vertices.Count; i += 6)
            {
                triangles.Add(i + 1); triangles.Add(i + 2); triangles.Add(i + 3);
                triangles.Add(i + 2); triangles.Add(i + 3); triangles.Add(i + 4);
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
