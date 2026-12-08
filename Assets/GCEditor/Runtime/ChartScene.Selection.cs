using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace GCEditor
{
    internal static class SelectionViewport
    {
        internal static Vector4 RasterRect(Rect viewport,int targetHeight,bool topOrigin)
            =>new Vector4(viewport.x,topOrigin?targetHeight-viewport.yMax:viewport.y,
                viewport.width,viewport.height);
        internal static Vector2 MaskUv(Vector2 pixel,Vector4 viewport)
            =>new Vector2((pixel.x-viewport.x)/viewport.z,(pixel.y-viewport.y)/viewport.w);
    }
    sealed partial class ChartScene
    {
        CommandBuffer selectionCommands;
        Material selectionMaterial;
        Mesh selectionQuad;
        int selectionMask;
        readonly HashSet<int> outlinedIndices=new HashSet<int>();
        readonly List<MeshRenderer> outlinedRenderers=new List<MeshRenderer>(),visibleOutlineRenderers=new List<MeshRenderer>();
        readonly HashSet<MeshRenderer> outlineUnique=new HashSet<MeshRenderer>();
        Rect outlineViewport;
        int selectionViewId,selectionProjectionId,selectionViewportId,selectionNearId,selectionScreenId;
        void PrepareSelection(Camera renderingCamera)
        {
            if(renderingCamera==Camera)SelectModels(outlinedIndices);
        }
        void UpdateSelectionProjection()
        {
            if(!selectionMaterial)return;
            // Match the actual camera target, not the temporary mask target.
            // The mask and camera then rasterize each model at identical local pixels.
            selectionMaterial.SetMatrix(selectionViewId,Camera.worldToCameraMatrix);
            selectionMaterial.SetMatrix(selectionProjectionId,
                GL.GetGPUProjectionMatrix(Camera.projectionMatrix,Camera.targetTexture!=null));
            selectionMaterial.SetFloat(selectionNearId,Camera.nearClipPlane);
            int targetHeight=Camera.targetTexture?Camera.targetTexture.height:Screen.height;
            int targetWidth=Camera.targetTexture?Camera.targetTexture.width:Screen.width;
            selectionMaterial.SetVector(selectionViewportId,
                SelectionViewport.RasterRect(Camera.pixelRect,targetHeight,SystemInfo.graphicsUVStartsAtTop));
            selectionMaterial.SetVector(selectionScreenId,new Vector4(targetWidth,targetHeight,0,0));
        }
        public void SelectModels(IEnumerable<int> indices)
        {
            if(!Camera||stage==null)return;
            bool changed=!outlinedIndices.SetEquals(indices);
            if(changed)
            {
                outlinedIndices.Clear();outlinedRenderers.Clear();outlineUnique.Clear();
                foreach(int index in indices)
                {
                    outlinedIndices.Add(index);
                    foreach(var r in stage.SelectionRenderers(index))
                        if(outlineUnique.Add(r))outlinedRenderers.Add(r);
                }
            }
            if(Camera.pixelRect!=outlineViewport){changed=true;outlineViewport=Camera.pixelRect;}
            int visible=0;
            foreach(var r in outlinedRenderers)
            {
                if(!r||!r.enabled||r.forceRenderingOff||!r.gameObject.activeInHierarchy)continue;
                if(visible>=visibleOutlineRenderers.Count||visibleOutlineRenderers[visible]!=r)changed=true;
                visible++;
            }
            if(visible!=visibleOutlineRenderers.Count)changed=true;
            UpdateSelectionProjection();
            if(!changed&&selectionCommands!=null)return;
            visibleOutlineRenderers.Clear();
            foreach(var r in outlinedRenderers)
                if(r&&r.enabled&&!r.forceRenderingOff&&r.gameObject.activeInHierarchy)visibleOutlineRenderers.Add(r);
            if(visible==0){selectionCommands?.Clear();return;}
            if(selectionCommands==null)
            {
                var shader=Shader.Find("GrooveCoaster/Selection Outline");if(!shader)return;
                selectionMaterial=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
                selectionViewId=Shader.PropertyToID("_GCSelectionView");
                selectionProjectionId=Shader.PropertyToID("_GCSelectionProjection");
                selectionViewportId=Shader.PropertyToID("_GCSelectionViewport");
                selectionNearId=Shader.PropertyToID("_GCSelectionNear");
                selectionScreenId=Shader.PropertyToID("_GCSelectionScreen");
                selectionMask=Shader.PropertyToID("_GCSelectionMask");
                selectionQuad=new Mesh{hideFlags=HideFlags.HideAndDontSave,
                    vertices=new[]{new Vector3(-1,-1,0),new Vector3(1,-1,0),new Vector3(1,1,0),new Vector3(-1,1,0)},
                    uv=new[]{new Vector2(0,0),new Vector2(1,0),new Vector2(1,1),new Vector2(0,1)},
                    triangles=new[]{0,1,2,0,2,3}};
                selectionCommands=new CommandBuffer{name="Selected model silhouette"};
                Camera.AddCommandBuffer(CameraEvent.AfterEverything,selectionCommands);
                UnityEngine.Camera.onPreRender+=PrepareSelection;
                UpdateSelectionProjection();
            }
            var commands=selectionCommands;commands.Clear();
            int width=Mathf.Max(1,Camera.pixelWidth),height=Mathf.Max(1,Camera.pixelHeight);
            // Use an independent mask so selection does not depend on the window's stencil buffer.
            commands.GetTemporaryRT(selectionMask,width,height,0,FilterMode.Bilinear,RenderTextureFormat.ARGB32);
            commands.SetRenderTarget(selectionMask);
            commands.SetViewport(new Rect(0,0,width,height));
            commands.ClearRenderTarget(false,true,Color.clear);
            foreach(var renderer in visibleOutlineRenderers)DrawSelectionRenderer(commands,renderer,0);
            commands.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            commands.SetViewport(outlineViewport);
            selectionMaterial.SetVector("_GCSelectionTexel",new Vector4(1f/width,1f/height,0,0));
            commands.DrawMesh(selectionQuad,Matrix4x4.identity,selectionMaterial,0,1);
            commands.ReleaseTemporaryRT(selectionMask);
        }
        void DrawSelectionRenderer(CommandBuffer commands,MeshRenderer renderer,int pass)
        {
            var mesh=renderer.GetComponent<MeshFilter>()?.sharedMesh;if(!mesh)return;
            var surfaces=renderer.sharedMaterials;
            for(int s=0;s<mesh.subMeshCount;s++)
            {
                var material=s<surfaces.Length?surfaces[s]:null;
                commands.SetGlobalTexture("_GCOutlineTexture",material&&material.mainTexture?material.mainTexture:Texture2D.whiteTexture);
                var scale=material?material.mainTextureScale:Vector2.one;
                var offset=material?material.mainTextureOffset:Vector2.zero;
                commands.SetGlobalVector("_GCOutlineTexture_ST",new Vector4(scale.x,scale.y,offset.x,offset.y));
                commands.DrawRenderer(renderer,selectionMaterial,s,pass);
            }
        }
        void DisposeSelection()
        {
            UnityEngine.Camera.onPreRender-=PrepareSelection;
            if(selectionCommands!=null)
            {
                if(Camera)Camera.RemoveCommandBuffer(CameraEvent.AfterEverything,selectionCommands);
                selectionCommands.Release();selectionCommands=null;
            }
            if(selectionMaterial)Object.DestroyImmediate(selectionMaterial);selectionMaterial=null;
            if(selectionQuad)Object.DestroyImmediate(selectionQuad);selectionQuad=null;
            outlinedIndices.Clear();outlinedRenderers.Clear();visibleOutlineRenderers.Clear();outlineUnique.Clear();
        }
    }
}
