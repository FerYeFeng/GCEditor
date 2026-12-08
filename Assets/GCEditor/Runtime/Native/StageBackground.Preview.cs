using System;
using System.IO;
using UnityEngine;

namespace GCEditor.Native
{
    sealed partial class StageBackground
    {
        internal Texture2D CreateThumbnail(string name)
        {
            if(string.IsNullOrEmpty(name)||name!=Path.GetFileName(name))
                throw new InvalidDataException("模型资源名无效");
            Mesh mesh=null;GameObject item=null,view=null;RenderTexture target=null;
            Texture2D image=null;var active=RenderTexture.active;
            try
            {
                mesh=ReadModelData(ReadResource(modelDirectory,name+".tumo"),false,out var bindings);
                if(!mesh)throw new InvalidDataException("模型没有可预览的网格");
                ExpandWireModel(mesh);
                item=new GameObject("Model thumbnail"){hideFlags=HideFlags.HideAndDontSave,layer=31};
                item.transform.position=new Vector3(0,-100000,0);
                item.transform.localScale=new Vector3(1,1,-1);
                item.AddComponent<MeshFilter>().sharedMesh=mesh;
                var renderer=item.AddComponent<MeshRenderer>();
                var surfaces=new Material[mesh.subMeshCount];
                for(int i=0;i<surfaces.Length;i++)
                    surfaces[i]=bindings[i]==null?material:LoadTexturedMaterial(bindings[i],modelDirectory)??material;
                renderer.sharedMaterials=surfaces;
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows=false;
                Bounds bounds=renderer.bounds;
                float radius=Math.Max(.01f,bounds.extents.magnitude);
                view=new GameObject("Model thumbnail camera"){hideFlags=HideFlags.HideAndDontSave};
                var camera=view.AddComponent<Camera>();camera.enabled=false;
                camera.cullingMask=1<<31;camera.clearFlags=CameraClearFlags.SolidColor;
                camera.backgroundColor=new Color(.11f,.12f,.14f,1);
                camera.orthographic=true;camera.orthographicSize=radius*1.12f;camera.aspect=1;
                camera.nearClipPlane=Math.Max(.001f,radius*.01f);camera.farClipPlane=radius*8;
                camera.transform.rotation=Quaternion.Euler(18,145,0);
                camera.transform.position=bounds.center-camera.transform.forward*radius*3;
                target=RenderTexture.GetTemporary(128,128,24,RenderTextureFormat.ARGB32);
                camera.targetTexture=target;camera.Render();
                RenderTexture.active=target;
                image=new Texture2D(128,128,TextureFormat.RGBA32,false)
                {name="Model preview "+name,hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};
                image.ReadPixels(new Rect(0,0,128,128),0,0);image.Apply(false,true);
                return image;
            }
            catch
            {
                if(image)DestroyResource(image);
                throw;
            }
            finally
            {
                RenderTexture.active=active;
                if(view){view.GetComponent<Camera>().targetTexture=null;DestroyResource(view);}
                if(item){item.SetActive(false);DestroyResource(item);}
                if(mesh)DestroyResource(mesh);
                if(target)RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
