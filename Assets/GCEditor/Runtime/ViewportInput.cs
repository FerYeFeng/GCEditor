using UnityEngine;

namespace GCEditor
{
    internal static class ViewportInput
    {
        internal static Rect FitAspect(Rect area,int mode)
        {
            float ratio=mode==1?16f/9:mode==2?4f/3:mode==3?3f/4:mode==4?9f/16:0;
            if(ratio==0||area.width<=0||area.height<=0)return area;
            float width=Mathf.Min(area.width,area.height*ratio),height=width/ratio;
            return new Rect(area.x+(area.width-width)/2,area.y+(area.height-height)/2,width,height);
        }
        internal static Rect ScreenRectToCanvas(Rect pixels,Rect viewport,Rect canvas)
        {
            if(viewport.width<=0||viewport.height<=0)return default;
            return Rect.MinMaxRect(
                canvas.x+(pixels.xMin-viewport.x)/viewport.width*canvas.width,
                canvas.y+(viewport.yMax-pixels.yMax)/viewport.height*canvas.height,
                canvas.x+(pixels.xMax-viewport.x)/viewport.width*canvas.width,
                canvas.y+(viewport.yMax-pixels.yMin)/viewport.height*canvas.height);
        }
        internal static Vector3 TrackballDirection(Vector2 mouse,Vector2 center,float radius,
            Vector3 right,Vector3 up,Vector3 forward)
        {
            Vector2 p=(mouse-center)/Mathf.Max(24,radius);p.y=-p.y;
            float length=p.sqrMagnitude;
            float z=length<=1?Mathf.Sqrt(1-length):0;
            if(length>1)p/=Mathf.Sqrt(length);
            return right*p.x+up*p.y-forward*z;
        }
        internal static Vector2 GuideRadii(float radius,Vector2 pixelSize,float strokePixels)
        {
            radius=Mathf.Max(.0001f,radius);
            float thickness=Mathf.Min(radius*.12f,Mathf.Max(0,strokePixels)*Mathf.Max(pixelSize.x,pixelSize.y));
            return new Vector2(radius-thickness,radius+thickness);
        }
        internal static Vector2 PixelWorldSize(Matrix4x4 projection,int width,int height,float depth,bool orthographic)
        {
            float span=orthographic?2:2*Mathf.Max(.0001f,depth);
            return new Vector2(span/Mathf.Max(.0001f,Mathf.Abs(projection[0,0])*width),
                span/Mathf.Max(.0001f,Mathf.Abs(projection[1,1])*height));
        }
        internal static float DollyTarget(float current,float wheel,float minimum,float maximum)
            =>Mathf.Clamp(current*Mathf.Pow(1.12f,wheel),minimum,maximum);
        internal static float SteppedDollyTarget(float current,float wheel,float reference,float minimum,float maximum)
        {
            if(wheel==0)return Mathf.Clamp(current,minimum,maximum);
            reference=Mathf.Max(.0001f,reference);
            float zoom=reference/Mathf.Max(minimum,current);
            float next=Mathf.Clamp(zoom-Mathf.Sign(wheel)*.1f,
                Mathf.Max(.1f,reference/maximum),reference/minimum);
            return Mathf.Clamp(reference/next,minimum,maximum);
        }
        internal static float DampDolly(float current,float target,float elapsed)
            =>Mathf.Exp(Mathf.Lerp(Mathf.Log(Mathf.Max(.0001f,current)),Mathf.Log(Mathf.Max(.0001f,target)),
                1-Mathf.Exp(-18*Mathf.Max(0,elapsed))));
        // Applied only to the canvas, after the toolbar has processed the original event.
        internal static EventType SceneEvent(EventType type,int hotControl,int sceneControl)
        {
            if(type==EventType.Layout||type==EventType.Repaint||type==EventType.Used)return type;
            return hotControl!=0&&hotControl!=sceneControl?EventType.Ignore:type;
        }
    }
}
