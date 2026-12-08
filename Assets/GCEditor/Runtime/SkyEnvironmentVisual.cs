using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object=UnityEngine.Object;

namespace GCEditor
{
    sealed class SkyEnvironmentVisual : IDisposable
    {
        public readonly GameObject Root;
        readonly Material skyMaterial,spectrumMaterial;
        readonly Mesh skyMesh,spectrumMesh;
        readonly MeshRenderer skyRenderer,spectrumRenderer;
        readonly List<Vector3> vertices=new List<Vector3>();
        readonly List<Color> colors=new List<Color>();
        readonly List<int> indices=new List<int>();
        string panoramaPath;
        Texture2D panorama;
        public string Warning {get;private set;}
        public SkyEnvironmentVisual(Transform parent)
        {
            Root=new GameObject("GCEditor sky environment");Root.transform.SetParent(parent,false);
            var sky=new GameObject("Panoramic sky");sky.transform.SetParent(Root.transform,false);
            skyMesh=new Mesh{name="Sky fullscreen quad"};
            skyMesh.vertices=new[]{new Vector3(-1,-1,0),new Vector3(1,-1,0),new Vector3(-1,1,0),new Vector3(1,1,0)};
            skyMesh.uv=new[]{Vector2.zero,Vector2.right,Vector2.up,Vector2.one};
            skyMesh.triangles=new[]{0,2,1,1,2,3};
            skyMesh.bounds=new Bounds(Vector3.zero,Vector3.one*100000);
            sky.AddComponent<MeshFilter>().sharedMesh=skyMesh;
            skyMaterial=new Material(Shader.Find("GCEditor/Panoramic Sky"));
            skyRenderer=sky.AddComponent<MeshRenderer>();skyRenderer.sharedMaterial=skyMaterial;
            var spectrum=new GameObject("Music spectrum");spectrum.transform.SetParent(Root.transform,false);
            spectrumMesh=new Mesh{name="Sky spectrum"};spectrumMesh.MarkDynamic();
            spectrum.AddComponent<MeshFilter>().sharedMesh=spectrumMesh;
            spectrumMaterial=new Material(Shader.Find("GrooveCoaster/Stage Screen Overlay")){renderQueue=1003};
            spectrumRenderer=spectrum.AddComponent<MeshRenderer>();spectrumRenderer.sharedMaterial=spectrumMaterial;
            skyRenderer.enabled=spectrumRenderer.enabled=false;
        }
        void LoadPanorama(string path)
        {
            if(path==panoramaPath)return;
            panoramaPath=path;Warning=null;
            if(panorama)Object.DestroyImmediate(panorama);panorama=null;
            if(string.IsNullOrEmpty(path))return;
            try
            {
                var info=new FileInfo(path);
                if(!info.Exists)throw new IOException("找不到全景图："+Path.GetFileName(path));
                if(info.Length>64*1024*1024)throw new IOException("全景图超过 64 MB，请缩小后导入。");
                panorama=new Texture2D(2,2,TextureFormat.RGBA32,false);
                if(!panorama.LoadImage(File.ReadAllBytes(path)))throw new IOException("全景图无法解码。");
                panorama.wrapModeU=TextureWrapMode.Repeat;panorama.wrapModeV=TextureWrapMode.Clamp;
            }
            catch(Exception error) when(error is IOException||error is UnauthorizedAccessException)
            {Warning=error.Message;if(panorama)Object.DestroyImmediate(panorama);panorama=null;}
        }
        public void Update(Camera camera,SkyFrame frame,float[] bands,float aspect,float brightness=1)
        {
            Root.transform.position=camera.transform.position;
            LoadPanorama(frame.Enabled?frame.Panorama:"");
            skyRenderer.enabled=frame.Enabled&&panorama;
            if(skyRenderer.enabled)
            {
                skyMaterial.mainTexture=panorama;
                skyMaterial.SetColor("_Tint",ViewportFocus.Dim(new Color(frame.Red,frame.Green,frame.Blue,frame.Alpha),brightness));
                skyMaterial.SetFloat("_Exposure",frame.Exposure);skyMaterial.SetFloat("_Rotation",frame.Rotation*Mathf.Deg2Rad);
                skyMaterial.SetFloat("_Orthographic",camera.orthographic?1:0);
                skyMaterial.SetMatrix("_InverseProjection",camera.projectionMatrix.inverse);
                skyMaterial.SetMatrix("_ViewRotation",camera.cameraToWorldMatrix);
            }
            spectrumRenderer.enabled=frame.Spectrum&&bands!=null;
            if(!spectrumRenderer.enabled)return;
            vertices.Clear();colors.Clear();indices.Clear();
            int count=Mathf.Clamp(frame.Bands,16,128);
            Color low=new Color(frame.SpectrumRed,frame.SpectrumGreen,frame.SpectrumBlue,frame.SpectrumAlpha);
            Color high=new Color(frame.HighRed,frame.HighGreen,frame.HighBlue,frame.SpectrumAlpha);
            low=ViewportFocus.Dim(low,brightness);high=ViewportFocus.Dim(high,brightness);
            for(int i=0;i<count;i++)
            {
                float value=0;
                int first=i*bands.Length/count,last=Math.Max(first+1,(i+1)*bands.Length/count);
                for(int b=first;b<last&&b<bands.Length;b++)value=Math.Max(value,bands[b]);
                float height=Mathf.Clamp01(value*frame.Gain)*Mathf.Clamp(frame.Height,.01f,1.5f);
                if(height<=.00001f)continue;
                if(frame.Layout==1)
                {
                    float a=(i/(float)count)*2*Mathf.PI+frame.Rotation*Mathf.Deg2Rad;
                    float b=a+2*Mathf.PI/count*.8f;
                    float radius=Mathf.Clamp(frame.Radius,.05f,1.5f),outer=radius+height;
                    Quad(Polar(a,radius,aspect),Polar(b,radius,aspect),Polar(b,outer,aspect),Polar(a,outer,aspect),low,high);
                }
                else
                {
                    float x=-frame.Width+2*frame.Width*i/count,w=2*frame.Width/count*.8f;
                    float y=frame.Layout==2?0:-.9f;
                    Quad(new Vector3(x,y,0),new Vector3(x+w,y,0),new Vector3(x+w,y+height,0),new Vector3(x,y+height,0),low,high);
                    if(frame.Layout==2)Quad(new Vector3(x,y,0),new Vector3(x+w,y,0),new Vector3(x+w,y-height,0),new Vector3(x,y-height,0),low,high);
                }
            }
            spectrumMesh.Clear();spectrumMesh.SetVertices(vertices);spectrumMesh.SetColors(colors);
            spectrumMesh.SetTriangles(indices,0);spectrumMesh.bounds=new Bounds(Vector3.zero,Vector3.one*100000);
            spectrumRenderer.enabled=vertices.Count>0;
        }
        static Vector3 Polar(float angle,float radius,float aspect)=>new Vector3(Mathf.Cos(angle)*radius/Math.Max(.01f,aspect),Mathf.Sin(angle)*radius,0);
        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color low,Color high)
        {
            int start=vertices.Count;vertices.Add(a);vertices.Add(b);vertices.Add(c);vertices.Add(d);
            colors.Add(low);colors.Add(low);colors.Add(high);colors.Add(high);
            foreach(int index in new[]{0,1,2,0,2,3})indices.Add(start+index);
        }
        public void Dispose()
        {
            if(Root)Object.DestroyImmediate(Root);if(panorama)Object.DestroyImmediate(panorama);
            Object.DestroyImmediate(skyMesh);Object.DestroyImmediate(spectrumMesh);
            Object.DestroyImmediate(skyMaterial);Object.DestroyImmediate(spectrumMaterial);
        }
    }
}
