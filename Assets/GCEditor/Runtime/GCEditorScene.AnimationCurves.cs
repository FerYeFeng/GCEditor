using System;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        bool animationCurves;
        int animationCurveAxis;
        float curveMin=-1,curveMax=1,eventDragStartY;
        bool HasAnimationCurves=>animationCurves&&!eventAllTracks&&
            (editRail||editModels&&stageChannel>=1&&stageChannel<=3);
        bool CurveKey(EventKey key)=>editRail?key.Kind==9:
            key.Kind==5&&stageSelected.Contains(key.Prop)&&key.Channel==stageChannel;
        static int CurveOffset(EventKey key,int axis)=>(key.Kind==9?4:6)+axis*4;
        Vector2 CurvePoint(EventKey key,int axis)
            =>new Vector2(X(key.Time),grid.yMax-10-(ChartDocument.F(key.Bytes,CurveOffset(key,axis))-curveMin)/
                Math.Max(.0001f,curveMax-curveMin)*Math.Max(1,grid.height-20));
        void DrawAnimationCurves()
        {
            var keys=eventKeys.Where(CurveKey).ToArray();
            if(eventDrag==null)
            {
                var values=keys.SelectMany(k=>new[]{ChartDocument.F(k.Bytes,CurveOffset(k,0)),
                    ChartDocument.F(k.Bytes,CurveOffset(k,1)),ChartDocument.F(k.Bytes,CurveOffset(k,2))})
                    .Where(v=>!float.IsNaN(v)&&!float.IsInfinity(v)).ToArray();
                float low=values.Length==0?0:values.Min(),high=values.Length==0?1:values.Max();
                float padding=Math.Max(.1f,(high-low)*.1f);curveMin=low-padding;curveMax=high+padding;
            }
            var colors=new[]{new Color(1,.3f,.3f),new Color(.3f,1,.4f),new Color(.3f,.65f,1)};
            GUI.BeginClip(grid);
            for(int tick=0;tick<=4;tick++)
            {
                float y=10+(grid.height-20)*tick/4;
                UiDraw.DrawRect(new Rect(0,y,grid.width,1),new Color(.25f,.26f,.27f));
                GUI.Label(new Rect(3,y-16,80,18),(curveMax-(curveMax-curveMin)*tick/4).ToString("0.##"),UiStyles.miniLabel);
            }
            foreach(var group in keys.GroupBy(k=>k.Prop))
                for(int axis=0;axis<3;axis++)
                {
                    var frames=group.OrderBy(k=>k.Time).ToArray();
                    for(int i=0;i<frames.Length;i++)
                    {
                        Vector2 point=CurvePoint(frames[i],axis)-grid.position;
                        if(i>0)
                        {
                            Vector2 previous=CurvePoint(frames[i-1],axis)-grid.position;
                            OverlayDraw.color=colors[axis];
                            if(frames[i-1].Kind!=9&&frames[i-1].Bytes[5]==0)
                            {
                                OverlayDraw.DrawLine(previous,new Vector2(point.x,previous.y));
                                OverlayDraw.DrawLine(new Vector2(point.x,previous.y),point);
                            }
                            else OverlayDraw.DrawLine(previous,point);
                        }
                        bool chosen=EventChosen(frames[i]);
                        var rect=new Rect(point.x-4,point.y-4,8,8);
                        OverlayDraw.DiamondKey(rect,colors[axis],chosen);
                    }
                }
            GUI.EndClip();
            for(int axis=0;axis<3;axis++)
            {
                var old=GUI.color;GUI.color=colors[axis];
                if(GUI.Button(new Rect(grid.x-68,grid.y+axis*27,62,24),new[]{"X","Y","Z"}[axis],UiStyles.toolbarButton))animationCurveAxis=axis;
                GUI.color=old;
            }
            if(eventBox){UiDraw.DrawRect(eventMarquee,new Color(.3f,.7f,1,.15f));DrawBorder(eventMarquee,Color.cyan);}
        }
        byte[] DragAnimationRecord(EventKey key,double delta,float y)
        {
            var record=ShiftEventRecord(key,delta);
            if(HasAnimationCurves&&CurveKey(key))
                ChartDocument.PutF(record,CurveOffset(key,animationCurveAxis),ChartDocument.F(key.Bytes,CurveOffset(key,animationCurveAxis))-
                    (y-eventDragStartY)/Math.Max(1,grid.height-20)*(curveMax-curveMin));
            if(RailVisibilityLane&&key.Kind==4)
                ChartDocument.PutF(record,4,ChartEditing.VisibilityBeats(ChartDocument.F(key.Bytes,4)-
                    (y-eventDragStartY)/Math.Max(1,EventLaneHeight-18)*visibilityScale));
            return record;
        }
    }
}
