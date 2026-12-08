using System;
using System.IO;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        Texture2D vectorSource,vectorMaskPreview;
        Color32[] vectorPixels;
        bool[] vectorMask;
        ChartDocument vectorOwner;
        string vectorName,vectorError="";
        Color vectorColor=Color.white;
        float vectorTolerance=.12f;
        int vectorResolution=256,vectorWidth,vectorHeight;
        Rect vectorRect;
        Vector2 vectorScroll;
        void ReleaseVectorImage()
        {
            if(vectorSource)DestroyImmediate(vectorSource);
            if(vectorMaskPreview)DestroyImmediate(vectorMaskPreview);
            vectorSource=vectorMaskPreview=null;vectorPixels=null;vectorMask=null;vectorOwner=null;
        }
        void BeginVectorImage(string path)
        {
            ImportFileTypes.Require(path,ImportFileTypes.Image,"图片");
            if(new FileInfo(path).Length>32L*1024*1024)throw new InvalidDataException("图片超过 32 MB");
            ReleaseVectorImage();
            var source=new Texture2D(2,2,TextureFormat.RGBA32,false);
            try
            {
                if(!source.LoadImage(File.ReadAllBytes(path))||source.width>8192||source.height>8192)
                    throw new InvalidDataException("请选择不超过 8192 像素的 PNG 或 JPG");
                vectorSource=source;vectorOwner=doc;vectorName=Path.GetFileNameWithoutExtension(path);
                vectorColor=source.GetPixel(source.width/2,source.height/2);vectorColor.a=1;
                vectorRect=default;vectorError="";ResampleVectorImage();Stop();
            }
            catch {ReleaseVectorImage();if(source)DestroyImmediate(source);throw;}
        }
        void ResampleVectorImage()
        {
            float scale=Math.Min(1,vectorResolution/(float)Math.Max(vectorSource.width,vectorSource.height));
            vectorWidth=Math.Max(1,Mathf.RoundToInt(vectorSource.width*scale));
            vectorHeight=Math.Max(1,Mathf.RoundToInt(vectorSource.height*scale));
            vectorPixels=new Color32[vectorWidth*vectorHeight];
            for(int y=0;y<vectorHeight;y++)for(int x=0;x<vectorWidth;x++)
                vectorPixels[y*vectorWidth+x]=vectorSource.GetPixelBilinear((x+.5f)/vectorWidth,(y+.5f)/vectorHeight);
            UpdateVectorMask();
        }
        void UpdateVectorMask()
        {
            vectorMask=StageAssetImport.ColorMask(vectorPixels,vectorWidth,vectorHeight,vectorColor,vectorTolerance);
            if(vectorMaskPreview)DestroyImmediate(vectorMaskPreview);
            vectorMaskPreview=new Texture2D(vectorWidth,vectorHeight,TextureFormat.RGBA32,false)
            {filterMode=FilterMode.Point,hideFlags=HideFlags.HideAndDontSave};
            var pixels=vectorMask.Select(b=>(Color32)(b?new Color(.25f,1,.65f):new Color(.08f,.09f,.1f))).ToArray();
            vectorMaskPreview.SetPixels32(pixels);vectorMaskPreview.Apply(false,true);
        }
        static Rect FitImageRect(Rect area,int width,int height)
        {
            float scale=Math.Min(area.width/width,area.height/height);
            return new Rect(area.center.x-width*scale*.5f,area.center.y-height*scale*.5f,width*scale,height*scale);
        }
        void DrawVectorImage()
        {
            if(!vectorSource)return;
            if(doc!=vectorOwner){ReleaseVectorImage();return;}
            var e=Event.current;
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape)
            {ReleaseVectorImage();GUI.FocusControl(null);e.Use();return;}
            UiDraw.DrawRect(position,new Color(0,0,0,.65f));
            float width=Math.Min(720,position.width-24),height=Math.Min(600,position.height-36);
            if(vectorRect.width<=0)vectorRect=new Rect((position.width-width)/2,(position.height-height)/2,width,height);
            vectorRect.width=width;vectorRect.height=height;
            vectorRect=FloatingPanel.Constrain(vectorRect,position.width,position.height);
            vectorRect=GUI.Window(872044,vectorRect,id=>{
                vectorScroll=GUILayout.BeginScrollView(vectorScroll);
                var area=GUILayoutUtility.GetRect(1,210,GUILayout.ExpandWidth(true));
                float half=area.width*.5f-5;
                var original=FitImageRect(new Rect(area.x,area.y,half,area.height),vectorSource.width,vectorSource.height);
                var mask=FitImageRect(new Rect(area.x+half+10,area.y,half,area.height),vectorWidth,vectorHeight);
                GUI.DrawTexture(original,vectorSource,ScaleMode.ScaleToFit,true);
                GUI.DrawTexture(mask,vectorMaskPreview,ScaleMode.ScaleToFit,true);
                if(e.type==EventType.MouseDown&&e.button==0&&original.Contains(e.mousePosition))
                {
                    vectorColor=vectorSource.GetPixelBilinear((e.mousePosition.x-original.x)/original.width,
                        1-(e.mousePosition.y-original.y)/original.height);vectorColor.a=1;
                    UpdateVectorMask();GUI.FocusControl(null);e.Use();
                }
                UiDraw.BeginChangeCheck();
                vectorColor=UiLayout.ColorField("提取颜色（可点左图取色）",vectorColor);
                GUILayout.Label("颜色容差");
                vectorTolerance=GUILayout.HorizontalSlider(vectorTolerance,0,.5f);
                if(UiDraw.EndChangeCheck())UpdateVectorMask();
                int[] resolutions={64,128,256,512};
                int next=UiLayout.Popup("轮廓精度",Array.IndexOf(resolutions,vectorResolution),new[]{"64","128","256","512"});
                if(resolutions[next]!=vectorResolution){vectorResolution=resolutions[next];ResampleVectorImage();}
                imageObjectWidth=(float)UiLayout.DelayedDoubleField("模型宽度",imageObjectWidth);
                GUILayout.Label("选中区域："+vectorMask.Count(b=>b)+" 像素",UiStyles.miniLabel);
                if(vectorError.Length>0)UiLayout.HelpBox(vectorError,MessageType.Error);
                GUILayout.EndScrollView();
                using(new GUILayout.HorizontalScope())
                {
                    if(GUILayout.Button("取消")){ReleaseVectorImage();GUI.FocusControl(null);return;}
                    using(new UiDraw.DisabledScope(!vectorMask.Any(b=>b)))
                    if(GUILayout.Button("生成平面网格"))
                    {
                        try
                        {
                            var result=StageAssetImport.VectorImage(vectorMask,vectorWidth,vectorHeight,imageObjectWidth,vectorName);
                            var tint=vectorColor;tint.a=1;AddImportedStageAsset(result,tint);
                            ReleaseVectorImage();status="已按颜色生成平面网格";
                        }
                        catch(Exception error){vectorError=error.Message;}
                    }
                }
                GUI.DragWindow(new Rect(0,0,width,24));
            },"图片转矢量平面",GUI.skin.window);
        }
    }
}
