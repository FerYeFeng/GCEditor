using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace GCEditor.Native
{
    internal static class NativeSpriteGeometry
    {
        internal const float OutlinePadding=1.16f;
        internal static Vector3 PaddedVertex(Vector3 vertex,Vector3 center)
            =>center+(vertex-center)*OutlinePadding;
        internal static Vector2 PaddedUv(Vector2 uv,Vector2 center)
            =>center+(uv-center)*OutlinePadding;
        internal static Vector4 FrameBounds(Rect rect,float width,float height)
            =>new Vector4((rect.xMin+.5f)/width,(rect.yMin+.5f)/height,
                (rect.xMax-.5f)/width,(rect.yMax-.5f)/height);
        internal static Vector4 EditorState(bool selected,bool hidden,bool unspawned)
            =>new Vector4(selected?1:0,hidden?1:0,unspawned?1:0,0);
    }

    // Sprite/context/nested-program branches of gcst.exe 0x6E92D0.
    sealed class WindowsProgramVisual : IDisposable
    {
        sealed class Layer
        {
            public WindowsEffectLayer Source;
            public MeshRenderer Renderer;
            public Mesh Mesh;
            public readonly Vector3[] Vertices = new Vector3[4];
            public readonly Vector3[] PaddedVertices = new Vector3[4];
            public readonly Vector2[] Uv = new Vector2[4];
            public readonly Color[] Colors = new Color[4];
            public readonly List<Vector4> FrameBounds=new List<Vector4>{Vector4.zero,Vector4.zero,Vector4.zero,Vector4.zero};
            public readonly List<Vector4> EditorState=new List<Vector4>{Vector4.zero,Vector4.zero,Vector4.zero,Vector4.zero};
            public NativeSpriteMaterials.Lease MaterialLease;
            public Sprite[] Sprites;
            public Sprite LastImage;
            public Color LastColor;
            public bool HasColor;
            public bool HasVertices;
            public WindowsProgramVisual Child;
            public readonly float[][] Values = new float[5][];

            public Layer(WindowsEffectLayer source)
            {
                Source = source;
                for (int i = 0; i < Values.Length; i++)
                    Values[i] = new float[i == 0 ? source.Type == 0 ? 1 :
                        source.Type == 5 ? 3 : 7 : i == 1 ? 3 : i == 2 ? 4 : i == 3 ? 2 : 1];
            }

            public bool Evaluate(float frame)
            {
                for (int i = 0; i < Values.Length; i++)
                {
                    Array.Clear(Values[i], 0, Values[i].Length);
                    if (i == 2 || i == 3)
                        for (int j = 0; j < Values[i].Length; j++) Values[i][j] = 1;
                }
                bool visible = true;
                for (int i = 0; i < Values.Length; i++)
                {
                    if (Source.Channels[i].Keys.Length == 0) continue;
                    bool started = Source.Channels[i].Evaluate(frame, Values[i]);
                    if (i == 0) visible = started;
                }
                return visible;
            }

            public Matrix4x4 Transform => Matrix4x4.Translate(
                new Vector3(Values[1][0], -Values[1][1], 0)) *
                Matrix4x4.Scale(new Vector3(Values[3][0], Values[3][1], 1)) *
                Matrix4x4.Rotate(Quaternion.AngleAxis(
                    -Mathf.Round(Values[4][0] * (65536f / 360f)) * (360f / 65536f), Vector3.forward));
            public Color Color => new Color(Values[2][1], Values[2][2],
                Values[2][3], Values[2][0]);
        }

        readonly WindowsEffectProgram program;
        readonly Layer[] layers;
        readonly GameObject root;
        readonly List<Mesh> meshes = new List<Mesh>();
        NativeSpriteMode materialMode=NativeSpriteMode.VertexState,
            additiveMode=NativeSpriteMode.Additive|NativeSpriteMode.VertexState;
        Dictionary<Sprite, Rect> visibleSpriteBounds;
        bool editorSelected,editorHidden,editorUnspawned;
        internal bool Compact;
        internal void SetEditorSelected(bool value)
        {
            if(value==editorSelected)return;
            editorSelected=value;
            UpdateEditorOutline();
        }
        internal void SetEditorHidden(bool value)
        {
            if(value==editorHidden)return;
            editorHidden=value;
            UpdateEditorOutline();
        }
        internal void SetEditorUnspawned(bool value)
        {
            if(value==editorUnspawned)return;
            editorUnspawned=value;
            UpdateEditorOutline();
        }
        void UpdateEditorOutline()
        {
            var state=NativeSpriteGeometry.EditorState(editorSelected,editorHidden,editorUnspawned);
            foreach(var layer in layers)
            {
                layer.Child?.SetEditorSelected(editorSelected);
                layer.Child?.SetEditorHidden(editorHidden);
                layer.Child?.SetEditorUnspawned(editorUnspawned);
                if(!layer.Mesh)continue;
                for(int i=0;i<4;i++)layer.EditorState[i]=state;
                layer.Mesh.SetUVs(2,layer.EditorState);
            }
        }

        public GameObject Root => root;
        public int DurationFrames => program.DurationFrames;

        internal bool TryVisibleBounds(out Bounds bounds)
        {
            bounds = default;
            bool found = false;
            foreach (var layer in layers)
            {
                if (layer.Child != null && layer.Child.Root.activeInHierarchy &&
                    layer.Child.TryVisibleBounds(out var child))
                {
                    if (!found) bounds = child;
                    else bounds.Encapsulate(child);
                    found = true;
                }
                if (!layer.Renderer || !layer.Renderer.enabled || layer.Colors[0].a <= 0) continue;
                var sprite = layer.Sprites[(int)layer.Values[0][0]];
                foreach (Vector2 vertex in sprite.vertices)
                {
                    Vector2 pixel = vertex * sprite.pixelsPerUnit + sprite.pivot;
                    float u = pixel.x / sprite.rect.width, v = pixel.y / sprite.rect.height;
                    Vector3 local = layer.Vertices[2] + (layer.Vertices[3] - layer.Vertices[2]) * u +
                        (layer.Vertices[0] - layer.Vertices[2]) * v;
                    Vector3 point = layer.Renderer.transform.TransformPoint(local);
                    if (!found) bounds = new Bounds(point, Vector3.zero);
                    else bounds.Encapsulate(point);
                    found = true;
                }
            }
            return found;
        }

        internal bool TryScreenRect(Camera camera, out Rect rect)
        {
            rect = default;
            if (!root || !root.activeInHierarchy) return false;
            bool found = false;
            foreach (var layer in layers)
            {
                if (layer.Child != null && layer.Child.TryScreenRect(camera, out Rect child))
                {
                    rect = found ? Rect.MinMaxRect(Mathf.Min(rect.xMin, child.xMin),
                        Mathf.Min(rect.yMin, child.yMin), Mathf.Max(rect.xMax, child.xMax),
                        Mathf.Max(rect.yMax, child.yMax)) : child;
                    found = true;
                }
                if (!layer.Renderer || !layer.Renderer.enabled || layer.Colors[0].a <= 0) continue;
                var sprite = layer.Sprites[(int)layer.Values[0][0]];
                if (visibleSpriteBounds == null) visibleSpriteBounds = new Dictionary<Sprite, Rect>();
                if (!visibleSpriteBounds.TryGetValue(sprite, out Rect uv))
                {
                    // Sprite.Create's tight mesh excludes the atlas frame's transparent padding.
                    Vector2 min = Vector2.one, max = Vector2.zero;
                    foreach (var vertex in sprite.vertices)
                    {
                        Vector2 pixel = vertex * sprite.pixelsPerUnit + sprite.pivot;
                        var normalized = new Vector2(pixel.x / sprite.rect.width, pixel.y / sprite.rect.height);
                        min = Vector2.Min(min, normalized);
                        max = Vector2.Max(max, normalized);
                    }
                    uv = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
                    visibleSpriteBounds.Add(sprite, uv);
                }
                for (int i = 0; i < 4; i++)
                {
                    float u = (i & 1) == 0 ? uv.xMin : uv.xMax;
                    float v = (i & 2) == 0 ? uv.yMin : uv.yMax;
                    Vector3 local = layer.Vertices[2] + (layer.Vertices[3] - layer.Vertices[2]) * u +
                        (layer.Vertices[0] - layer.Vertices[2]) * v;
                    Vector3 point = camera.WorldToScreenPoint(layer.Renderer.transform.TransformPoint(local));
                    if (point.z < camera.nearClipPlane || point.z > camera.farClipPlane ||
                        float.IsNaN(point.x) || float.IsNaN(point.y) ||
                        float.IsInfinity(point.x) || float.IsInfinity(point.y)) return false;
                    rect = found ? Rect.MinMaxRect(Mathf.Min(rect.xMin, point.x), Mathf.Min(rect.yMin, point.y),
                        Mathf.Max(rect.xMax, point.x), Mathf.Max(rect.yMax, point.y)) : new Rect(point.x, point.y, 0, 0);
                    found = true;
                }
            }
            return found && rect.width > 0 && rect.height > 0 && rect.Overlaps(camera.pixelRect);
        }
        internal bool HitTest(Ray ray,out float distance)
        {
            distance=float.MaxValue;
            if(!root||!root.activeInHierarchy)return false;
            foreach(var layer in layers)
            {
                if(layer.Child!=null&&layer.Child.HitTest(ray,out float child))distance=Math.Min(distance,child);
                if(!layer.Renderer||!layer.Renderer.enabled||layer.Colors[0].a<=0)continue;
                var sprite=layer.Sprites[(int)layer.Values[0][0]];
                var vertices=sprite.vertices;var triangles=sprite.triangles;
                Vector3 World(int index)
                {
                    Vector2 pixel=vertices[index]*sprite.pixelsPerUnit+sprite.pivot;
                    Vector3 p=layer.Vertices[2]+(layer.Vertices[3]-layer.Vertices[2])*(pixel.x/sprite.rect.width)+
                        (layer.Vertices[0]-layer.Vertices[2])*(pixel.y/sprite.rect.height);
                    return layer.Renderer.transform.TransformPoint(p);
                }
                for(int i=0;i<triangles.Length;i+=3)
                    if(ScenePicking.Triangle(ray.origin,ray.direction,World(triangles[i]),World(triangles[i+1]),
                        World(triangles[i+2]),out float hit))distance=Math.Min(distance,hit);
            }
            return distance<float.MaxValue;
        }

        public static WindowsProgramVisual Standalone(byte[] data, WindowsEffectCatalog catalog,
            Transform parent, int sortingOrder = 20)
            => new WindowsProgramVisual(null, catalog, 0, false, parent, 0, sortingOrder,
                new HashSet<int>(), WindowsEffectProgram.Parse(0,
                    new WindowsEffectRecord(data), false));

        public WindowsProgramVisual(WindowsEffectTables tables, WindowsEffectCatalog catalog,
            int programId, bool common, Transform parent, int textureOffset = 0,
            int sortingOrder = 40) : this(tables, catalog, programId, common, parent,
                textureOffset, sortingOrder, new HashSet<int>())
        {
        }

        WindowsProgramVisual(WindowsEffectTables tables, WindowsEffectCatalog catalog,
            int programId, bool common, Transform parent, int textureOffset,
            int sortingOrder, HashSet<int> ancestry, WindowsEffectProgram standalone = null)
        {
            if ((tables == null && standalone == null) || catalog == null)
                throw new ArgumentNullException("Native effect tables and texture catalog are required.");
            if (!ancestry.Add(programId))
                throw new InvalidDataException("Recursive effect program reference: " + programId);
            program = standalone ?? tables.ReadProgram(programId, common);
            Shader shader = Shader.Find("GrooveCoaster/Native Sprite");
            if (!shader) throw new InvalidDataException("Native sprite shader is not imported.");
            root = new GameObject("Native effect " + (common ? 0 : 1) + ":" + programId);
            if(parent)root.layer=parent.gameObject.layer;
            root.transform.SetParent(parent, false);
            layers = new Layer[program.Layers.Length];
            try
            {
                for (int i = 0; i < layers.Length; i++)
                {
                    var source = program.Layers[i];
                    var layer = layers[i] = new Layer(source);
                    if (source.Type == 0) continue;
                    if (source.Type == 5)
                    {
                        layer.Child = new WindowsProgramVisual(tables, catalog,
                            source.Reference, common, root.transform, textureOffset,
                            sortingOrder + i, ancestry);
                        continue;
                    }
                    if (source.Type != 2)
                        throw new NotSupportedException("Native effect layer type " + source.Type);
                    // 0x6E9C77 skips a negative source reference before indexing
                    // the offset texture table; it is not a dynamic binding.
                    if (source.Reference < 0) continue;
                    layer.Sprites = catalog.LoadFrames(source.Reference + textureOffset);
                    var node = new GameObject("Sprite layer " + i);
                    node.layer=root.layer;
                    node.transform.SetParent(root.transform, false);
                    layer.Mesh = new Mesh { name = "Native effect quad" };
                    meshes.Add(layer.Mesh);
                    layer.Mesh.MarkDynamic();
                    layer.Mesh.vertices = layer.Vertices;
                    layer.Mesh.SetUVs(1,layer.FrameBounds);
                    layer.Mesh.SetUVs(2,layer.EditorState);
                    layer.Mesh.triangles = new[] { 0, 1, 2, 2, 1, 3 };
                    node.AddComponent<MeshFilter>().sharedMesh = layer.Mesh;
                    layer.Renderer = node.AddComponent<MeshRenderer>();
                    // 0x6EACC6 -> image slot 0x1D8: mode 1 is additive (enum at 0x81751C).
                    layer.Renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                    layer.Renderer.receiveShadows=false;
                    layer.Renderer.sortingOrder = sortingOrder + i;
                    layer.Renderer.enabled = false;
                }
            }
            catch
            {
                Dispose();
                throw;
            }
            finally { ancestry.Remove(programId); }
        }

        public void Sample(float frame, Color tint, Vector3 displacement = default,
            Vector3 spriteOffset = default)
        {
            Sample(frame, tint, Matrix4x4.identity, displacement, spriteOffset);
        }

        internal void UseAdditiveBlending()
        {
            materialMode|=NativeSpriteMode.Additive;
            foreach (var layer in layers) layer.Child?.UseAdditiveBlending();
        }

        internal void UseNoteContrast()
        {
            materialMode|=NativeSpriteMode.Contrast;
            additiveMode=(additiveMode|NativeSpriteMode.Contrast|NativeSpriteMode.BlackAlpha)&~NativeSpriteMode.Additive;
            foreach (var layer in layers) layer.Child?.UseNoteContrast();
        }

        internal void UseBlackTransparency()
        {
            materialMode=(materialMode|NativeSpriteMode.BlackAlpha)&~NativeSpriteMode.Additive;
            additiveMode=(additiveMode|NativeSpriteMode.BlackAlpha)&~NativeSpriteMode.Additive;
            foreach (var layer in layers) layer.Child?.UseBlackTransparency();
        }
        internal void UseDepthAlways()
        {
            materialMode|=NativeSpriteMode.DepthAlways;additiveMode|=NativeSpriteMode.DepthAlways;
            foreach(var layer in layers)layer.Child?.UseDepthAlways();
        }

        void Sample(float frame, Color tint, Matrix4x4 parent, Vector3 displacement, Vector3 spriteOffset)
        {
            Layer context = null;
            bool spriteShown=false;
            Vector3 scale = root.transform.lossyScale;
            foreach (var layer in layers)
            {
                bool visible = layer.Evaluate(frame);
                if (layer.Source.FlagsB == 0) context = layer;
                bool inherited = context != null && context != layer && layer.Source.FlagsB != 0;
                Matrix4x4 matrix = parent;
                Color color = tint;
                if (inherited)
                {
                    matrix *= context.Transform;
                    color *= context.Color;
                }
                matrix *= layer.Transform;
                color *= layer.Color;
                Vector3 offset = inherited
                    ? displacement * context.Values[0][0] : Vector3.zero;
                offset = new Vector3(scale.x != 0 ? offset.x / scale.x : 0,
                    scale.y != 0 ? offset.y / scale.y : 0, scale.z != 0 ? offset.z / scale.z : 0);
                // Instance +0x5C is scaled in sprite space; +0x3C above is world displacement.
                matrix.m03 += offset.x + spriteOffset.x;
                matrix.m13 += offset.y + spriteOffset.y;
                matrix.m23 += offset.z + spriteOffset.z;
                if (layer.Child != null)
                {
                    layer.Child.Compact=Compact;
                    bool childVisible=visible&&layer.Values[0][0]==0;
                    if(layer.Child.Root.activeSelf!=childVisible)layer.Child.Root.SetActive(childVisible);
                    if (layer.Child.Root.activeSelf)
                    {
                        // 0x6EA298: channel-local frame + start - source origin.
                        float childFrame = layer.Source.Channels[0].LocalFrame(frame) +
                            layer.Values[0][1] - layer.Values[0][2];
                        layer.Child.Sample(childFrame, color, matrix, Vector3.zero, Vector3.zero);
                    }
                }
                if (!layer.Renderer) continue;
                if(Compact&&visible&&color.a>0)
                {
                    if(spriteShown)visible=false;
                    else spriteShown=true;
                }
                int sprite = (int)layer.Values[0][0];
                if (sprite < 0 || sprite >= layer.Sprites.Length)
                    throw new InvalidDataException("Effect sprite outside texture region table.");
                if(layer.Renderer.enabled!=visible)layer.Renderer.enabled=visible;
                if (!visible) continue;
                Sprite image = layer.Sprites[sprite];
                if (!image) throw new InvalidDataException("Effect selected an unavailable texture rectangle.");
                float width = (int)layer.Values[0][1], height = (int)layer.Values[0][2];
                if (width < 0 || height < 0)
                {
                    // Quad dimensions stay in authored pixels even for the doubled atlases.
                    width = image.rect.width * (100f / image.pixelsPerUnit);
                    height = image.rect.height * (100f / image.pixelsPerUnit);
                }
                // Native geometry is centered and measured in pixels.
                Vector3 topLeft = matrix.MultiplyPoint3x4(new Vector3(-width / 2, height / 2, 0));
                Vector3 topRight = matrix.MultiplyPoint3x4(new Vector3(width / 2, height / 2, 0));
                Vector3 bottomLeft = matrix.MultiplyPoint3x4(new Vector3(-width / 2, -height / 2, 0));
                Vector3 bottomRight = matrix.MultiplyPoint3x4(new Vector3(width / 2, -height / 2, 0));
                if (!layer.HasVertices || !layer.Vertices[0].Equals(topLeft) ||
                    !layer.Vertices[1].Equals(topRight) || !layer.Vertices[2].Equals(bottomLeft) ||
                    !layer.Vertices[3].Equals(bottomRight))
                {
                    layer.Vertices[0] = topLeft;
                    layer.Vertices[1] = topRight;
                    layer.Vertices[2] = bottomLeft;
                    layer.Vertices[3] = bottomRight;
                    Vector3 min = Vector3.Min(Vector3.Min(topLeft, topRight), Vector3.Min(bottomLeft, bottomRight));
                    Vector3 max = Vector3.Max(Vector3.Max(topLeft, topRight), Vector3.Max(bottomLeft, bottomRight));
                    Vector3 center=(topLeft+bottomRight)*.5f;
                    // Pad in local space before batching; UV attributes are not world-transformed.
                    // Keep Vertices unpadded so picking still uses the original sprite silhouette.
                    for(int i=0;i<4;i++)layer.PaddedVertices[i]=NativeSpriteGeometry.PaddedVertex(layer.Vertices[i],center);
                    layer.Mesh.vertices=layer.PaddedVertices;
                    layer.Mesh.bounds = new Bounds(center, (max - min)*NativeSpriteGeometry.OutlinePadding);
                    layer.HasVertices = true;
                }
                Color packedColor = new Color(
                    Mathf.Clamp((int)(color.r * 255), 0, 255) / 255f,
                    Mathf.Clamp((int)(color.g * 255), 0, 255) / 255f,
                    Mathf.Clamp((int)(color.b * 255), 0, 255) / 255f,
                    Mathf.Clamp((int)(color.a * 255), 0, 255) / 255f);
                if (!layer.HasColor || layer.LastColor != packedColor)
                {
                    for (int i = 0; i < 4; i++) layer.Colors[i] = packedColor;
                    layer.Mesh.colors = layer.Colors;
                    layer.LastColor = packedColor;
                    layer.HasColor = true;
                }
                if (layer.LastImage != image)
                {
                    Rect rect=image.rect;
                    float u0=rect.xMin/image.texture.width,u1=rect.xMax/image.texture.width;
                    float v0=rect.yMin/image.texture.height,v1=rect.yMax/image.texture.height;
                    layer.Uv[0]=new Vector2(u0,v1);layer.Uv[1]=new Vector2(u1,v1);
                    layer.Uv[2]=new Vector2(u0,v0);layer.Uv[3]=new Vector2(u1,v0);
                    var uvCenter=new Vector2((u0+u1)*.5f,(v0+v1)*.5f);
                    for(int i=0;i<4;i++)layer.Uv[i]=NativeSpriteGeometry.PaddedUv(layer.Uv[i],uvCenter);
                    layer.Mesh.uv = layer.Uv;
                    var frameBounds=NativeSpriteGeometry.FrameBounds(rect,image.texture.width,image.texture.height);
                    for(int i=0;i<4;i++)layer.FrameBounds[i]=frameBounds;
                    layer.Mesh.SetUVs(1,layer.FrameBounds);
                    layer.LastImage = image;
                }
                var mode=layer.Source.FlagsA==1?additiveMode:materialMode;
                if(layer.MaterialLease==null||layer.MaterialLease.Key.texture!=image.texture||
                    layer.MaterialLease.Key.mode!=mode)
                {
                    var next=NativeSpriteMaterials.Acquire(image,mode);
                    layer.Renderer.sharedMaterial=next.Material;
                    NativeSpriteMaterials.Release(layer.MaterialLease);layer.MaterialLease=next;
                }
            }
        }

        public void Dispose()
        {
            if (layers != null)
                foreach (var layer in layers)
                {
                    layer?.Child?.Dispose();
                    if(layer==null)continue;
                    NativeSpriteMaterials.Release(layer.MaterialLease);layer.MaterialLease=null;
                }
            foreach (var mesh in meshes) Release(mesh);
            meshes.Clear();
            if (root) root.SetActive(false);
            Release(root);
        }

        static void Release(UnityEngine.Object value)
        {
            if (!value) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }
    }
}
