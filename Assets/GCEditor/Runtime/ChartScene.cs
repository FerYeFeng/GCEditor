using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GCEditor.Native;
using GCEditor.SceneUI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GCEditor
{
    sealed partial class ChartScene : IDisposable
    {
        sealed class ReimuAvatarVisual : IDisposable
        {
            internal readonly GameObject Root;
            readonly Texture2D texture;
            readonly Material material;
            readonly Sprite[] frames;
            readonly SpriteRenderer renderer;
            int lastFrame=-1;
            internal ReimuAvatarVisual(WindowsArchive models,Transform parent)
            {
                Root=new GameObject("博丽灵梦");
                Root.layer=parent.gameObject.layer;Root.transform.SetParent(parent,false);
                try
                {
                    texture=WindowsEffectCatalog.DecodeAtx(models.Get("PT_reimu_2d.atx"));
                    texture.filterMode=FilterMode.Point;
                    if(texture.width!=128||texture.height!=32)
                        throw new InvalidDataException("博丽灵梦角色图集尺寸无效。");
                    frames=new Sprite[4];
                    for(int i=0;i<frames.Length;i++)
                        frames[i]=Sprite.Create(texture,new Rect(i*32,0,32,32),new Vector2(.5f,.5f),100);
                    material=new Material(Shader.Find("GrooveCoaster/Native Sprite"));
                    material.SetFloat("_ZTest",(float)UnityEngine.Rendering.CompareFunction.Always);
                    renderer=Root.AddComponent<SpriteRenderer>();
                    renderer.sharedMaterial=material;renderer.sortingOrder=20;
                    renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                    renderer.receiveShadows=false;
                }
                catch {Dispose();throw;}
            }
            internal void Sample(float phase)
            {
                int frame=Mathf.FloorToInt(Mathf.Repeat(phase,1)*frames.Length);
                if(lastFrame==frame)return;
                renderer.sprite=frames[frame];lastFrame=frame;
            }
            public void Dispose()
            {
                if(Root)Object.DestroyImmediate(Root);
                if(frames!=null)foreach(var frame in frames)if(frame)Object.DestroyImmediate(frame);
                if(material)Object.DestroyImmediate(material);
                if(texture)Object.DestroyImmediate(texture);
            }
        }
        sealed class Marker : IDisposable
        {
            public Note Source;
            public Chart.Event Event;
            public WindowsNoteMotion Motion;
            public WindowsProgramVisual Body, Arrow, Back, End;
            public WindowsProgramVisual Hit, SecondHit, Release;
            public readonly List<WindowsProgramVisual> Trails=new List<WindowsProgramVisual>();
            public readonly List<WindowsSustainPath.Sample> SustainPath=new List<WindowsSustainPath.Sample>();
            public int SustainPathVersion=-1;
            public bool FeedbackInitialized;
            public WindowsHoldRibbon Hold;
            public WindowsScratchRibbon Scratch;
            public WindowsSlideHoldRibbon Slide;
            public WindowsDualHoldRibbon Dual;
            public WindowsBeatChain Beat;
            public Vector3 Position;
            public bool Visible;
            public int DirectionVersion=-1;
            public float DirectionAngle;
            public void Dispose()
            { Body?.Dispose();Arrow?.Dispose();Back?.Dispose();End?.Dispose();
                Hit?.Dispose();SecondHit?.Dispose();Release?.Dispose();foreach(var trail in Trails)trail.Dispose();
                Hold?.Dispose();Scratch?.Dispose();Slide?.Dispose();Dual?.Dispose();Beat?.Dispose(); }
        }
        readonly Transform parent;
        struct CameraView
        {
            readonly Vector3 position;
            readonly Quaternion rotation;
            readonly Matrix4x4 projection;
            readonly float near,far,fieldOfView,size,aspect;
            readonly bool orthographic;
            internal CameraView(Camera camera)
            {
                position=camera.transform.position;rotation=camera.transform.rotation;
                projection=camera.projectionMatrix;
                near=camera.nearClipPlane;far=camera.farClipPlane;
                fieldOfView=camera.fieldOfView;size=camera.orthographicSize;
                aspect=camera.aspect;orthographic=camera.orthographic;
            }
            internal void Apply(Camera camera)
            {
                camera.transform.SetPositionAndRotation(position,rotation);
                camera.nearClipPlane=near;camera.farClipPlane=far;
                camera.fieldOfView=fieldOfView;camera.orthographicSize=size;
                camera.aspect=aspect;camera.orthographic=orthographic;
                camera.projectionMatrix=projection;
            }
        }
        GameObject worldRoot;
        Camera worldCamera;
        Chart chart;
        ChartDocument document;
        int revision=-1;
        int directionVersion;
        string resourceRoot;
        double cursorMilliseconds;
        WindowsArchive models,skinArchive,effectArchive;
        WindowsEffectCatalog skin,effects;
        WindowsEffectTables tables;
        ReimuAvatarVisual avatar;
        GameObject noteRoot;
        StageBackground stage;
        MeshRenderer[] stagePickRenderers;
        readonly Dictionary<Mesh,ScenePicking.MeshGeometry> stagePickMeshes=new Dictionary<Mesh,ScenePicking.MeshGeometry>();
        readonly Dictionary<int,Renderer[]> stageBoundsRenderers=new Dictionary<int,Renderer[]>();
        StageColorBackground background;
        SkyEnvironmentVisual skyEnvironment;
        public float[] Spectrum;
        WindowsRail rail;
        WindowsStageOverlay overlay;
        WindowsStageParticles particles;
        NativeCamera authoredCamera;
        Material sustain;
        GameObject railRoot;
        Mesh beatGuideMesh;
        Material beatGuideMaterial;
        readonly List<Vector3> beatGuideVertices=new List<Vector3>();
        readonly List<Color> beatGuideColors=new List<Color>();
        readonly List<int> beatGuideIndices=new List<int>();
        public readonly List<(double beat,Vector3 point,bool measure)> BeatGuides=new List<(double,Vector3,bool)>();
        public bool ShowBeatGuides=true;
        public double GuideBeatStep=4;
        readonly List<Marker> markers=new List<Marker>();
        readonly Dictionary<string,Marker> markerById=new Dictionary<string,Marker>();
        readonly HashSet<string> selectedNoteIds=new HashSet<string>();
        bool noteSelectionReady;
        readonly HashSet<string> visibleNoteIds=new HashSet<string>();
        Vector3[] points;
        bool sortedTrack;
        (int time,int bpm)[] tempos;
        public Camera Camera => worldCamera;
        public GameObject Root=>worldRoot;
        public string Error {get;private set;}
        public string Warning {get;private set;}
        public int ModelCount=>stage?.ModelCount??0;
        public int NoteCount=>markers.Count;
        public bool ShowStage=true,ShowNotes=true,ShowParticles=true,ShowHidden=true;
        public bool ShowRail=true,ShowBackground=true,ShowSky=true,ShowAvatar=true;
        public ISet<int> HiddenModels,IsolatedModels;
        readonly HashSet<int> animationModels=new HashSet<int>();
        double? animationSeconds;
        internal double AvatarSeconds(double songSeconds)=>animationSeconds??songSeconds;
        bool animationCamera,animationSky,animationEffects;
        public void SetAnimationPreview(double? seconds,IEnumerable<int> models,bool camera,bool sky,bool effects)
        {
            if(animationSeconds!=seconds||animationCamera!=camera||animationSky!=sky||animationEffects!=effects||!animationModels.SetEquals(models))
            {
                animationSeconds=seconds;animationCamera=camera;animationSky=sky;animationEffects=effects;
                animationModels.Clear();animationModels.UnionWith(models);InvalidatePreview();
            }
        }
        bool frameCached,lastAuthoring;
        double lastSeconds,lastGuideStep;
        float lastAspect,lastDistance,lastGameDistanceScale;
        Vector2 lastOrbit,lastPan;
        Vector3 lastPivot,lastCameraPosition;
        Quaternion lastCameraRotation;
        int lastFlags;
        Rect lastViewport;
        public void InvalidatePreview()=>frameCached=false;
        public void RefreshStage(StageDocument scene,ChartDocument owner,int version)
        {
            if(document==owner&&Error==null&&revision==version-1&&stage!=null&&stage.RefreshDocument(scene))
            {revision=version;InvalidatePreview();}
        }
        public void RefreshAnimation(ChartDocument owner,int version,bool modelsChanged,bool cameraChanged)
        {
            if(document!=owner||Error!=null||revision!=version-1)return;
            // Other event tables need their native readers rebuilt by Ensure.
            if(!modelsChanged&&!cameraChanged){InvalidatePreview();return;}
            if(modelsChanged&&(stage==null||!stage.RefreshDocument(StageDocument.Read(owner))))return;
            if(cameraChanged)RefreshCamera(owner.Sections[4]);
            revision=version;InvalidatePreview();
        }
        int VisibilityFlags=>(ShowStage?1:0)|(ShowNotes?2:0)|(ShowParticles?4:0)|(ShowRail?8:0)|
            (ShowBackground?16:0)|(ShowSky?32:0)|(ShowAvatar?64:0)|(ShowBeatGuides?128:0)|
            (FreeCamera?256:0)|(LockView?512:0)|(ShowHidden?1024:0)|(ShowHitEffects?2048:0)|(FollowAvatar?4096:0)|
            (CameraAuthoring?8192:0);
        public bool ShowHitEffects;
        public bool FreeCamera;
        public bool FollowAvatar;
        public bool CameraAuthoring;
        public float GameDistanceScale=1;
        bool displayLimited,displayGameDefault;
        double displayFrom,displayTo;
        public void SetDisplayWindow(bool limited,double from,double to,bool gameDefault=false)
        {
            if(displayLimited==limited&&displayGameDefault==gameDefault&&(!limited||displayFrom==from&&displayTo==to))return;
            displayLimited=limited;displayGameDefault=gameDefault;displayFrom=from;displayTo=to;InvalidatePreview();
        }
        bool NoteInDisplay(Note note)=>!displayLimited||
            ViewportFocus.Overlaps(note.Time,document.NoteEnd(note),displayFrom,displayTo);
        public bool LockView,AuthoringNotes;
        public bool FocusEnabled {get;private set;}
        double focusFrom,focusTo;
        bool focusCompact,focusDim,focusIsolated;
        string focusPinned;
        readonly HashSet<string> focusSelected=new HashSet<string>(),focusNotes=new HashSet<string>();
        public void SetEditFocus(bool enabled,double from,double to,IEnumerable<string> selection,
            IEnumerable<string> isolated,bool isolate,string pinned,bool compact,bool dim)
        {
            if(FocusEnabled==enabled&&focusFrom==from&&focusTo==to&&focusIsolated==isolate&&focusPinned==pinned&&
                focusCompact==compact&&focusDim==dim&&focusSelected.SetEquals(selection)&&focusNotes.SetEquals(isolated))return;
            FocusEnabled=enabled;focusFrom=from;focusTo=to;focusIsolated=isolate;focusPinned=pinned;
            focusCompact=compact;focusDim=dim;
            focusSelected.Clear();focusSelected.UnionWith(selection);
            focusNotes.Clear();focusNotes.UnionWith(isolated);InvalidatePreview();
        }
        public bool NoteInFocus(Note note)
            =>!FocusEnabled||!focusIsolated||note.Id==focusPinned||focusNotes.Contains(note.Id);
        internal void RailEditWindow(out double from,out double to)
        {
            from=0;to=document.Length;
            if(FocusEnabled&&focusIsolated)
            {from=Math.Max(0,focusFrom);to=Math.Min(document.Length,focusTo);}
            if(displayLimited){from=Math.Max(from,displayFrom);to=Math.Min(to,displayTo);}
        }
        float viewZoom=1,appliedViewZoom=1;
        public float ViewZoom
        {
            get=>viewZoom;
            set
            {
                if(float.IsNaN(value)||float.IsInfinity(value))return;
                float next=Mathf.Clamp(value,.5f,4);
                if(viewZoom==next)return;
                viewZoom=next;InvalidatePreview();
            }
        }
        internal static Matrix4x4 ZoomProjection(Matrix4x4 projection,float factor)
        {
            for(int column=0;column<4;column++)
            {projection[0,column]*=factor;projection[1,column]*=factor;}
            return projection;
        }
        float noteScale=2;
        public float NoteScale
        {
            get=>noteScale;
            set
            {
                if(float.IsNaN(value)||float.IsInfinity(value)||value<=0||noteScale==value)return;
                noteScale=value;InvalidatePreview();
            }
        }
        float avatarScale=2;
        public float AvatarScale
        {
            get=>avatarScale;
            set
            {
                if(float.IsNaN(value)||float.IsInfinity(value))return;
                float next=Mathf.Clamp(value,.5f,4);
                if(avatarScale==next)return;
                avatarScale=next;InvalidatePreview();
            }
        }
        public Vector2 Orbit=new Vector2(30,30),Pan;
        public float Distance=65;
        public Vector3 ScenePivot {get;private set;}
        bool scenePivotReady;
        public void FocusScene(Vector3 center,float distance)
        {ScenePivot=center;Distance=Mathf.Clamp(distance,.1f,1000000);Pan=Vector2.zero;scenePivotReady=true;}
        public void MoveScene(Vector3 localDelta)
        {
            if(!scenePivotReady&&Camera)FocusScene(Camera.transform.position+Camera.transform.forward*Distance,Distance);
            ScenePivot+=Quaternion.Euler(Orbit.x,Orbit.y,0)*localDelta;
        }
        public void LookScene(Vector2 delta,bool orbit)
        {
            var before=Quaternion.Euler(Orbit.x,Orbit.y,0);
            Orbit=new Vector2(Mathf.Clamp(Orbit.x+delta.x,-89.5f,89.5f),Orbit.y+delta.y);
            if(!orbit)ScenePivot+=(Quaternion.Euler(Orbit.x,Orbit.y,0)*Vector3.forward-before*Vector3.forward)*Distance;
        }
        public int StageSelection=-1;
        public ChartScene(Transform parent=null){this.parent=parent;}
        public int[] SkinTextures=>skin?.TextureIndices.OrderBy(i=>i).ToArray()??Array.Empty<int>();
        public int[] EffectPrograms=>tables==null?Array.Empty<int>():Enumerable.Range(0,tables.Fect.Count).ToArray();
        public int[] ParticlePrograms=>tables==null?Array.Empty<int>():Enumerable.Range(0,tables.CData.Count).ToArray();
        public bool CanPreviewEffect(int id,bool common=false)=>tables?.CanPreviewProgram(id,common)==true;
        public int EffectFrames(int id,bool common=false)
        {try{return tables?.ReadProgram(id,common).DurationFrames??0;}catch{return 0;}}
        public Sprite SkinSprite(int id)
        {return skin!=null&&skin.TryLoadFrames(id,out var frames)?frames.FirstOrDefault():null;}
        public Sprite NoteBodySprite(int texture)=>texture<0||tables==null?null:SkinSprite(tables.SpriteTable(3,WindowsNoteTexture.Offset(6,texture)));
        public int[] NoteTextureReferences(byte[] note,int slot)
        {
            if(tables==null||skin==null)return Array.Empty<int>();
            int program=WindowsNoteTexture.Program(note,slot);
            if(program<0||program>=tables.Fect.Count)return Array.Empty<int>();
            try
            {
                int basis=tables.SpriteTable(program);
                return skin.TextureIndices.Select(id=>WindowsNoteTexture.Reference(slot,id,basis))
                    .Where(id=>id>=0&&id<=short.MaxValue).OrderBy(id=>id).ToArray();
            }
            catch(InvalidDataException){return Array.Empty<int>();}
        }
        public Sprite NoteStyleSprite(byte[] note,int slot,int reference)
        {
            if(reference<0||tables==null)return null;
            int program=WindowsNoteTexture.Program(note,slot);
            if(program<0||program>=tables.Fect.Count)return null;
            try{return SkinSprite(tables.SpriteTable(program,WindowsNoteTexture.Offset(slot,reference)));}
            catch(InvalidDataException){return null;}
        }
        public Sprite NoteArrowSprite(int type)=>tables==null?null:SkinSprite(tables.SpriteTable(39,type==10?10:0));
        public double NoteArrowIconAngle(Note note)=>NoteDirectionAngle(note)+(tables?.SpriteRotation(39)??-90);
        public byte[] CameraKey(double seconds)
        {
            Vector3 eye=Camera.transform.position,target;
            if(FreeCamera)target=eye+Camera.transform.forward*Distance;
            else authoredCamera.Sample(seconds,out _,out target,out _,out _);
            return CameraEditing.CaptureView(eye,target,Camera.transform.up,Camera.orthographic,(int)(seconds*1000));
        }
        public void AuthoredCamera(double seconds,out Vector3 eye,out Vector3 target,out Vector3 up,out float perspective)
            =>authoredCamera.Sample(seconds,out eye,out target,out up,out perspective);
        public double NoteDirectionAngle(Note note)
        {
            if(authoredCamera==null||document==null||!NotePlacement.Directional(note.Type))return note.Yaw;
            var entry=Chart.ReadEvent(document.Record(note),0,500,0);
            var motion=new WindowsNoteMotion(entry);
            motion.SampleDirectionGuide(TrackPosition(entry.Seconds),out var anchor,out var origin);
            authoredCamera.Sample(entry.Seconds,out var eye,out var target,out var up,out float perspective);
            var direction=WindowsNoteDirection.Project(anchor,origin,eye,target,up,perspective);
            return (Math.Atan2(direction.x,direction.y)*180/Math.PI+360)%360;
        }
        public void SetNoteDirectionAngle(Note note,double angle)
        {
            if(authoredCamera==null||document==null||!NotePlacement.Directional(note.Type)){note.Yaw=(angle%360+360)%360;return;}
            var record=document.Record(note);
            // Native flicks need a nonzero guide arm even when their body is stationary.
            if(note.Type!=10&&ChartDocument.F(record,25)==0)
            {ChartDocument.PutF(record,25,1);note.Raw=record;}
            double before=NoteDirectionAngle(note);
            double seconds=Math.Round(note.Time)/1000;
            authoredCamera.Sample(seconds,out var eye,out var target,out var up,out float perspective);
            ChartEditing.SetViewDirection(note,angle-before,TrackPosition(seconds),eye,target,up,perspective);
        }
        public byte[] AuthoredCameraKey(double seconds)
        {
            authoredCamera.Sample(seconds,out var eye,out var target,out var sampledUp,out float perspective);
            var key=new byte[59];ChartDocument.PutI(key,0,(int)(seconds*1000));key[4]=4;key[5]=1;key[30]=(byte)(perspective>=.5f?1:0);
            Vector3 forward=(target-eye).normalized;
            Vector3 reference=Mathf.Abs(forward.x)+Mathf.Abs(Mathf.Abs(forward.y)-1)+Mathf.Abs(forward.z)<.001f?
                Vector3.back:Vector3.up;
            Vector3 right=-Vector3.Cross(forward,reference).normalized;
            Vector3 up=Vector3.Cross(forward,right).normalized;
            ChartDocument.PutF(key,55,-Vector3.SignedAngle(up,sampledUp,forward));
            ChartDocument.PutF(key,6,Vector3.Distance(eye,target));
            for(int axis=0;axis<3;axis++)
            {
                ChartDocument.PutF(key,31+axis*4,target[axis]*(axis==2?-1:1));
                ChartDocument.PutF(key,43+axis*4,eye[axis]*(axis==2?-1:1));
            }
            return key;
        }
        public string[] ModelNames()
        {
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(models!=null)foreach(string name in models.Names)
                if(name.EndsWith(".tumo",StringComparison.OrdinalIgnoreCase))names.Add(Path.GetFileNameWithoutExtension(name));
            string folder=document?.ModelDirectory;
            var dirs=ResolveModelDirectories(resourceRoot,document?.SourcePath,ref folder)
                ??new[]{Path.Combine(resourceRoot,folder??"StageModels"),Path.Combine(resourceRoot,"StageModels")};
            foreach(string dir in dirs.Where(Directory.Exists))
                foreach(string file in Directory.GetFiles(dir,"*.tumo"))names.Add(Path.GetFileNameWithoutExtension(file));
            return names.ToArray();
        }
        internal byte[] ModelResource(string name)
        {
            if(string.IsNullOrEmpty(name)||name!=Path.GetFileName(name))throw new InvalidDataException("模型资源名无效");
            if(document.ImportedAssets.TryGetValue(name,out var bytes))return bytes;
            string folder=document.ModelDirectory;
            var dirs=ResolveModelDirectories(resourceRoot,document.SourcePath,ref folder)??
                new[]{Path.Combine(resourceRoot,folder??"StageModels"),Path.Combine(resourceRoot,"StageModels")};
            foreach(string dir in dirs)
            {
                string path=Path.Combine(dir,name);
                if(File.Exists(path))return File.ReadAllBytes(path);
            }
            if(models!=null&&models.TryGet(name,out bytes))return bytes;
            throw new FileNotFoundException("找不到模型资源："+name);
        }

        public void Ensure(ChartDocument doc,string root,int version)
        {
            if(document==doc&&revision==version&&resourceRoot==root)return;
            bool sameChart=document!=null&&document.SourcePath==doc.SourcePath&&document.SavePath==doc.SavePath;
            CameraView? lockedView=LockView&&sameChart&&Camera?new CameraView(Camera):(CameraView?)null;
            if(LockView&&!lockedView.HasValue)LockView=false;
            if(!sameChart)scenePivotReady=false;
            if(document!=doc||resourceRoot!=root)ReleaseModelThumbnails();
            DisposeScene(); document=doc; revision=version; Error=null; Warning=null;
            try
            {
                worldRoot=new GameObject("Chart world");
                if(parent)worldRoot.transform.SetParent(parent,false);
                if(resourceRoot!=root||skin==null)
                {
                    DisposeResources();resourceRoot=root;
                    models=WindowsArchive.Read(Path.Combine(root,"WindowsData/Model.aar"));
                    skinArchive=WindowsArchive.Read(Path.Combine(root,"WindowsData/Skin.aar"));
                    effectArchive=WindowsArchive.Read(Path.Combine(root,"WindowsData/Effect.aar"));
                    skin=new WindowsEffectCatalog(skinArchive,1);effects=new WindowsEffectCatalog(effectArchive);
                    tables=new WindowsEffectTables(effectArchive);
                }
                chart=Chart.Preview(doc.SerializeChart(),doc.Clip,doc.SerializeExtension());
                points=new Vector3[chart.Track.Length];
                for(int i=0;i<points.Length;i++)
                {
                    var p=chart.Track[i];var v=new Vector3(p.X,p.Y,-p.Z);
                    points[i]=Finite(v)?v:i>0?points[i-1]:Vector3.zero;
                }
                sortedTrack=true;
                for(int i=1;i<=chart.TrackInterpolationEnd;i++)
                    if(chart.Track[i].Milliseconds<chart.Track[i-1].Milliseconds){sortedTrack=false;break;}
                var cameraObject=new GameObject("Chart camera");
                cameraObject.transform.SetParent(worldRoot.transform,false);
                worldCamera=cameraObject.AddComponent<Camera>();
                worldCamera.clearFlags=CameraClearFlags.SolidColor;
                worldCamera.backgroundColor=Color.black;worldCamera.enabled=false;
                worldCamera.cullingMask=1<<30;worldCamera.depth=0;
                worldCamera.allowHDR=false;worldCamera.allowMSAA=false;
                authoredCamera=new NativeCamera(chart,TrackPosition);
                if(lockedView.HasValue)lockedView.Value.Apply(worldCamera);
                tempos=StageColorBackground.ReadTempos(chart);
                noteRoot=new GameObject("GCEditor native gameplay");
                noteRoot.transform.SetParent(worldRoot.transform,false);
                background=new StageColorBackground(chart,noteRoot.transform);
                skyEnvironment=new SkyEnvironmentVisual(noteRoot.transform);
                var railObject=new GameObject("Chart rail");railRoot=railObject;railObject.transform.SetParent(worldRoot.transform,false);
                rail=new WindowsRail(chart,points,railObject);
                var guideRoot=new GameObject("Track beat guides");guideRoot.transform.SetParent(worldRoot.transform,false);
                beatGuideMesh=new Mesh{name="Track beat guides",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};beatGuideMesh.MarkDynamic();
                beatGuideMaterial=new Material(Shader.Find("GrooveCoaster/Native Sprite"));
                beatGuideMaterial.SetTexture("_MainTex",Texture2D.whiteTexture);
                beatGuideMaterial.SetFloat("_ZTest",(float)UnityEngine.Rendering.CompareFunction.Always);
                guideRoot.AddComponent<MeshFilter>().sharedMesh=beatGuideMesh;
                var guideRenderer=guideRoot.AddComponent<MeshRenderer>();
                guideRenderer.sharedMaterial=beatGuideMaterial;guideRenderer.sortingOrder=7;
                guideRenderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                guideRenderer.receiveShadows=false;
                string modelFolder=string.IsNullOrEmpty(doc.ModelDirectory)?null:doc.ModelDirectory;
                string[] fallbacks=ResolveModelDirectories(root,doc.SourcePath,ref modelFolder);
                stage=new StageBackground(chart,Path.Combine(root,modelFolder??"StageModels"),models,fallbacks,doc.ImportedAssets);
                stage.Root.transform.SetParent(worldRoot.transform,false);
                stagePickRenderers=stage.Root.GetComponentsInChildren<MeshRenderer>(true);
                overlay=new WindowsStageOverlay(chart,TrackPosition);
                overlay.Root.transform.SetParent(worldRoot.transform,false);
                particles=new WindowsStageParticles(chart,TrackPosition,s=>{
                    authoredCamera.Sample(s,out var eye,out var target,out var up,out _);
                    return new WindowsStageParticles.CameraPose{Eye=eye,Target=target,Up=up};
                },tables,effects);
                particles.Root.transform.SetParent(worldRoot.transform,false);
                sustain=new Material(Shader.Find("GrooveCoaster/Sustain Body"));
                sustain.SetFloat("_ZTest",(float)UnityEngine.Rendering.CompareFunction.Always);
                avatar=new ReimuAvatarVisual(models,noteRoot.transform);
                var mapping=new Dictionary<int,Note>();
                int offset=ChartDocument.I(chart.Data,12)+8;
                foreach(var n in doc.Notes.Where(n=>!n.Extension).OrderBy(n=>n.Time))
                { mapping[offset]=n;offset+=99; }
                offset=doc.ExtensionRecordsStart;
                foreach(var n in doc.Notes.Where(n=>n.Extension).OrderBy(n=>n.Time))
                { mapping[-offset-1]=n;offset+=99; }
                foreach(var e in chart.Events)
                {
                    if(!mapping.TryGetValue(e.RecordOffset,out var source)||e.Type==0)continue;
                    var marker=new Marker{Source=source,Event=e,Motion=new WindowsNoteMotion(e,source)};
                    markers.Add(marker);
                    markerById[source.Id]=marker;
                    int texture=source.HiddenType?1:e.BodyTexture>=0?e.BodyTexture:1;
                    marker.Body=new WindowsProgramVisual(tables,skin,3,false,noteRoot.transform,WindowsNoteTexture.Offset(6,texture),10);
                    marker.Body.UseNoteContrast();marker.Body.UseDepthAlways();
                    if(e.Sustained)marker.Body.UseBlackTransparency();
                    if(e.Type==2||e.Type==10||e.Type==11)
                    {
                        marker.Arrow=new WindowsProgramVisual(tables,skin,39,false,noteRoot.transform,e.Type==10?10:0,11);
                        marker.Arrow.UseNoteContrast();
                        marker.Arrow.UseDepthAlways();
                        if(e.Type==10||e.Type==11)
                        { marker.Back=new WindowsProgramVisual(tables,skin,39,false,noteRoot.transform,e.Type==10?10:0,11);marker.Back.UseNoteContrast();marker.Back.UseDepthAlways(); }
                    }
                    if(e.Sustained)
                    {
                        int endTexture=e.Type==3?29:e.Type==4?30:e.Type==10?41:e.Type==15?42:texture-1;
                        marker.End=new WindowsProgramVisual(tables,skin,3,false,noteRoot.transform,endTexture,12);
                        marker.End.UseBlackTransparency();marker.End.UseNoteContrast();marker.End.UseDepthAlways();
                        if(e.Type==3)marker.Hold=new WindowsHoldRibbon(noteRoot.transform,sustain);
                        if(e.Type==4)
                        { marker.Scratch=new WindowsScratchRibbon(noteRoot.transform,sustain);marker.Scratch.Initialize(chart.Track,points,e.Seconds,e.EndSeconds); }
                        if(e.Type==10)marker.Slide=new WindowsSlideHoldRibbon(noteRoot.transform,sustain);
                        if(e.Type==15)marker.Dual=new WindowsDualHoldRibbon(noteRoot.transform,sustain);
                        if(e.Type==5)marker.Beat=new WindowsBeatChain(chart.Track,points,e,tables,skin,noteRoot.transform);
                    }
                }
                int missing=chart.StageModels.Count(name=>!doc.ImportedAssets.ContainsKey(name+".tumo")&&!models.Names.Contains(name+".tumo")&&
                    !(fallbacks??new[]{Path.Combine(root,modelFolder??"StageModels")}).Any(dir=>File.Exists(Path.Combine(dir,name+".tumo"))));
                if(missing>0)Warning=missing+" 个背景资源缺失";
            }
            catch(Exception e) { Error=e.Message;Debug.LogException(e); }
            finally
            {
                ApplyWorldLayer();
            }
        }
        internal static string[] ResolveModelDirectories(string root,string source,ref string modelFolder)
        {
            if(string.IsNullOrEmpty(modelFolder)&&!string.IsNullOrEmpty(source))
                foreach(string catalog in Directory.GetFiles(root,"catalog*.json").Where(p=>!p.EndsWith("future.json",StringComparison.OrdinalIgnoreCase)))
                {
                    var songs=Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(catalog))["songs"];
                    var song=songs?.FirstOrDefault(s=>s["charts"]!=null&&s["charts"].Any(c=>
                        Path.GetFullPath(Path.Combine(root,(string)c["file"]??"")).Equals(Path.GetFullPath(source),StringComparison.OrdinalIgnoreCase)));
                    if(song!=null){modelFolder=(string)song["models"];break;}
                }
            if(string.IsNullOrEmpty(modelFolder)||!modelFolder.StartsWith("Switch",StringComparison.OrdinalIgnoreCase))return null;
            var dirs=new List<string>{Path.Combine(root,modelFolder),Path.Combine(root,"StageModels"),Path.Combine(root,"SwitchUpdate/800/Models")};
            string dlc=Path.Combine(root,"SwitchDlc");
            if(Directory.Exists(dlc))dirs.AddRange(Directory.GetDirectories(dlc).Select(d=>Path.Combine(d,"Models")));
            return dirs.Where(Directory.Exists).Distinct().ToArray();
        }
        public Vector3 TrackPosition(double seconds)
        {
            if(chart==null||points==null||points.Length==0)return Vector3.zero;
            double ms=seconds*1000;int last=Math.Min(points.Length-1,chart.TrackInterpolationEnd);
            if(ms<=chart.Track[0].Milliseconds)return points[0];
            if(sortedTrack)
            {
                if(ms>chart.Track[last].Milliseconds)return points[last];
                int low=1,high=last;
                while(low<high)
                {
                    int middle=(low+high)/2;
                    if(chart.Track[middle].Milliseconds<ms)low=middle+1;else high=middle;
                }
                if(low>last)return points[last];
                return Vector3.Lerp(points[low-1],points[low],(float)((ms-chart.Track[low-1].Milliseconds)/
                    Math.Max(1,chart.Track[low].Milliseconds-chart.Track[low-1].Milliseconds)));
            }
            for(int i=1;i<=last;i++)
                if(ms<=chart.Track[i].Milliseconds)
                    return Vector3.Lerp(points[i-1],points[i],(float)((ms-chart.Track[i-1].Milliseconds)/Math.Max(1,chart.Track[i].Milliseconds-chart.Track[i-1].Milliseconds)));
            return points[Math.Max(0,last)];
        }
        static Color Tint(Chart.Event e)
        {
            uint rgba=unchecked((uint)e.ParameterA);
            return new Color32((byte)(rgba>>24),(byte)(rgba>>16),(byte)(rgba>>8),(byte)rgba);
        }
        void Place(WindowsProgramVisual visual,Vector3 point,float phase,Color tint,float size=1,float rotation=0)
        {
            if(visual==null)return;
            visual.Root.transform.SetPositionAndRotation(point,Camera.transform.rotation*Quaternion.Euler(0,0,rotation));
            visual.Root.transform.localScale=new Vector3(.025f*size*NoteScale,.025f*size*NoteScale,1);
            visual.Sample(visual.DurationFrames*phase,tint);
        }
        WindowsProgramVisual FeedbackVisual(int program,int texture)
        {
            if(tables==null||program<0||program>=tables.Fect.Count||texture<0)return null;
            try
            {
                var visual=new WindowsProgramVisual(tables,skin,program,false,noteRoot.transform,WindowsNoteTexture.Offset(8,texture),40);
                visual.UseDepthAlways();
                visual.Root.SetActive(false);return visual;
            }
            catch(Exception error)
            {Warning="特效 "+program+" / 纹理 "+texture+" 无法预览："+error.Message;return null;}
        }
        float BeatMilliseconds(double seconds)
        {
            float beat=500;
            foreach(var tempo in tempos)
                if(tempo.time<=seconds*1000&&tempo.bpm>0)beat=60000f/tempo.bpm;
            return beat;
        }
        Vector3 TrackTangent(double seconds)
        {
            int end=Math.Min(points.Length-1,chart.TrackInterpolationEnd);
            if(end<1)return Vector3.zero;
            int index=0;
            if(sortedTrack)
            {
                int first=0,last=end+1;
                while(first<last)
                {
                    int middle=first+(last-first)/2;
                    if(chart.Track[middle].Milliseconds<=seconds*1000)first=middle+1;else last=middle;
                }
                index=Mathf.Clamp(first-1,0,end-1);
            }
            else
                while(index<end-1&&chart.Track[index+1].Milliseconds<=seconds*1000)index++;
            for(int i=index;i<end;i++)
                if((points[i+1]-points[i]).sqrMagnitude>1e-10f)return (points[i+1]-points[i]).normalized;
            for(int i=index;i>0;i--)
                if((points[i]-points[i-1]).sqrMagnitude>1e-10f)return (points[i]-points[i-1]).normalized;
            return Vector3.zero;
        }
        void UpdateMarkerDirection(Marker marker)
        {
            if(marker.DirectionVersion==directionVersion)return;
            var e=marker.Event;
            marker.Motion.SampleDirectionGuide(TrackPosition(e.Seconds),out var anchor,out var origin);
            authoredCamera.Sample(e.Seconds,out var eye,out var target,out var up,out float perspective);
            var direction=WindowsNoteDirection.Project(anchor,origin,eye,target,up,perspective);
            marker.DirectionAngle=Mathf.Atan2(direction.x,direction.y)*Mathf.Rad2Deg;
            marker.DirectionVersion=directionVersion;
        }
        Vector3 FeedbackPosition(Marker marker,double seconds)
        {
            marker.Motion.Sample(TrackPosition(marker.Event.Seconds),
                marker.Motion.Progress(seconds,BeatMilliseconds(seconds)),out _,out _,out var point);
            return point;
        }
        void SampleFeedback(WindowsProgramVisual visual,double elapsed,Vector3 point,Color tint,
            Vector3 displacement=default,Vector3 spriteOffset=default,float speed=1,float size=1)
        {
            if(visual==null)return;
            float frame=(float)Math.Floor(elapsed*60*speed+1e-9);
            bool active=ShowHitEffects&&ShowNotes&&!AuthoringNotes&&elapsed>=0&&frame<visual.DurationFrames;
            visual.Root.SetActive(active);
            if(!active)return;
            visual.Root.transform.SetPositionAndRotation(point,Camera.transform.rotation);
            visual.Root.transform.localScale=new Vector3(.025f*NoteScale*size,.025f*NoteScale*size,1);
            Vector3 local=Quaternion.Inverse(Camera.transform.rotation)*(displacement*NoteScale);
            visual.Sample(frame,tint,local,spriteOffset);
        }
        void UpdateFeedback(Marker marker,double seconds)
        {
            if(!ShowHitEffects&&!marker.FeedbackInitialized)return;
            var e=marker.Event;
            double elapsed=seconds-e.Seconds;
            double releaseElapsed=seconds-e.EndSeconds;
            bool near=elapsed>=0&&(elapsed<4||e.Sustained&&releaseElapsed<4);
            if(!marker.FeedbackInitialized&&ShowHitEffects&&ShowNotes&&!AuthoringNotes&&near)
            {
                marker.FeedbackInitialized=true;
                int program=e.AlternateEffectProgram>=0?e.AlternateEffectProgram:e.EffectProgram;
                if(!e.Sustained||e.DurationSeconds<=0)
                {
                    marker.Hit=FeedbackVisual(program,e.EffectTexture);
                    if(e.Type==11)marker.SecondHit=FeedbackVisual(program,e.EffectTexture);
                }
                else marker.Release=FeedbackVisual(program,e.EffectTexture);
                int interval=WindowsFlickMotion.SustainInterval(e.Type);
                if(e.Sustained&&interval>0)
                {
                    int copies=e.Type==5?2:1;
                    double minimumSpeed=e.Type==5?.75:1;
                    int count=(int)Math.Ceiling(EffectFrames(e.Resource18)/(interval*minimumSpeed))*copies;
                    for(int i=0;i<count;i++)
                    {
                        var trail=FeedbackVisual(e.Resource18,e.Resource16);
                        if(trail==null)break;
                        marker.Trails.Add(trail);
                    }
                }
            }
            Color tint=WindowsFlickMotion.EffectColor(e);
            Vector3 displacement=WindowsFlickMotion.HitDisplacement(e,Camera,TrackTangent(e.Seconds));
            if(marker.Hit!=null)
            {
                double delay=e.Type==2||e.Type==11?WindowsFlickMotion.FlickDuration(BeatMilliseconds(e.Seconds)):0;
                double sample=e.Seconds+WindowsFlickMotion.AnimationFrame(Math.Max(0,elapsed))/60;
                Vector3 point=FeedbackPosition(marker,sample);
                Vector3 offset=Vector3.zero;
                if(delay>0)
                {
                    UpdateMarkerDirection(marker);
                    offset=WindowsFlickMotion.Pixels(marker.DirectionAngle,delay,delay);
                }
                SampleFeedback(marker.Hit,elapsed-delay,point,tint,displacement,offset);
                if(marker.SecondHit!=null)
                    SampleFeedback(marker.SecondHit,elapsed-delay,point,tint,displacement,-offset);
            }
            if(marker.Release!=null)
            {
                Vector3 releaseDirection=WindowsFlickMotion.HitDisplacement(e,Camera,TrackTangent(e.EndSeconds));
                if(e.Type==10)
                {
                    UpdateMarkerDirection(marker);
                    float angle=marker.DirectionAngle*Mathf.Deg2Rad;
                    releaseDirection=Camera.transform.right*Mathf.Sin(angle)+Camera.transform.up*Mathf.Cos(angle);
                }
                SampleFeedback(marker.Release,releaseElapsed,TrackPosition(e.EndSeconds),tint,releaseDirection);
            }
            int ticks=WindowsFlickMotion.SustainInterval(e.Type);
            if(ticks==0||marker.Trails.Count==0)return;
            if(marker.SustainPathVersion!=directionVersion)
            {
                WindowsSustainPath.Resample(chart.Track,points,e.Milliseconds,(float)(e.EndSeconds*1000),.15f,marker.SustainPath);
                marker.SustainPathVersion=directionVersion;
            }
            int copiesPerTick=e.Type==5?2:1;
            int first=(int)Math.Ceiling(e.Seconds*60/ticks-1e-9)*ticks;
            int last=(int)Math.Ceiling(e.EndSeconds*60/ticks-1e-9)*ticks-ticks;
            int latest=Math.Min((int)Math.Floor(seconds*60/ticks+1e-9)*ticks,last);
            for(int i=0;i<marker.Trails.Count;i++)
            {
                int tick=latest-i/copiesPerTick*ticks;
                double emitted=tick/60.0;
                int segment=WindowsSustainPath.Segment(marker.SustainPath,emitted,out Vector3 tangent);
                if(tangent.sqrMagnitude==0)tangent=TrackTangent(emitted);
                var particle=WindowsFlickMotion.SustainMotion(e,tangent,segment,tick,i%copiesPerTick);
                SampleFeedback(marker.Trails[i],tick>=first?seconds-emitted:-1,
                    TrackPosition(emitted)+particle.Offset*NoteScale,tint,
                    particle.Displacement,speed:particle.Speed,size:particle.Size);
            }
        }
        public void Update(double seconds,float aspect)
        {
            cursorMilliseconds=seconds*1000;
            if(Error!=null||!Camera)return;
            if(frameCached&&AuthoringNotes==lastAuthoring&&seconds==lastSeconds&&aspect==lastAspect&&
                Distance==lastDistance&&Orbit==lastOrbit&&Pan==lastPan&&ScenePivot==lastPivot&&
                GameDistanceScale==lastGameDistanceScale&&
                GuideBeatStep==lastGuideStep&&VisibilityFlags==lastFlags&&
                Camera.transform.position==lastCameraPosition&&Camera.transform.rotation==lastCameraRotation)return;
            double avatarSeconds=AvatarSeconds(seconds);
            if(!LockView)authoredCamera.Apply(Camera,avatarSeconds,aspect);
            if(FreeCamera&&!LockView)
            {
                if(FollowAvatar)FocusScene(TrackPosition(avatarSeconds),Distance);
                else if(!scenePivotReady)FocusScene(TrackPosition(avatarSeconds),Distance);
                var rotation=Quaternion.Euler(Orbit.x,Orbit.y,0);
                ScenePivot+=rotation*new Vector3(Pan.x,Pan.y,0);Pan=Vector2.zero;
                Camera.transform.SetPositionAndRotation(ScenePivot-rotation*Vector3.forward*Distance,rotation);
                Camera.orthographic=false;Camera.fieldOfView=60;Camera.ResetProjectionMatrix();
                Camera.nearClipPlane=Mathf.Clamp(Distance*.0005f,.01f,10);
                Camera.farClipPlane=Mathf.Max(3000,Distance*8);
                if(CameraAuthoring)NativeCamera.ApplyProjection(Camera,Distance,1,aspect);
            }
            else if(!LockView&&GameDistanceScale!=1)
            {
                Vector3 center=TrackPosition(avatarSeconds);
                Camera.transform.position=center+(Camera.transform.position-center)*GameDistanceScale;
                if(Camera.orthographic)Camera.orthographicSize*=GameDistanceScale;
            }
            Camera.projectionMatrix=ZoomProjection(Camera.projectionMatrix,ViewZoom/(LockView?appliedViewZoom:1));
            appliedViewZoom=ViewZoom;
            stage.Root.SetActive(ShowStage);
            float brightness=FocusEnabled&&focusDim?.35f:1;
            if(ShowStage){stage.Update(seconds,animationSeconds,animationModels,brightness);stage.SetEditorVisibility(HiddenModels,IsolatedModels);}
            background.Root.SetActive(ShowBackground);
            double skySeconds=animationSky&&animationSeconds.HasValue?animationSeconds.Value:seconds;
            double effectsSeconds=animationEffects&&animationSeconds.HasValue?animationSeconds.Value:seconds;
            if(ShowBackground)background.Update(Camera,animationSky?skySeconds:effectsSeconds,brightness);
            bool hasSky=false;
            skyEnvironment.Root.SetActive(hasSky);
            if(hasSky)skyEnvironment.Update(Camera,document.Sky.Sample(skySeconds*1000),Spectrum,aspect,brightness);
            railRoot.SetActive(ShowRail);
            RailEditWindow(out double railFrom,out double railTo);
            if(ShowRail)rail.Update(avatarSeconds,Camera,1,railFrom,railTo,displayLimited||FocusEnabled&&focusIsolated,!displayGameDefault);
            UpdateBeatGuides(avatarSeconds);
            particles.Root.SetActive(ShowParticles);overlay.Root.SetActive(ShowParticles);
            if(ShowParticles){particles.Update(Camera,effectsSeconds);overlay.Update(Camera,effectsSeconds);if(!string.IsNullOrEmpty(particles.Warning))Warning=particles.Warning;}
            float phase=StageColorBackground.BeatDecay(tempos,avatarSeconds);
            float beat=tempos.Length==0?500:60000f/tempos.LastOrDefault(t=>t.time<=avatarSeconds*1000).bpm;
            if(float.IsNaN(beat)||float.IsInfinity(beat)||beat<=0)beat=500;
            visibleNoteIds.Clear();
            foreach(var marker in markers)
            {
                var e=marker.Event;bool hidden=marker.Source.HiddenType;
                bool inDisplay=displayGameDefault?marker.Motion.HasAppeared(avatarSeconds)&&
                    document.NoteEnd(marker.Source)>=displayFrom:NoteInDisplay(marker.Source);
                bool visible=ShowNotes&&(!hidden||ShowHidden)&&NoteInFocus(marker.Source)&&inDisplay;
                if(visible)visibleNoteIds.Add(marker.Source.Id);
                if(!visible&&!marker.Visible&&frameCached){UpdateFeedback(marker,seconds);continue;}
                Vector3 point=marker.Motion.EditorPosition(TrackPosition(e.Seconds),avatarSeconds,beat);
                marker.Position=point;marker.Visible=visible;
                bool unspawned=!hidden&&!marker.Motion.HasAppeared(avatarSeconds);
                bool ghost=hidden||unspawned;
                Color tint=hidden?Color.white:Tint(e);
                tint.a*=marker.Motion.EditorOpacity(avatarSeconds);
                marker.Body?.SetEditorHidden(hidden);marker.Arrow?.SetEditorHidden(hidden);
                marker.End?.SetEditorHidden(hidden);marker.Back?.SetEditorHidden(hidden);
                marker.Body?.SetEditorUnspawned(unspawned);marker.Arrow?.SetEditorUnspawned(unspawned);
                marker.End?.SetEditorUnspawned(unspawned);marker.Back?.SetEditorUnspawned(unspawned);
                bool sustained=visible&&e.Sustained;
                marker.Body.Root.SetActive((e.BodyTexture>=0||ghost)&&visible);
                Place(marker.Body,point,phase,tint);
                if(marker.End!=null)
                { marker.End.Root.SetActive(sustained);Place(marker.End,TrackPosition(e.EndSeconds),phase,tint); }
                if(marker.Arrow!=null)
                {
                    UpdateMarkerDirection(marker);
                    float angle=marker.DirectionAngle;
                    marker.Arrow.Compact=FocusEnabled&&focusCompact;
                    marker.Arrow.Root.SetActive(visible);Place(marker.Arrow,point,phase,tint,1,-angle);
                    if(marker.Back!=null)
                    {
                        marker.Back.Compact=marker.Arrow.Compact;
                        marker.Back.Root.SetActive(visible);
                        Place(marker.Back,e.Type==11?point:TrackPosition(e.EndSeconds),phase,tint,1,-angle+(e.Type==11?180:0));
                    }
                }
                double start=e.Seconds;
                double tail=e.EndSeconds;
                Color tailTint=unspawned?new Color(tint.r,tint.g,tint.b,tint.a*.35f):tint;
                marker.Hold?.Update(chart.Track,points,Camera,start,tail,phase,tailTint,sustained,NoteScale);
                marker.Scratch?.Update(Camera.transform.forward,start,tail,phase,tailTint,sustained,NoteScale);
                if(marker.Slide!=null)
                {
                    var offset=WindowsSlideHoldRibbon.BandOffset(Camera.transform.right,Camera.transform.up,
                        marker.DirectionAngle,NoteScale);
                    marker.Slide.Update(chart.Track,points,offset,start,tail,phase,tailTint,sustained);
                }
                marker.Dual?.Update(chart.Track,points,Camera,start,tail,phase,tailTint,sustained,NoteScale);
                marker.Beat?.Update(Camera,start,phase,tailTint,sustained,1,tail);
                UpdateFeedback(marker,seconds);
            }
            avatar.Root.SetActive(ShowAvatar);
            int index=0;while(index+1<tempos.Length&&tempos[index+1].time<=avatarSeconds*1000)index++;
            int bpm=tempos.Length==0?120:tempos[index].bpm,time=tempos.Length==0?0:tempos[index].time;
            int elapsed=((int)(avatarSeconds*1000)-time)/2;
            float avatarPhase=((int)(elapsed*(bpm/60000f)*2000)%2000)*.0005f;
            avatar.Root.transform.SetPositionAndRotation(TrackPosition(avatarSeconds),Camera.transform.rotation);
            avatar.Root.transform.localScale=Vector3.one*(5*AvatarScale);
            avatar.Sample(avatarPhase);
            frameCached=true;lastAuthoring=AuthoringNotes;lastSeconds=seconds;lastAspect=aspect;lastDistance=Distance;
            lastGameDistanceScale=GameDistanceScale;
            lastOrbit=Orbit;lastPan=Pan;lastPivot=ScenePivot;lastGuideStep=GuideBeatStep;lastFlags=VisibilityFlags;
            lastCameraPosition=Camera.transform.position;lastCameraRotation=Camera.transform.rotation;
        }
        void UpdateBeatGuides(double seconds)
        {
            BeatGuides.Clear();beatGuideVertices.Clear();beatGuideColors.Clear();beatGuideIndices.Clear();
            if(!beatGuideMesh)return;
            beatGuideMesh.Clear();
            if(!ShowRail||!ShowBeatGuides)return;
            RailWindow(seconds,out int from,out int to);
            foreach(double beat in ChartEditing.GridBeats(document,from,Math.Min(to,document.Length),GuideBeatStep))
            {
                double time=document.Time(beat);
                Vector3 point=TrackPosition(time/1000),projected=Camera.WorldToScreenPoint(point);
                if(projected.z<=Camera.nearClipPlane)continue;
                bool measure=Math.Abs(beat/4-Math.Round(beat/4))<1e-6;
                BeatGuides.Add((beat,point,measure));
                float worldRadius=ChartEditing.GuideWorldRadius(NoteScale,document.GuideRadius,beat);
                Vector2 pixelSize=ViewportInput.PixelWorldSize(Camera.projectionMatrix,Camera.pixelWidth,Camera.pixelHeight,
                    projected.z,Camera.orthographic);
                Vector2 radii=ViewportInput.GuideRadii(worldRadius,pixelSize,measure?2.5f:1.8f);
                float radius=radii.y/Mathf.Min(pixelSize.x,pixelSize.y);
                Rect viewport=Camera.pixelRect;
                if(projected.x+radius<viewport.xMin||projected.x-radius>viewport.xMax||
                    projected.y+radius<viewport.yMin||projected.y-radius>viewport.yMax)continue;
                Vector3 right=Camera.transform.right,up=Camera.transform.up;
                int first=beatGuideVertices.Count;
                Color color=ChartEditing.GuideColor(document,beat,GuideBeatStep);
                const int segments=32;
                for(int i=0;i<=segments;i++)
                {
                    float angle=i*Mathf.PI*2/segments;
                    Vector3 direction=right*Mathf.Cos(angle)+up*Mathf.Sin(angle);
                    beatGuideVertices.Add(point+direction*radii.y);
                    beatGuideVertices.Add(point+direction*radii.x);
                    beatGuideColors.Add(color);beatGuideColors.Add(color);
                    if(i==segments)continue;
                    int at=first+i*2;
                    beatGuideIndices.Add(at);beatGuideIndices.Add(at+1);beatGuideIndices.Add(at+2);
                    beatGuideIndices.Add(at+2);beatGuideIndices.Add(at+1);beatGuideIndices.Add(at+3);
                }
            }
            beatGuideMesh.SetVertices(beatGuideVertices);beatGuideMesh.SetColors(beatGuideColors);
            beatGuideMesh.SetTriangles(beatGuideIndices,0);
        }
        public void SetViewport(Rect rect,float scale)
        {
            if(!Camera)return;
            bool enabled=Error==null&&rect.width>0&&rect.height>0;
            if(Camera.enabled!=enabled)Camera.enabled=enabled;
            var target=new Rect(rect.x*scale/Screen.width,1-rect.yMax*scale/Screen.height,
                rect.width*scale/Screen.width,rect.height*scale/Screen.height);
            if(Camera.rect!=target)Camera.rect=target;
            if(lastViewport!=Camera.pixelRect){frameCached=false;lastViewport=Camera.pixelRect;}
        }
        void ApplyWorldLayer()
        {
            if(!worldRoot)return;
            // Later effects inherit their parent's layer when constructed.
            foreach(var child in worldRoot.GetComponentsInChildren<Transform>(true))child.gameObject.layer=30;
        }
        internal Texture2D Capture(int width,int height)
        {
            var target=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32);
            var previous=RenderTexture.active;
            var previousTarget=Camera.targetTexture;var previousRect=Camera.rect;
            var previousView=new CameraView(Camera);
            Texture2D image=null;
            try
            {
                Camera.targetTexture=target;Camera.rect=new Rect(0,0,1,1);
                Camera.Render();RenderTexture.active=target;
                image=new Texture2D(width,height,TextureFormat.RGB24,false);
                image.ReadPixels(new Rect(0,0,width,height),0,0);image.Apply();return image;
            }
            catch
            {
                if(image)UnityEngine.Object.Destroy(image);
                throw;
            }
            finally
            {
                Camera.targetTexture=previousTarget;Camera.rect=previousRect;
                previousView.Apply(Camera);
                RenderTexture.active=previous;RenderTexture.ReleaseTemporary(target);
                SelectModels(outlinedIndices);
            }
        }
        internal string Diagnostics()
            =>"eye="+Camera.transform.position+" notes="+markers.Count+" visible="+markers.Count(m=>m.Visible)+
            " models="+ModelCount+" bodyBounds="+string.Join("; ",markers.Where(m=>m.Visible).Take(4).Select(m=>
                m.Body.Root.GetComponentsInChildren<Renderer>().FirstOrDefault()?.bounds.ToString()));
        public Vector3 Project(Vector3 world,Rect canvas)
        {
            Vector3 p=Camera.WorldToViewportPoint(world);
            return new Vector3(canvas.x+p.x*canvas.width,canvas.y+(1-p.y)*canvas.height,p.z);
        }
        public Vector3 NotePosition(Note note)
            =>markerById.TryGetValue(note.Id,out var marker)?marker.Position:TrackPosition(note.Time/1000);
        public bool NoteVisible(Note note)=>visibleNoteIds.Contains(note.Id);
        public IEnumerable<Note> NotesInRect(Rect box,Rect canvas)
        {
            if(box.width<=0||box.height<=0)yield break;
            foreach(var marker in markers)
            {
                if(!marker.Visible||marker.Source.Type==0||marker.Source.Type==14)continue;
                bool Overlaps(WindowsProgramVisual visual)
                    =>visual!=null&&visual.TryScreenRect(Camera,out var pixels)&&
                        box.Overlaps(ViewportInput.ScreenRectToCanvas(pixels,Camera.pixelRect,canvas));
                if(Overlaps(marker.Body)||Overlaps(marker.Arrow)||Overlaps(marker.End)||Overlaps(marker.Back))
                    yield return marker.Source;
            }
        }
        public void SelectNotes(HashSet<string> ids)
        {
            if(noteSelectionReady&&selectedNoteIds.SetEquals(ids))return;
            selectedNoteIds.Clear();selectedNoteIds.UnionWith(ids);noteSelectionReady=true;
            foreach(var marker in markers)
            {
                bool active=ids.Contains(marker.Source.Id);
                marker.Body?.SetEditorSelected(active);marker.Arrow?.SetEditorSelected(active);
                marker.End?.SetEditorSelected(active);marker.Back?.SetEditorSelected(active);
            }
        }
        public Note PickNote(Vector2 mouse,Rect canvas)=>PickNotes(mouse,canvas).FirstOrDefault();
        public Note[] PickNotes(Vector2 mouse,Rect canvas)
        {
            var ray=ScreenRay(mouse,canvas);
            var candidates=new Dictionary<Note,float>();
            foreach(var marker in markers)
            {
                if(!marker.Visible)continue;
                bool Hit(WindowsProgramVisual visual)=>visual!=null&&visual.HitTest(ray,out _);
                if(Hit(marker.Body)||Hit(marker.Arrow)||Hit(marker.Back)||Hit(marker.End))
                    candidates[marker.Source]=-1;
            }
            foreach(var marker in markers)
            {
                if(!marker.Visible)continue;
                Vector3 point=Project(marker.Position,canvas);
                float distance=Vector2.Distance(mouse,point);
                if(point.z>0&&distance<(AuthoringNotes?18:22)&&!candidates.ContainsKey(marker.Source))
                    candidates[marker.Source]=distance;
            }
            return candidates.OrderBy(p=>p.Value).ThenBy(p=>p.Key.Id,StringComparer.Ordinal).Select(p=>p.Key).ToArray();
        }
        public void RailWindow(double seconds,out int from,out int to)
        {
            RailEditWindow(out double start,out double end);
            from=(int)Math.Floor(start);to=(int)Math.Ceiling(end);
        }
        public void NativeRailWindow(double seconds,out int from,out int to)
        {
            float beat=500;
            foreach(var tempo in tempos??Array.Empty<(int time,int bpm)>())
                if(tempo.time<=seconds*1000&&tempo.bpm>0)beat=60000f/tempo.bpm;
            if(rail==null){from=(int)Math.Max(0,seconds*1000-2000);to=(int)(seconds*1000+8000);return;}
            rail.SampleStyle((float)(seconds*1000),beat,0,out from,out to,out _,out _,out _,out _);
        }
        public void PreviewRail(int index,Vector3 authored)
        {
            InvalidatePreview();
            directionVersion++;
            if(chart==null||index<0||index>=points.Length)return;
            points[index]=new Vector3(authored.x,authored.y,-authored.z);
            chart.Track[index].X=authored.x;chart.Track[index].Y=authored.y;chart.Track[index].Z=authored.z;
        }
        public void PreviewNoteTimes()
        {
            InvalidatePreview();
            directionVersion++;
            foreach(var marker in markers)
            {
                var e=marker.Event;var source=marker.Source;
                bool movementDirection=(source.HasMovementDirection||source.MovementFreePlane)&&!NotePlacement.Directional(source.Type);
                var direction=movementDirection?ChartEditing.NoteMovementVector(source):Vector3.zero;
                float yaw=movementDirection?(float)((Math.Atan2(direction.x,-direction.z)*180/Math.PI+360)%360):(float)source.Yaw;
                float pitch=movementDirection?(float)(Math.Atan2(direction.y,Math.Sqrt(direction.x*direction.x+direction.z*direction.z))*180/Math.PI):(float)source.Pitch;
                if(e.Milliseconds==(int)Math.Round(source.Time)&&e.DurationBeats==(float)source.Duration&&
                    e.DirectionYaw==yaw&&e.DirectionPitch==pitch&&marker.Motion.MatchesMovement(source))continue;
                float beat=500;
                foreach(var tempo in tempos)if(tempo.time<=source.Time&&tempo.bpm>0)beat=60000f/tempo.bpm;
                bool pathChanged=e.Milliseconds!=(int)Math.Round(source.Time)||e.DurationBeats!=(float)source.Duration;
                float delta=(float)source.Time-e.Milliseconds;
                e.Milliseconds=(int)Math.Round(source.Time);e.BeatMilliseconds=beat;
                e.DurationBeats=(float)source.Duration;e.DurationSeconds=e.Sustained?source.Duration*beat/1000:0;
                e.DirectionYaw=yaw;e.DirectionPitch=pitch;
                e.RingStartMilliseconds+=delta;e.RingEndMilliseconds=e.Sustained?(float)(e.EndSeconds*1000):e.RingEndMilliseconds+delta;
                marker.Event=e;marker.Motion=new WindowsNoteMotion(e,source);
                if(pathChanged)
                {
                    marker.Scratch?.Initialize(chart.Track,points,e.Seconds,e.EndSeconds);
                    marker.Beat?.Refresh(chart.Track,points,e);
                }
            }
        }
        public void RefreshCamera(byte[] cameraTable)
        {
            InvalidatePreview();
            directionVersion++;
            authoredCamera=new NativeCamera(cameraTable,TrackPosition);
        }
        internal static IEnumerable<double> RailPickTimes(Chart.TrackPoint[] track,int last,bool sorted,double from,double to)
        {
            if(to<=from)yield break;
            if(sorted)
            {
                int low=0,high=last+1;
                while(low<high)
                {
                    int middle=(low+high)/2;
                    if(track[middle].Milliseconds<=from)low=middle+1;else high=middle;
                }
                double previous=from;
                for(int i=low;i<=last;i++)
                {
                    double time=track[i].Milliseconds;
                    if(time>=to)break;
                    if(time<=previous)continue;
                    yield return time;previous=time;
                }
            }
            else
                foreach(double time in track.Take(last+1).Select(p=>(double)p.Milliseconds)
                    .Where(t=>t>from&&t<to).Distinct().OrderBy(t=>t))
                    yield return time;
            yield return to;
        }
        public bool PickTime(Vector2 mouse,Rect canvas,double cursor,double radius,out double time,out Vector2 screen,
            float tolerance=28,double minimum=0,double maximum=double.PositiveInfinity,double reference=double.NaN)
        {
            time=cursor;screen=Vector2.zero;double cost=double.PositiveInfinity;bool found=false;
            RailEditWindow(out double start,out double end);
            double from=Math.Max(start,minimum),to=Math.Min(maximum,end);
            if(!double.IsNaN(reference))
            {
                from=Math.Max(minimum,Math.Min(from,reference-radius));
                to=Math.Min(document.Length,Math.Min(maximum,Math.Max(to,reference+radius)));
            }
            if(FocusEnabled&&focusIsolated){from=Math.Max(from,focusFrom);to=Math.Min(to,focusTo);}
            if(to<=from)return false;
            Vector3 previousWorld=TrackPosition(from/1000),previous=Project(previousWorld,canvas);double previousTime=from;
            var times=RailPickTimes(chart.Track,chart.TrackInterpolationEnd,sortedTrack,from,to);
            foreach(double nextTime in times)
            {
                Vector3 nextWorld=TrackPosition(nextTime/1000),next=Project(nextWorld,canvas);
                if(previous.z>Camera.nearClipPlane&&next.z>Camera.nearClipPlane)
                {
                    Vector2 a=previous,b=next,segment=b-a;
                    if(segment.sqrMagnitude<.0001f)
                    {previous=next;previousWorld=nextWorld;previousTime=nextTime;continue;}
                    float fraction=Mathf.Clamp01(Vector2.Dot(mouse-a,segment)/segment.sqrMagnitude);
                    Vector2 point=a+segment*fraction;
                    float d=Vector2.Distance(mouse,point);
                    if(canvas.Contains(point)&&d<tolerance)
                    {
                        Matrix4x4 projection=Camera.projectionMatrix*Camera.worldToCameraMatrix;
                        float aW=(projection*new Vector4(previousWorld.x,previousWorld.y,previousWorld.z,1)).w;
                        float bW=(projection*new Vector4(nextWorld.x,nextWorld.y,nextWorld.z,1)).w;
                        float denominator=(1-fraction)*bW+fraction*aW;
                        float worldFraction=Math.Abs(denominator)<.000001f?fraction:fraction*aW/denominator;
                        double candidate=previousTime+(nextTime-previousTime)*worldFraction;
                        double score=NotePlacement.PickCost(d,candidate,reference);
                        if(score<cost)
                        {cost=score;time=candidate;screen=point;found=true;}
                    }
                }
                previous=next;previousWorld=nextWorld;previousTime=nextTime;
            }
            return found;
        }
        public int PickStage(Vector2 mouse,Rect canvas)=>PickStages(mouse,canvas).DefaultIfEmpty(-1).First();
        public int[] PickStages(Vector2 mouse,Rect canvas)
        {
            if(!Camera||stagePickRenderers==null||!canvas.Contains(mouse))return Array.Empty<int>();
            Ray ray=Camera.ViewportPointToRay(new Vector3((mouse.x-canvas.x)/canvas.width,1-(mouse.y-canvas.y)/canvas.height,0));
            var hits=new List<(int index,float distance)>();
            foreach(var r in stagePickRenderers)
            {
                if(!r||!r.enabled||r.forceRenderingOff||!r.gameObject.activeInHierarchy)continue;
                bool faceBounds=r.bounds.IntersectRay(ray);
                if(!faceBounds&&!StageScreenBounds(r.bounds,mouse,canvas,7))continue;
                var mesh=r.GetComponent<MeshFilter>().sharedMesh;if(!mesh)continue;
                if(!stagePickMeshes.TryGetValue(mesh,out var data))
                {
                    var indices=new List<int>();var lines=new List<int>();var wire=new List<Vector4>();
                    for(int sub=0;sub<mesh.subMeshCount;sub++)
                    {
                        if(mesh.GetTopology(sub)==MeshTopology.Triangles)indices.AddRange(mesh.GetIndices(sub));
                        else if(mesh.GetTopology(sub)==MeshTopology.Lines)lines.AddRange(mesh.GetIndices(sub));
                    }
                    mesh.GetUVs(1,wire);
                    data=ScenePicking.MeshData(mesh.vertices,indices.ToArray(),wire.ToArray(),lines.ToArray());
                    stagePickMeshes.Add(mesh,data);
                }
                var inverse=r.transform.worldToLocalMatrix;
                Vector3 origin=inverse.MultiplyPoint3x4(ray.origin),direction=inverse.MultiplyVector(ray.direction);
                float distance=float.MaxValue;
                if(faceBounds)
                    for(int i=0;i+2<data.Triangles.Length;i+=3)
                        if(ScenePicking.Triangle(origin,direction,data.Vertices[data.Triangles[i]],data.Vertices[data.Triangles[i+1]],
                            data.Vertices[data.Triangles[i+2]],out float hit)&&hit<distance)distance=hit;
                foreach(var segment in data.Segments)
                {
                    Vector3 a=r.transform.TransformPoint(segment.a),b=r.transform.TransformPoint(segment.b);
                    Vector3 screenA=Project(a,canvas),screenB=Project(b,canvas);
                    float near=Camera.nearClipPlane;
                    if(screenA.z<near&&screenB.z<near)continue;
                    if(screenA.z<near)a=Vector3.Lerp(a,b,(near-screenA.z)/(screenB.z-screenA.z));
                    else if(screenB.z<near)b=Vector3.Lerp(a,b,(near-screenA.z)/(screenB.z-screenA.z));
                    screenA=Project(a,canvas);screenB=Project(b,canvas);
                    if(ScenePicking.ScreenSegment(mouse,screenA,screenB,7,!Camera.orthographic,out float along))
                    {
                        float hit=Vector3.Dot(Vector3.Lerp(a,b,along)-ray.origin,ray.direction);
                        if(hit>=0&&hit<distance)distance=hit;
                    }
                }
                if(distance<float.MaxValue)hits.Add((stage.PropIndex(r.gameObject),distance));
            }
            return hits.OrderBy(h=>h.distance).Select(h=>h.index).Where(i=>i>=0).Distinct().ToArray();
        }
        bool StageScreenBounds(Bounds bounds,Vector2 mouse,Rect canvas,float radius)
        {
            Vector2 min=new Vector2(float.MaxValue,float.MaxValue),max=-min;
            for(int i=0;i<8;i++)
            {
                Vector3 p=bounds.center+Vector3.Scale(bounds.extents,
                    new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                Vector3 screen=Project(p,canvas);
                if(screen.z<=Camera.nearClipPlane)return true;
                min=Vector2.Min(min,screen);max=Vector2.Max(max,screen);
            }
            return mouse.x>=min.x-radius&&mouse.x<=max.x+radius&&mouse.y>=min.y-radius&&mouse.y<=max.y+radius;
        }
        public Transform PropTransform(int index)=>stage?.PropTransform(index);
        public Vector3 MotionValue(int index,int channel,double seconds)=>stage.MotionValue(index,channel,seconds);
        public Color PropColor(int index,double seconds)=>stage.ColorValue(index,seconds);
        public bool PropVisible(int index,double seconds)=>stage.VisibilityValue(index,seconds);
        public void PreviewBase(int index,StageDocument.Prop p,double seconds)
            =>stage?.PreviewBase(index,p.Vector(11),p.Vector(23),p.Vector(35),seconds);
        public Vector3 WorldToBaseDelta(int index,Vector3 world)
        {
            var transform=PropTransform(index);
            return transform&&transform.parent?transform.parent.InverseTransformVector(world):new Vector3(world.x,world.y,-world.z);
        }
        public Vector3 RotateBase(int index,Vector3 original,Vector3 worldAxis,float angle)
        {
            var transform=PropTransform(index);var parent=transform?transform.parent:null;
            Vector3 axis=parent?parent.InverseTransformVector(worldAxis).normalized:worldAxis;
            if(parent&&parent.localToWorldMatrix.determinant<0)angle=-angle;
            Quaternion value=Quaternion.AngleAxis(angle,axis)*StageBackground.NativeRotation(original);
            return NativeAngles(value,original);
        }
        public Vector3 RotationKey(Vector3 original,Vector3 changed,Vector3 animated)
            =>NativeAngles(Quaternion.Inverse(StageBackground.NativeRotation(original))*
                StageBackground.NativeRotation(changed)*StageBackground.NativeRotation(animated),animated);
        static Vector3 NativeAngles(Quaternion value,Vector3 original)
        {
            Vector3 euler=value.eulerAngles;
            var result=new Vector3(euler.y,-euler.x,euler.z);
            for(int i=0;i<3;i++)result[i]=original[i]+Mathf.DeltaAngle(original[i],result[i]);
            return result;
        }
        public Ray ScreenRay(Vector2 mouse,Rect canvas)
            =>Camera.ViewportPointToRay(new Vector3((mouse.x-canvas.x)/canvas.width,1-(mouse.y-canvas.y)/canvas.height,0));
        public Bounds? PropBounds(int index)
        {
            var t=PropTransform(index);if(!t)return null;
            Bounds? bounds=null;
            if(!stageBoundsRenderers.TryGetValue(index,out var renderers))
            {renderers=stage.SelectionRenderers(index).Cast<Renderer>().ToArray();stageBoundsRenderers.Add(index,renderers);}
            foreach(var r in renderers)
            {
                if(!bounds.HasValue)bounds=r.bounds;
                else {var combined=bounds.Value;combined.Encapsulate(r.bounds);bounds=combined;}
            }
            return bounds;
        }
        void DisposeScene()
        {
            stagePickMeshes.Clear();stagePickRenderers=null;stageBoundsRenderers.Clear();
            frameCached=false;lastAuthoring=false;railRoot=null;
            DisposeSelection();
            foreach(var m in markers)m.Dispose();markers.Clear();visibleNoteIds.Clear();
            markerById.Clear();selectedNoteIds.Clear();noteSelectionReady=false;
            avatar?.Dispose();avatar=null;
            particles?.Dispose();particles=null;overlay?.Dispose();overlay=null;
            rail?.Dispose();rail=null;background?.Dispose();background=null;stage?.Dispose();stage=null;
            skyEnvironment?.Dispose();skyEnvironment=null;
            if(sustain)Object.DestroyImmediate(sustain);sustain=null;
            if(beatGuideMesh)Object.DestroyImmediate(beatGuideMesh);beatGuideMesh=null;
            if(beatGuideMaterial)Object.DestroyImmediate(beatGuideMaterial);beatGuideMaterial=null;
            BeatGuides.Clear();
            if(worldCamera)worldCamera.enabled=false;worldCamera=null;
            if(worldRoot)
            {
                worldRoot.SetActive(false);
                if(Application.isPlaying)Object.Destroy(worldRoot);else Object.DestroyImmediate(worldRoot);
            }
            worldRoot=null;noteRoot=null;
        }
        void DisposeResources()
        { skin?.Dispose();skin=null;effects?.Dispose();effects=null;models?.Dispose();skinArchive?.Dispose();effectArchive?.Dispose(); }
        public void Dispose(){ReleaseModelThumbnails();DisposeScene();DisposeResources();}
        static bool Finite(Vector3 p)=>!float.IsNaN(p.x)&&!float.IsInfinity(p.x)&&!float.IsNaN(p.y)&&
            !float.IsInfinity(p.y)&&!float.IsNaN(p.z)&&!float.IsInfinity(p.z);
    }
}
