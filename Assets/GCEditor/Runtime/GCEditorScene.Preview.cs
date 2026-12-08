using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    internal sealed class SelectionCycle
    {
        string surface;
        string[] previous=Array.Empty<string>();
        Vector2 mouse;
        int index;
        internal int Choose(string[] candidates,Vector2 position,string context)
        {
            bool repeat=surface==context&&(position-mouse).sqrMagnitude<=36&&previous.Length==candidates.Length&&
                new HashSet<string>(previous).SetEquals(candidates);
            string chosen=index>=0&&index<previous.Length?previous[index]:null;
            index=candidates.Length==0?-1:repeat?(Array.IndexOf(candidates,chosen)+1)%candidates.Length:0;
            previous=candidates;mouse=position;surface=context;
            return index;
        }
    }
    internal static class NoteOverlapLayout
    {
        internal static Color32[] BarrierPixels(int size)
        {
            var pixels=new Color32[size*size];
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                int edge=Math.Min(Math.Min(x,y),Math.Min(size-1-x,size-1-y));
                byte alpha=edge<2?(byte)230:edge<7&&((x+y)/5)%2==0?(byte)160:(byte)18;
                pixels[y*size+x]=new Color32(255,35,40,alpha);
            }
            return pixels;
        }
    }
    public sealed partial class GCEditorScene
    {
        readonly SelectionCycle selectionCycle=new SelectionCycle();
        Texture2D overlapBarrier;
        ChartDocument conflictDocument;
        int conflictRevision=-1;
        List<Note[]> noteConflicts=new List<Note[]>();
        List<Note[]> NoteConflicts()
        {
            if(conflictDocument!=doc||conflictRevision!=previewRevision||viewportNoteDrag||musicNoteDragging||placedNote!=null)
            {
                conflictDocument=doc;conflictRevision=previewRevision;
                noteConflicts=ChartEditing.ConflictingNoteGroups(doc.Notes);
            }
            return noteConflicts;
        }
        IEnumerable<(Vector2 point,int count)> ViewportConflicts(Rect canvas)
        {
            foreach(var group in NoteConflicts())
            {
                if(!chartScene.NoteVisible(group[0]))continue;
                var point=chartScene.Project(chartScene.NotePosition(group[0]),canvas);
                if(point.z>0&&canvas.Contains(point))yield return (point,group.Length);
            }
        }
        Note CycleNote(IEnumerable<Note> candidates,Vector2 mouse,string context,bool cycle=true)
        {
            var notes=candidates.Distinct().ToArray();
            if(notes.Length==0){if(cycle)selectionCycle.Choose(Array.Empty<string>(),mouse,context);return null;}
            if(!cycle)return notes.FirstOrDefault(n=>selected.Contains(n.Id))??notes[0];
            int index=selectionCycle.Choose(notes.Select(n=>n.Id).ToArray(),mouse,context);
            return notes[index];
        }
        int CycleStage(Vector2 mouse,Rect canvas)
        {
            var hits=chartScene.PickStages(mouse,canvas);
            int index=selectionCycle.Choose(hits.Select(i=>i.ToString()).ToArray(),mouse,"背景");
            return index<0?-1:hits[index];
        }
        void DrawOverlapBarriers(IEnumerable<(Vector2 point,int count)> points,Rect clip,float size)
        {
            if(Event.current.type!=EventType.Repaint)return;
            var groups=points.ToArray();
            if(groups.Length==0)return;
            if(!overlapBarrier)
            {
                overlapBarrier=new Texture2D(48,48,TextureFormat.RGBA32,false)
                {name="Overlapping note barrier",hideFlags=HideFlags.HideAndDontSave,filterMode=FilterMode.Bilinear};
                overlapBarrier.SetPixels32(NoteOverlapLayout.BarrierPixels(48));overlapBarrier.Apply(false,true);
            }
            GUI.BeginClip(clip);
            foreach(var group in groups)
            {
                Vector2 center=group.point-clip.position;
                var rect=new Rect(center.x-size*.5f,center.y-size*.5f,size,size);
                GUI.DrawTexture(rect,overlapBarrier);
                GUI.Label(new Rect(rect.xMax+2,rect.y-6,44,18),group.count.ToString(),UiStyles.whiteMiniLabel);
            }
            GUI.EndClip();
        }
        ChartScene chartScene;
        Rect sceneCanvas;
        int previewRevision,nativeView,sceneTool;
        int dollyView=-1;
        float dollyTarget=65;
        float dollyReferenceDistance=65;
        bool dollyActive;
        void SetNativeView(int view)
        {
            if(nativeView==view)return;
            nativeDragging=false;navigationButton=-1;navigationKeys.Clear();navigationContextCandidate=false;
            if(GUIUtility.hotControl==scenePointerControl)GUIUtility.hotControl=0;
            dollyActive=false;dollyView=-1;
            if(chartScene?.Camera!=null&&view==2)
            {
                Vector3 center=chartScene.TrackPosition(cursor/1000);
                Vector3 offset=chartScene.Camera.transform.position-center;
                float distance=Math.Max(.1f,offset.magnitude);
                Vector3 forward=-offset.normalized;
                chartScene.Orbit=new Vector2(-Mathf.Asin(Mathf.Clamp(forward.y,-1,1))*Mathf.Rad2Deg,
                    Mathf.Atan2(forward.x,forward.z)*Mathf.Rad2Deg);
                chartScene.FocusScene(center,distance);
            }
            if(view!=0&&chartScene!=null)dollyReferenceDistance=chartScene.Distance;
            nativeView=view;chartScene?.InvalidatePreview();
        }
        void QueueViewportDolly(float wheel,bool stepped=false)
        {
            if(chartScene==null||wheel==0)return;
            if(!dollyActive||dollyView!=nativeView)
                dollyTarget=nativeView==0?chartScene.GameDistanceScale:chartScene.Distance;
            dollyView=nativeView;
            float maximum=nativeView==0?20:1000000;
            float reference=viewportZoom*(nativeView==0?1:dollyReferenceDistance);
            dollyTarget=stepped?ViewportInput.SteppedDollyTarget(dollyTarget,wheel,reference,.1f,maximum):
                ViewportInput.DollyTarget(dollyTarget,wheel,.1f,maximum);
            dollyActive=true;
        }
        void TickViewportDolly()
        {
            if(!dollyActive||chartScene==null)return;
            if(dollyView!=nativeView){dollyActive=false;return;}
            float current=nativeView==0?chartScene.GameDistanceScale:chartScene.Distance;
            float next=ViewportInput.DampDolly(current,dollyTarget,Time.unscaledDeltaTime);
            if(Math.Abs(Math.Log(next/dollyTarget))<.0005){next=dollyTarget;dollyActive=false;}
            if(nativeView==0)chartScene.GameDistanceScale=next;else chartScene.Distance=next;
        }
        bool editModels,nativeDragging;
        int navigationButton=-1;
        bool navigationContextCandidate,navigationAlt;
        float navigationSpeed=1;
        Vector2 navigationContextStart;
        readonly HashSet<KeyCode> navigationKeys=new HashSet<KeyCode>();
        Vector2 nativeLastMouse;
        [NonSerialized] Note placedNote;
        StageDocument gizmoDocument;
        int gizmoAxis=-1;
        readonly Dictionary<int,Texture2D> noteTextures=new Dictionary<int,Texture2D>();
        readonly Dictionary<int,Color32[]> arrowPixels=new Dictionary<int,Color32[]>();
        readonly Dictionary<(int sprite,int angle),Texture2D> arrowIcons=new Dictionary<(int sprite,int angle),Texture2D>();
        readonly Queue<(int sprite,int angle)> arrowIconOrder=new Queue<(int sprite,int angle)>();
        readonly Dictionary<int,Texture2D> noteOutlines=new Dictionary<int,Texture2D>();
        readonly Dictionary<int,Texture2D> hiddenNoteIcons=new Dictionary<int,Texture2D>();
        void DrawNoteOutline(Rect area,Note note)
        {
            if(Event.current.type!=EventType.Repaint)return;
            int id=note.HiddenType?1:unchecked((short)ChartDocument.U16(doc.Record(note),6));
            var sprite=chartScene?.NoteBodySprite(id);if(!sprite)return;
            int key=sprite.GetInstanceID();
            if(!noteOutlines.TryGetValue(key,out var image)||!image)
            {
                ArrowIcon(sprite,0);
                var pixels=arrowPixels[key];const int size=64,pad=5,width=size+pad*2;
                var result=new Color32[width*width];
                float Mask(int x,int y)
                {
                    if(x<0||x>=size||y<0||y>=size)return 0;
                    var c=pixels[y*size+x];return c.a/255f*Math.Max(c.r,Math.Max(c.g,c.b))/255f;
                }
                for(int y=0;y<width;y++)for(int x=0;x<width;x++)
                {
                    float outside=0,center=Mask(x-pad,y-pad);
                    for(int dy=-3;dy<=3;dy++)for(int dx=-3;dx<=3;dx++)
                        if(dx*dx+dy*dy<=9)outside=Math.Max(outside,Mask(x-pad+dx,y-pad+dy));
                    Color color=Color.Lerp(new Color(.05f,1,1),new Color(1,.18f,.7f),y/(float)width);
                    color.a=Mathf.Clamp01((outside-center)*4);result[y*width+x]=color;
                }
                image=new Texture2D(width,width,TextureFormat.RGBA32,false)
                {name="Note selection contour",hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};
                image.SetPixels32(result);image.Apply(false,true);noteOutlines[key]=image;
            }
            float margin=area.width*5/64;
            var old=GUI.color;GUI.color=Color.white;
            GUI.DrawTexture(new Rect(area.x-margin,area.y-margin,area.width+margin*2,area.height+margin*2),image);
            GUI.color=old;
        }
        Texture2D ArrowIcon(Sprite sprite,float degrees)
        {
            int id=sprite.GetInstanceID(),angle=((Mathf.RoundToInt(degrees)%360)+360)%360;
            var key=(id,angle);
            if(arrowIcons.TryGetValue(key,out var cached)&&cached)return cached;
            const int size=64;
            if(!arrowPixels.TryGetValue(id,out var pixels))
            {
                var source=sprite.texture;
                var target=RenderTexture.GetTemporary(source.width,source.height,0,RenderTextureFormat.ARGB32);
                var previous=RenderTexture.active;
                Texture2D readable=null;
                try
                {
                    Graphics.Blit(source,target);RenderTexture.active=target;
                    Rect rect=sprite.rect;
                    readable=new Texture2D((int)rect.width,(int)rect.height,TextureFormat.RGBA32,false);
                    readable.ReadPixels(rect,0,0);readable.Apply();
                    pixels=new Color32[size*size];
                    for(int y=0;y<size;y++)for(int x=0;x<size;x++)
                        pixels[y*size+x]=readable.GetPixelBilinear((x+.5f)/size,(y+.5f)/size);
                    arrowPixels[id]=pixels;
                }
                finally
                {
                    RenderTexture.active=previous;RenderTexture.ReleaseTemporary(target);
                    if(readable)Destroy(readable);
                }
            }
            var rotated=new Color32[size*size];
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                var source=ChartEditing.ArrowSourceOffset(new Vector2(x+.5f-size*.5f,y+.5f-size*.5f),angle);
                int sx=(int)Math.Floor(source.x+size*.5),sy=(int)Math.Floor(source.y+size*.5);
                if(sx>=0&&sx<size&&sy>=0&&sy<size)rotated[y*size+x]=pixels[sy*size+sx];
            }
            if(arrowIcons.Count>=128)
            {
                var oldest=arrowIconOrder.Dequeue();if(arrowIcons.TryGetValue(oldest,out var old)&&old)Destroy(old);
                arrowIcons.Remove(oldest);
            }
            var image=new Texture2D(size,size,TextureFormat.RGBA32,false)
            {name="Cached note direction",hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};
            image.SetPixels32(rotated);image.Apply(false,true);
            arrowIcons[key]=image;arrowIconOrder.Enqueue(key);return image;
        }
        void ReleaseArrowIcons()
        {
            if(overlapBarrier)Destroy(overlapBarrier);overlapBarrier=null;
            foreach(var image in arrowIcons.Values)if(image)Destroy(image);
            arrowIcons.Clear();arrowIconOrder.Clear();arrowPixels.Clear();
            foreach(var image in noteOutlines.Values)if(image)Destroy(image);noteOutlines.Clear();
            foreach(var image in hiddenNoteIcons.Values)if(image)Destroy(image);hiddenNoteIcons.Clear();
        }
        Texture2D NoteTexture(Note note)
        {
            int texture=note.HiddenType?1:unchecked((short)ChartDocument.U16(doc.Record(note),6));
            if(noteTextures.TryGetValue(texture,out var cached))return cached;
            string path=Path.Combine(libraryRoot,"NoteSprites/"+texture+"_0.png");
            Texture2D image=null;
            if(File.Exists(path)){image=new Texture2D(2,2,TextureFormat.RGBA32,false);image.hideFlags=HideFlags.HideAndDontSave;image.LoadImage(File.ReadAllBytes(path));}
            noteTextures[texture]=image;return image;
        }
        Color NoteTint(Note note)
        {
            if(note.HiddenType)return new Color(1,.525f,.09f,.85f);
            byte[] bytes=doc.Record(note);
            return new Color32(bytes[55],bytes[56],bytes[57],bytes[58]);
        }
        void DrawNoteIcon(Rect area,Note note,Color color)
        {
            int id=note.HiddenType?1:unchecked((short)ChartDocument.U16(doc.Record(note),6));
            if(id<0)return;
            Color previous=GUI.color;GUI.color=note.HiddenType?Color.white:color;
            var sprite=chartScene?.NoteBodySprite(id);
            if(sprite&&note.HiddenType)
            {
                if(Event.current.type==EventType.Repaint)GUI.DrawTexture(area,HiddenNoteIcon(sprite),ScaleMode.ScaleToFit,true);
            }
            else if(sprite)
            {
                Rect source=sprite.rect;var texture=sprite.texture;
                float scale=Mathf.Min(area.width/source.width,area.height/source.height);
                var target=new Rect(area.center.x-source.width*scale/2,area.center.y-source.height*scale/2,source.width*scale,source.height*scale);
                GUI.DrawTextureWithTexCoords(target,texture,new Rect(source.x/texture.width,source.y/texture.height,source.width/texture.width,source.height/texture.height));
            }
            else
            {
                var texture=NoteTexture(note);
                if(texture)GUI.DrawTexture(area,texture,ScaleMode.ScaleToFit,true);
            }
            GUI.color=previous;
            if(!note.HiddenType&&(note.Type==2||note.Type==10||note.Type==11))
            {
                var arrow=chartScene?.NoteArrowSprite(note.Type);
                if(arrow)
                {
                    previous=GUI.color;GUI.color=color;
                    if(Event.current.type==EventType.Repaint)
                    {
                        GUI.DrawTexture(area,ArrowIcon(arrow,(float)(chartScene.NoteArrowIconAngle(note))));
                        if(note.Type==11)
                            GUI.DrawTexture(area,ArrowIcon(arrow,(float)(chartScene.NoteArrowIconAngle(note)+180)));
                    }
                    GUI.color=previous;
                }
            }
        }
        internal static Color32[] HiddenNotePixels(Color32[] source,int size)
        {
            var result=new Color32[source.Length];
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                var pixel=source[y*size+x];
                Color color=Color.Lerp(new Color(1,.9f,.1f),new Color(1,.15f,.08f),y/(float)Math.Max(1,size-1));
                color.a=pixel.a/255f*Math.Max(pixel.r,Math.Max(pixel.g,pixel.b))/255f*.85f;
                result[y*size+x]=color;
            }
            return result;
        }
        Texture2D HiddenNoteIcon(Sprite sprite)
        {
            int id=sprite.GetInstanceID();
            if(hiddenNoteIcons.TryGetValue(id,out var image)&&image)return image;
            ArrowIcon(sprite,0);
            const int size=64;
            image=new Texture2D(size,size,TextureFormat.RGBA32,false)
            {name="Hidden note yellow red",hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};
            image.SetPixels32(HiddenNotePixels(arrowPixels[id],size));image.Apply(false,true);
            hiddenNoteIcons[id]=image;return image;
        }
        void DrawChartScene(Rect rect)
        {
            if(chartScene==null)chartScene=new ChartScene(transform);
            const float rowHeight=32;
            float viewHeight=rect.width-8<1250?rowHeight*2:rowHeight;
            float toolsHeight=(editSky||editEffects?0:ViewportMode==0||editRail?2:1)*rowHeight+viewHeight;
            UiDraw.DrawRect(new Rect(rect.x,rect.y,rect.width,toolsHeight),new Color(.1f,.11f,.12f));
            DrawViewportToolbar(new Rect(rect.x+4,rect.y+1,rect.width-8,viewHeight-2));
            if(ViewportMode==0||editRail)DrawTrackToolbar(new Rect(rect.x+4,rect.y+viewHeight+1,rect.width-8,rowHeight-2));
            if(editModels)DrawSceneToolbar(new Rect(rect.x+4,rect.y+viewHeight+1,rect.width-8,rowHeight-2));
            if(editCamera)DrawCameraToolbar(new Rect(rect.x+4,rect.y+viewHeight+1,rect.width-8,rowHeight-2));
            if(ViewportMode==0||editRail)
            {
                GUILayout.BeginArea(new Rect(rect.x+4,rect.y+viewHeight+rowHeight+1,rect.width-8,rowHeight-2));
                using(new GUILayout.HorizontalScope(UiStyles.toolbar))
                {
                    DrawSnapControls();
                    DrawFocusControls(rect.width);
                    if(GUILayout.Button(new GUIContent("小节圈","设置圆环相对音符的大小与颜色"),UiStyles.toolbarButton,GUILayout.Width(60)))
                    {showGuideSettings=true;showInspector=true;tab=editRail?2:0;}
                }
                GUILayout.EndArea();
            }
            var available=new Rect(rect.x,rect.y+toolsHeight,rect.width,Math.Max(1,rect.height-toolsHeight));
            var canvas=ViewportInput.FitAspect(available,viewportAspectMode);
            Color bars=new Color(.035f,.038f,.042f);
            UiDraw.DrawRect(new Rect(available.x,available.y,canvas.x-available.x,available.height),bars);
            UiDraw.DrawRect(new Rect(canvas.xMax,available.y,available.xMax-canvas.xMax,available.height),bars);
            UiDraw.DrawRect(new Rect(canvas.x,available.y,canvas.width,canvas.y-available.y),bars);
            UiDraw.DrawRect(new Rect(canvas.x,canvas.yMax,canvas.width,available.yMax-canvas.yMax),bars);
            sceneCanvas=canvas;
            if(chartScene.Camera!=null&&chartScene.Error==null)DrawNoteSelectionActions(canvas);
            // GUI controls must receive their captured MouseUp before filtering scene input.
            var e=Event.current;var previous=e.type;
            var sceneEvent=ViewportInput.SceneEvent(previous,GUIUtility.hotControl,scenePointerControl);
            bool blocked=sceneEvent!=previous;
            if(blocked)e.type=sceneEvent;
            try{DrawChartCanvas(canvas);}
            finally{if(blocked)e.type=previous;}
        }
        void DrawChartCanvas(Rect canvas)
        {
            var e=Event.current;
            if(e.type==EventType.MouseDown&&canvas.Contains(e.mousePosition))musicNoteFocus=eventFocus=false;
            if(e.type==EventType.Repaint&&chartScene.Camera==null)
                SyncChartScene(canvas);
            if(chartScene.Error!=null)
            {
                GUI.Label(new Rect(canvas.x+15,canvas.y+15,canvas.width-30,60),"原版画面载入失败："+chartScene.Error,UiStyles.wordWrappedLabel);
                return;
            }
            if(chartScene.Camera==null)return;
            if(e.type==EventType.Layout)return;
            DrawNoteMovementPlane(canvas);
            if(e.type==EventType.ScrollWheel&&canvas.Contains(e.mousePosition))
            {if(!noteMarquee&&!viewportNoteDrag)QueueViewportDolly(e.delta.y,true);e.Use();return;}
            if(HandleWorkflowTransform(canvas))return;
            chartScene.SelectNotes(selected);
            DrawPlayGuides(canvas);
            if(editRail&&visibleRail&&visibleGizmos)DrawRailEditHandles(canvas);
            if(visibleNotes&&visibleGizmos&&ViewportMode==0)
                DrawOverlapBarriers(ViewportConflicts(canvas),canvas,32);
            if(HandleNotePlacement(canvas))return;
            if(editRail&&visibleRail&&visibleGizmos&&HandleRailViewport(canvas))return;
            if(editCamera&&visibleGizmos)
            {
                if(DrawCameraTimeMarkers(canvas))return;
                if(visibleGizmos)DrawCameraGizmo(canvas);
                if(HandleCameraInput(canvas))return;
            }
            if(!playing&&visibleNotes&&ViewportMode==0)DrawNoteTailHandles(canvas);
            if(visibleNotes&&ViewportMode==0&&HandleNoteMarquee(canvas))return;
            if(visibleNotes&&ViewportMode==0&&DragViewportNote(canvas))return;
            if(editModels&&visibleStage&&visibleGizmos&&sceneTool!=3)DrawTransformHandles(canvas);
            else if(gizmoDocument==null)gizmoAxis=-1;
            if(modelMarquee)
            {Rect selection=ClipRect(ModelMarqueeRect(),canvas);UiDraw.DrawRect(selection,new Color(.3f,.7f,1,.15f));DrawBorder(selection,Color.cyan);}
            bool hover=canvas.Contains(e.mousePosition);
            double hitTime=cursor;Vector2 hitPoint=Vector2.zero;
            bool canPlace=hover&&visibleNotes&&visibleRail&&ViewportMode==0&&tool==1&&chartScene.PickTime(e.mousePosition,canvas,cursor,8000,out hitTime,out hitPoint);
            if(canPlace)
            {
                hitTime=Snap(hitTime);
                var p=chartScene.Project(chartScene.TrackPosition(hitTime/1000),canvas);
                var ghost=NewNote(hitTime,newType);
                DrawNoteIcon(new Rect(p.x-16,p.y-16,32,32),ghost,NoteTint(ghost)*new Color(1,1,1,.65f));
                GUI.Label(new Rect(p.x+20,p.y-12,160,22),FormatTime(hitTime),UiStyles.whiteLabel);
            }
            if(!string.IsNullOrEmpty(chartScene.Warning))
                GUI.Label(new Rect(canvas.x+8,canvas.yMax-22,canvas.width-16,20),chartScene.Warning,UiStyles.whiteMiniLabel);
            if(e.type==EventType.MouseDown&&hover)
            {
                GUI.FocusControl(null);
                eventFocus=musicNoteFocus=false;
                nativeLastMouse=e.mousePosition;
                if(e.button==1&&!e.alt&&nativeView==0&&(ViewportMode==0||editRail))
                {
                    if(editRail)
                    {
                        var menu=new UiMenu();
                        if(railHover>=0)
                        {
                            railSelection=railHover;railRangeAnchor=null;railSegmentSelected=railCurveTool=false;
                            menu.AddItem(new GUIContent("删除节点"),false,DeleteViewportRail);
                            menu.AddItem(new GUIContent("节点属性"),false,()=>{tab=2;showInspector=true;});
                            menu.AddItem(new GUIContent("轨迹形状"),false,RailShapeMenu);
                        }
                        else if(railSegmentHover>=0)
                        {
                            SelectRailSegment(railSegmentHover);
                            menu.AddItem(new GUIContent("轨迹形状"),false,RailShapeMenu);
                            menu.AddItem(new GUIContent("线段中间插点"),false,InsertSelectedRail);
                        }
                        if(chartScene.PickTime(e.mousePosition,canvas,cursor,8000,out double time,out _))
                        {
                            double captured=time;
                            menu.AddItem(new GUIContent("在这里插入节点"),false,()=>InsertViewportRail(captured));
                            menu.AddItem(new GUIContent("在这里添加变速点"),false,()=>AddRailSpeed(captured));
                        }
                        menu.ShowAsWheel();
                    }
                    else
                    {
                        var target=chartScene.PickNote(e.mousePosition,canvas);
                        ShowNoteWheel(target);
                    }
                    e.Use();return;
                }
                if(e.button==0&&e.alt&&nativeView==0&&ViewportMode==0)
                {
                    SampleNote(chartScene.PickNote(e.mousePosition,canvas));e.Use();return;
                }
                if(editModels&&e.button==0&&e.clickCount==2&&!e.alt&&visibleStage)
                {
                    int index=chartScene.PickStage(e.mousePosition,canvas);
                    if(index>=0){SelectStage(index);FrameStage();}
                    e.Use();return;
                }
                if(e.button==1&&editModels&&!e.alt)
                {
                    navigationContextStart=e.mousePosition;navigationContextCandidate=true;
                }
                if(e.button==1||e.button==2||e.alt||(editModels&&sceneTool==3&&e.button==0))
                {
                    if(editCamera&&nativeView==0){e.Use();return;}
                    if(nativeView==0)SetNativeView(2);
                    nativeDragging=true;navigationAlt=e.alt;GUIUtility.hotControl=scenePointerControl;
                    navigationButton=editModels&&sceneTool==3&&e.button==0&&!e.alt?2:e.button;
                    e.Use();return;
                }
                if(e.button!=0)return;
                if(editModels)
                {
                    if(gizmoAxis>=0&&stageSelection>=0)
                    {
                        BeginModelGizmo(e.mousePosition);
                        GUIUtility.hotControl=scenePointerControl;
                    }
                    else
                    {
                        int index=visibleStage?CycleStage(e.mousePosition,canvas):-1;
                        bool additive=e.control||e.command||e.shift;
                        SelectStage(index,additive);
                        if(index<0)
                        {modelMarquee=true;modelMarqueeStart=modelMarqueeEnd=e.mousePosition;GUIUtility.hotControl=scenePointerControl;}
                        if(stageSelection>=0){tab=4;showInspector=true;focusPreview=false;stageKey=-1;}
                    }
                }
                else if(ViewportMode==0&&visibleNotes)
                {
                    Note tail=doc.Notes.Where(n=>CanResizeNoteTail(n)&&chartScene.NoteVisible(n)).FirstOrDefault(n=>{
                        Vector3 p=chartScene.Project(chartScene.TrackPosition(doc.NoteEnd(n)/1000),canvas);
                        return p.z>chartScene.Camera.nearClipPlane&&canvas.Contains(p)&&Vector2.Distance(e.mousePosition,p)<12;
                    });
                    if(tail!=null&&tool!=2)
                    {BeginViewportNote(tail,true,e.mousePosition);e.Use();return;}
                    var hits=chartScene.PickNotes(e.mousePosition,canvas);
                    var groupAnchor=!e.shift&&!e.control&&!e.command&&tool!=2?NoteGroupDragAnchor(hits):null;
                    var hit=groupAnchor??CycleNote(hits,e.mousePosition,"游玩",
                        !e.shift&&!e.control&&!e.command&&tool!=2);
                    if(tool==2&&hit!=null)Change(()=>{doc.Notes.Remove(hit);selected.Remove(hit.Id);});
                    else if(hit!=null)
                    {
                        timelineWheel.Active=false;
                        if(groupAnchor==null&&!e.shift&&!e.control&&!e.command&&(hits.Length>1||!selected.Contains(hit.Id)))selected.Clear();
                        if(!selected.Add(hit.Id)&&(e.shift||e.control||e.command))selected.Remove(hit.Id);
                        if(e.clickCount==2){tab=0;showInspector=true;focusPreview=false;}
                        if(selected.Contains(hit.Id))BeginViewportNote(hit,false,e.mousePosition);
                    }
                    else if(tool==1&&canPlace)
                    {
                        BeginNotePlacement(hitTime,e.mousePosition);
                    }
                    else
                    {
                        Stop();
                        timelineWheel.Active=false;
                        marqueeBeforeSelection=new HashSet<string>(selected);
                        marqueeSelection=e.shift||e.control||e.command?new HashSet<string>(selected):new HashSet<string>();
                        selected.Clear();foreach(var id in marqueeSelection)selected.Add(id);
                        noteMarquee=true;marqueeStart=marqueeEnd=e.mousePosition;
                        GUIUtility.hotControl=scenePointerControl;
                    }
                }
                e.Use();
            }
            if(e.type==EventType.MouseDrag)
            {
                Vector2 delta=e.mousePosition-nativeLastMouse;
                if(nativeDragging)
                {
                    if(Vector2.Distance(e.mousePosition,navigationContextStart)>4)navigationContextCandidate=false;
                    if(navigationButton==2)
                    {if(nativeView==1)chartScene.MoveScene(new Vector3(-delta.x,delta.y,0)*chartScene.Distance/Math.Max(100,canvas.height));}
                    else if(navigationButton==1&&navigationAlt)QueueViewportDolly((delta.x+delta.y)*.08f);
                    else chartScene.LookScene(new Vector2(navigationButton==0?-delta.y:delta.y,delta.x)*.35f,nativeView==2||navigationButton==0);
                    e.Use();
                }
                else if(modelMarquee){modelMarqueeEnd=e.mousePosition;e.Use();}
                else if(gizmoDocument!=null)
                {
                    DragModelGizmo(e.mousePosition,canvas,sceneSnap||e.control||e.command);e.Use();
                }
                nativeLastMouse=e.mousePosition;
            }
            if(e.type==EventType.MouseUp)
            {
                if(e.button==1&&navigationContextCandidate&&editModels&&hover)
                {StageContextMenu(visibleStage?chartScene.PickStage(e.mousePosition,canvas):-1);e.Use();}
                navigationContextCandidate=false;
                if(gizmoDocument!=null)
                {
                    CommitModelGizmo();e.Use();
                }
                if(modelMarquee){FinishModelMarquee(canvas);e.Use();}
                if(placedNote!=null)SetDirty(true);
                nativeDragging=false;navigationButton=-1;navigationKeys.Clear();placedNote=null;
                if(GUIUtility.hotControl==scenePointerControl)GUIUtility.hotControl=0;
            }
        }
        void ApplyGizmoPreview()
        {
            ApplyModelGizmo();
        }
        void SyncChartScene(Rect canvas)
        {
            EnsureRailControls();
            chartScene.Ensure(doc,libraryRoot,previewRevision);
            if(chartScene.Error!=null)return;
            chartScene.SetAnimationPreview(AnimationPreviewActive?(double?)(AnimationTime/1000):null,
                Enumerable.Empty<int>(),
                false,false,false);
            chartScene.FreeCamera=nativeView!=0;
            chartScene.FollowAvatar=nativeView==2;
            chartScene.CameraAuthoring=editCamera;
            DisplayWindow(out double displayFrom,out double displayTo);
            chartScene.SetDisplayWindow(displayRangeMode!=0,displayFrom,displayTo,displayRangeMode==1);
            chartScene.AuthoringNotes=!playing;
            if(Isolating&&((editRail&&isolatedRailFirst==null)||(ViewportMode==0&&isolatedRailFirst!=null)))
                ClearFocusIsolation();
            FocusWindow(out double focusStart,out double focusEnd);
            chartScene.SetEditFocus(EditFocusActive,focusStart,focusEnd,selected,isolatedNotes,
                EditFocusActive&&Isolating,placedNote?.Id??(viewportNoteDrag?viewportNoteId:null),
                focusCompactArrows,focusDimBackground);
            chartScene.ShowBeatGuides=showBeatGuides&&(ViewportMode==0||editRail);
            chartScene.ShowRail=visibleRail;chartScene.ShowStage=visibleStage;chartScene.ShowSky=visibleSky;
            chartScene.ShowBackground=visibleBackground;chartScene.ShowNotes=visibleNotes&&!editRail&&!editCamera;
            chartScene.ShowParticles=visibleParticles&&!(EditFocusActive&&focusDimBackground);chartScene.ShowAvatar=visibleAvatar;
            chartScene.ShowHitEffects=visibleHitEffects;
            chartScene.ViewZoom=viewportZoom;
            chartScene.AvatarScale=avatarScale;
            chartScene.ShowBeatGuides&=visibleGizmos;
            chartScene.HiddenModels=hiddenStage;chartScene.IsolatedModels=isolatedStage;
            chartScene.GuideBeatStep=GridBeatStep;
            chartScene.Spectrum=music?.Spectrum;
            chartScene.SetViewport(canvas,SceneSurface.Scale);
            chartScene.Update(cursor/1000,canvas.width/canvas.height);
            ApplyGizmoPreview();
            chartScene.SelectModels(editModels?stageSelected:Enumerable.Empty<int>());
        }
        bool SceneNavigationInput(Event e)
        {
            if(e.type==EventType.KeyUp){navigationKeys.Remove(e.keyCode);return false;}
            if(!nativeDragging||navigationButton!=1||navigationAlt||e.type!=EventType.KeyDown||UiInput.editingTextField||e.control||e.command)return false;
            switch(e.keyCode)
            {
                case KeyCode.W:case KeyCode.S:case KeyCode.A:case KeyCode.D:case KeyCode.Q:case KeyCode.E:
                case KeyCode.LeftShift:case KeyCode.RightShift:navigationContextCandidate=false;navigationKeys.Add(e.keyCode);return true;
                default:return false;
            }
        }
        void TickSceneNavigation()
        {
            if(!Application.isFocused){nativeDragging=false;navigationButton=-1;navigationKeys.Clear();return;}
            if(!nativeDragging||navigationButton!=1||navigationAlt||chartScene==null||nativeView!=1)return;
            Vector3 delta=new Vector3((navigationKeys.Contains(KeyCode.D)?1:0)-(navigationKeys.Contains(KeyCode.A)?1:0),
                (navigationKeys.Contains(KeyCode.E)?1:0)-(navigationKeys.Contains(KeyCode.Q)?1:0),
                (navigationKeys.Contains(KeyCode.W)?1:0)-(navigationKeys.Contains(KeyCode.S)?1:0));
            float speed=Mathf.Max(1,chartScene.Distance*.4f)*navigationSpeed;
            if(navigationKeys.Contains(KeyCode.LeftShift)||navigationKeys.Contains(KeyCode.RightShift))speed*=4;
            chartScene.MoveScene(delta.normalized*speed*Mathf.Min(Time.unscaledDeltaTime,.05f));
        }
    }
}
