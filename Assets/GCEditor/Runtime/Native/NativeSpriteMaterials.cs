using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GCEditor.Native
{
    [Flags]
    internal enum NativeSpriteMode {Alpha=0,Additive=1,BlackAlpha=2,Contrast=4,DepthAlways=8,VertexState=16}

    // Animated effect quads carry frame bounds and editor state in their vertex streams.
    internal static class NativeSpriteMaterials
    {
        internal sealed class Lease
        {
            internal (Texture2D texture,Rect frame,NativeSpriteMode mode) Key;
            internal Material Material;
            internal int References;
            internal long LastUse;
        }
        static readonly Dictionary<(Texture2D,Rect,NativeSpriteMode),Lease> cache=
            new Dictionary<(Texture2D,Rect,NativeSpriteMode),Lease>();
        static int references;
        static long clock;
        internal static Rect FrameKey(Rect frame,NativeSpriteMode mode)
            =>(mode&NativeSpriteMode.VertexState)!=0?default:frame;

        internal static Lease Acquire(Sprite image,NativeSpriteMode mode)
        {
            var key=(image.texture,FrameKey(image.rect,mode),mode);
            if(cache.TryGetValue(key,out var lease)){lease.References++;lease.LastUse=++clock;references++;return lease;}
            var material=new Material(Shader.Find("GrooveCoaster/Native Sprite"))
            {name="Shared native sprite "+mode,mainTexture=image.texture,hideFlags=HideFlags.HideAndDontSave};
            material.SetFloat("_DstBlend",(float)((mode&NativeSpriteMode.Additive)!=0?BlendMode.One:BlendMode.OneMinusSrcAlpha));
            material.SetFloat("_BlackAsAlpha",(mode&NativeSpriteMode.BlackAlpha)!=0?1:0);
            material.SetFloat("_ZTest",(float)((mode&NativeSpriteMode.DepthAlways)!=0?CompareFunction.Always:CompareFunction.LessEqual));
            if((mode&NativeSpriteMode.Contrast)!=0)material.EnableKeyword("_NOTE_CONTRAST");
            if((mode&NativeSpriteMode.VertexState)!=0)material.EnableKeyword("_NATIVE_VERTEX_STATE");
            Rect r=image.rect;
            material.SetVector("_FrameUv",new Vector4((r.xMin+.5f)/image.texture.width,(r.yMin+.5f)/image.texture.height,
                (r.xMax-.5f)/image.texture.width,(r.yMax-.5f)/image.texture.height));
            lease=new Lease{Key=key,Material=material,References=1,LastUse=++clock};cache.Add(key,lease);references++;return lease;
        }
        internal static void Release(Lease lease)
        {
            if(lease==null)return;
            lease.References--;references--;
            // Keep recently used frames alive while a chart is open, avoiding material churn.
            if(references==0)
            {
                foreach(var entry in cache.Values)Destroy(entry.Material);
                cache.Clear();
            }
            else if(cache.Count>512)
            {
                Lease oldest=null;
                foreach(var entry in cache.Values)
                    if(entry.References==0&&(oldest==null||entry.LastUse<oldest.LastUse))oldest=entry;
                if(oldest!=null){cache.Remove(oldest.Key);Destroy(oldest.Material);}
            }
        }
        static void Destroy(Material material)
        {
            if(Application.isPlaying)UnityEngine.Object.Destroy(material);
            else UnityEngine.Object.DestroyImmediate(material);
        }
    }
}
