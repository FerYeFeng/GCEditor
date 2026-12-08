using UnityEngine;

namespace GCEditor.Native
{
    // gcst.exe 0x6FEC28 radius and 0x6D2930's 24-segment line strip.
    static class WindowsApproachCircle
    {
        public static Mesh CreateMesh()
        {
            var mesh = new Mesh { name = "Native approach circle" };
            var vertices = new Vector3[25];
            var colors = new Color32[25];
            var indices = new int[48];
            float angle = 0;
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i] = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                colors[i] = new Color32(255, 255, 255, 128);
                angle += .2617993950843811f;
                if (i == 24) continue;
                indices[i * 2] = i;
                indices[i * 2 + 1] = i + 1;
            }
            mesh.vertices = vertices;
            mesh.colors32 = colors;
            mesh.SetIndices(indices, MeshTopology.Lines, 0);
            return mesh;
        }

        public static float Radius(float start, float end, float current)
        {
            float amount = .5f / (end - start) * (end - current);
            amount = Mathf.Min(amount, 1);
            // 0x6FECE9 loads 0x7D6000 (0.2), not the nearby 0.5 constant.
            return amount > 0 ? amount * .5f + .2f : 0;
        }
    }
}
