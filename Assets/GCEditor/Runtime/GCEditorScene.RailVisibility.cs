using System;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        bool showRailVisibility=true;
        Vector2 railVisibilityScroll;
        float visibilityScale=16;
        bool RailVisibilityLane=>editRail&&!HasAnimationCurves;
        float VisibilityY(float value)
        {
            int lane=eventAllTracks?4:2;
            float height=EventLaneHeight;
            return grid.y+lane*height-eventLaneScroll+height-9-
                Mathf.Clamp01(value/visibilityScale)*Math.Max(1,height-18);
        }
        void AddRailVisibility(double time)
        {
            double target=Math.Max(0,Snap(time));
            float value=8;
            int added=-1;
            ChangeEvents(()=>added=ChartEditing.SetRailVisibility(doc,target,value));
            if(added<0)return;
            CacheEventKeys();
            var key=eventKeys.FirstOrDefault(k=>k.Kind==4&&k.Index==added);
            if(key!=null)
            {
                eventSelection.Clear();SelectEvent(key);SeekAnimation(key.Time);
                railVisibilityScroll.y=Math.Max(0,added*26-26);
                showEventTimeline=true;timelineMode=1;
            }
        }
        void DrawRailVisibility()
        {
            showRailVisibility=UiLayout.Foldout(showRailVisibility,"轨迹可视时间");
            if(!showRailVisibility)return;
            double current=ChartEditing.RailVisibilityDefault(doc);
            UiDraw.BeginChangeCheck();
            double initial=UiLayout.DelayedDoubleField("默认可视（拍）",current);
            if(UiDraw.EndChangeCheck())ChangeEvents(()=>ChartEditing.SetRailVisibilityDefault(doc,initial));
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("添加可视事件"))AddRailVisibility(cursor);
                if(GUILayout.Button("显示事件轨道"))
                {showEventTimeline=true;timelineMode=1;eventFocus=true;musicNoteFocus=false;}
            }
            CacheEventKeys();
            var keys=eventKeys.Where(k=>k.Kind==4).OrderBy(k=>k.Time).ToArray();
            if(keys.Length>0)
            {
                railVisibilityScroll=GUILayout.BeginScrollView(railVisibilityScroll,GUILayout.Height(96));
                int first=Math.Max(0,(int)(railVisibilityScroll.y/26)-1),last=Math.Min(keys.Length,first+7);
                GUILayout.Space(first*26);
                for(int i=first;i<last;i++)
                {
                    var key=keys[i];
                    if(GUILayout.Toggle(SameEvent(key,selectedEvent),FormatTime(key.Time)+"   "+
                        ChartDocument.F(key.Bytes,4).ToString("0.##")+" 拍",UiStyles.toolbarButton,GUILayout.Height(24))!=SameEvent(key,selectedEvent))
                    {eventSelection.Clear();SelectEvent(key);SeekAnimation(key.Time);}
                }
                GUILayout.Space(Math.Max(0,keys.Length-last)*26);GUILayout.EndScrollView();
            }
            if(selectedEvent==null||selectedEvent.Kind!=4)return;
            var chosen=selectedEvent;
            UiDraw.BeginChangeCheck();
            double time=UiLayout.DelayedDoubleField("事件时间（ms）",chosen.Time);
            double beats=UiLayout.DelayedDoubleField("可视范围（拍）",ChartDocument.F(chosen.Bytes,4));
            if(UiDraw.EndChangeCheck())
            {
                if(double.IsNaN(time)||double.IsInfinity(time)||time<0||time>int.MaxValue)
                {status="可视事件时间必须为非负的有效数值。";return;}
                var sources=new System.Collections.Generic.List<EventKey>{CloneEvent(chosen)};
                ChangeEvents(()=>WriteEventBatch(sources,k=>{
                    var record=ShiftEventRecord(k,Math.Max(0,time)-k.Time);
                    ChartDocument.PutF(record,4,ChartEditing.VisibilityBeats(beats));return record;
                }));
                eventSelection.Clear();eventSelection.AddRange(sources);selectedEvent=sources[0];
            }
            if(GUILayout.Button("删除可视事件"))DeleteEvent();
        }
        void DrawRailVisibilityCurve()
        {
            if(!RailVisibilityLane)return;
            var keys=eventKeys.Where(k=>k.Kind==4).OrderBy(k=>k.Time).ToArray();
            if(eventDrag==null)
            {
                float maximum=Math.Max(8,ChartEditing.RailVisibilityDefault(doc));
                foreach(var key in keys)
                {
                    float value=ChartDocument.F(key.Bytes,4);
                    if(!float.IsNaN(value)&&!float.IsInfinity(value))maximum=Math.Max(maximum,value);
                }
                visibilityScale=maximum*1.25f;
            }
            GUI.BeginClip(grid);
            if(chartScene!=null)
            {
                chartScene.NativeRailWindow(cursor/1000,out int from,out int to);
                float left=Mathf.Clamp(X(from)-grid.x,0,grid.width),right=Mathf.Clamp(X(to)-grid.x,0,grid.width);
                int lane=eventAllTracks?4:2;
                UiDraw.DrawRect(new Rect(left,lane*EventLaneHeight-eventLaneScroll,
                    Math.Max(0,right-left),EventLaneHeight),new Color(.4f,.7f,1,.12f));
            }
            OverlayDraw.BeginGUI();OverlayDraw.color=new Color(.4f,.7f,1,.8f);
            float previousX=0,previousValue=ChartEditing.RailVisibilityAt(doc,viewStart);
            foreach(var key in keys.Where(k=>k.Time>=viewStart&&X(k.Time)<=grid.xMax))
            {
                float x=X(key.Time)-grid.x,y=VisibilityY(previousValue)-grid.y;
                OverlayDraw.DrawLine(new Vector2(previousX,y),new Vector2(x,y));
                float next=ChartDocument.F(key.Bytes,4);
                OverlayDraw.DrawLine(new Vector2(x,y),new Vector2(x,VisibilityY(next)-grid.y));
                previousX=x;previousValue=next;
            }
            OverlayDraw.DrawLine(new Vector2(previousX,VisibilityY(previousValue)-grid.y),
                new Vector2(grid.width,VisibilityY(previousValue)-grid.y));
            OverlayDraw.EndGUI();GUI.EndClip();
            GUI.Label(new Rect(grid.x+4,VisibilityY(0)-18,90,18),
                ChartEditing.RailVisibilityAt(doc,cursor).ToString("0.##")+" 拍",UiStyles.miniLabel);
        }
    }
}
