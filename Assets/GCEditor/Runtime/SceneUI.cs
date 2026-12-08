using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace GCEditor.SceneUI
{
    enum MouseCursor {ResizeVertical,ResizeHorizontal}
    enum MessageType {None,Info,Warning,Error}
    sealed class AppSettings
    {
        public static string GetString(string k,string value="")=>PlayerPrefs.GetString(k,value);
        public static void SetString(string k,string v){PlayerPrefs.SetString(k,v);PlayerPrefs.Save();}
        public static bool GetBool(string k,bool value=false)=>PlayerPrefs.GetInt(k,value?1:0)!=0;
        public static void SetBool(string k,bool v){PlayerPrefs.SetInt(k,v?1:0);PlayerPrefs.Save();}
    }
    static class UiStyles
    {
        public static readonly Color Rail=new Color(.34f,.78f,.95f);
        public static readonly Color Warning=new Color(1,.72f,.3f);
        public static readonly Color Accent=new Color(.24f,.78f,.68f);
        public static readonly Color Panel=new Color(.145f,.15f,.16f);
        public static readonly Color Divider=new Color(.23f,.24f,.26f);
        public static readonly Color Timing=new Color(1,.76f,.32f),Appearance=new Color(.32f,.82f,.67f),
            Direction=new Color(.38f,.73f,1),Motion=new Color(.8f,.63f,.96f),
            Effects=new Color(1,.52f,.67f),Advanced=new Color(.67f,.7f,.74f),
            Stage=new Color(.62f,.83f,.4f),Sky=new Color(.4f,.85f,.9f);
        static GUIStyle section;
        public static GUIStyle sectionLabel=>section??(section=new GUIStyle(GUI.skin.label){
            fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleLeft,padding=new RectOffset(10,4,2,2)});
        static GUIStyle bold,mini,miniBold,muted,wrapped,toolbarStyle,button,search,wheel,status,toast;
        public static GUIStyle boldLabel=>bold??(bold=new GUIStyle(GUI.skin.label){fontStyle=FontStyle.Bold});
        public static GUIStyle miniLabel=>mini??(mini=new GUIStyle(GUI.skin.label){fontSize=12});
        public static GUIStyle miniBoldLabel=>miniBold??(miniBold=new GUIStyle(miniLabel){fontStyle=FontStyle.Bold});
        public static GUIStyle wordWrappedLabel=>wrapped??(wrapped=new GUIStyle(GUI.skin.label){wordWrap=true});
        public static GUIStyle wordWrappedMiniLabel=>wordWrappedLabel;
        public static GUIStyle whiteLabel=>GUI.skin.label;
        public static GUIStyle whiteMiniLabel=>miniLabel;
        public static GUIStyle centeredGreyMiniLabel
        {
            get
            {
                if(muted==null)
                {muted=new GUIStyle(miniLabel){alignment=TextAnchor.MiddleCenter};muted.normal.textColor=new Color(.65f,.68f,.72f);}
                return muted;
            }
        }
        public static GUIStyle toolbar=>toolbarStyle??(toolbarStyle=new GUIStyle(GUI.skin.box){padding=new RectOffset(3,3,1,1),margin=new RectOffset(0,0,0,0)});
        public static GUIStyle toolbarButton=>button??(button=new GUIStyle(GUI.skin.button){padding=new RectOffset(5,5,2,2),margin=new RectOffset(1,1,1,1),fontSize=13,fixedHeight=24});
        public static GUIStyle toolbarDropDown=>toolbarButton;
        public static GUIStyle miniButton=>toolbarButton;
        public static GUIStyle toolbarSearchField=>search??(search=new GUIStyle(GUI.skin.textField){fixedHeight=24});
        public static GUIStyle wheelLabel=>wheel??(wheel=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,fontSize=12,wordWrap=true});
        public static GUIStyle statusLabel=>status??(status=new GUIStyle(GUI.skin.label){fontSize=12,clipping=TextClipping.Clip});
        public static GUIStyle toastLabel=>toast??(toast=new GUIStyle(GUI.skin.label){wordWrap=true,fontSize=13,padding=new RectOffset(14,12,8,8)});
    }
    static class UiMotion
    {
        sealed class Segment{public float Position;public double Time;}
        static readonly Dictionary<int,Segment> segments=new Dictionary<int,Segment>();
        public static bool Enabled=true;
        internal static float Progress(double elapsed,double duration)
        {
            float t=(float)Math.Max(0,Math.Min(1,elapsed/Math.Max(.001,duration)));
            return 1-(1-t)*(1-t)*(1-t);
        }
        internal static float Approach(float current,float target,double elapsed)
            =>Mathf.Lerp(current,target,(float)(1-Math.Exp(-Math.Max(0,elapsed)*22)));
        public static int Segmented(int selected,string[] labels,params GUILayoutOption[] options)
            =>Segmented(selected,labels.Select(s=>new GUIContent(s)).ToArray(),options);
        public static int Segmented(int selected,GUIContent[] labels,params GUILayoutOption[] options)
        {
            int id=GUIUtility.GetControlID(FocusType.Passive);
            int next=GUILayout.Toolbar(selected,labels,UiStyles.toolbarButton,options);
            if(Event.current.type!=EventType.Repaint||labels.Length==0)return next;
            Rect rect=GUILayoutUtility.GetLastRect();
            double now=Time.realtimeSinceStartupAsDouble;
            if(!segments.TryGetValue(id,out var state))
            {
                if(segments.Count>256)segments.Clear();
                segments[id]=state=new Segment{Position=next,Time=now};
            }
            state.Position=Enabled?Approach(state.Position,next,now-state.Time):next;state.Time=now;
            float width=rect.width/labels.Length;
            UiDraw.DrawRect(new Rect(rect.x+state.Position*width+3,rect.yMax-2,Math.Max(0,width-6),2),UiStyles.Accent);
            return next;
        }
        public static void Release()=>segments.Clear();
    }
    static class UiInput
    {
        static readonly Dictionary<string,Texture2D> icons=new Dictionary<string,Texture2D>();
        static readonly Dictionary<string,string> iconLabels=new Dictionary<string,string>{
            {"SaveAs","▣"},{"d_FolderOpened Icon","▤"},{"UndoHistory","↶"},{"Redo","↷"},{"PlayButton","▶"},{"PauseButton","Ⅱ"},
            {"Animation.FirstKey","|◀"},{"Animation.Play","▶"},{"PreMatQuad","■"},{"TreeEditor.Trash","×"},{"AudioSettings","⚙"},
            {"TreeEditor.Duplicate","⧉"},{"editicon.sml","✎"},{"MoveTool","↔"},{"RotateTool","↻"},{"ScaleTool","⤢"},{"SceneViewOrtho","⌂"},
            {"ViewToolOrbit","手"},{"scenevis_visible_hover","◉"},{"scenevis_hidden_hover","○"}};
        public static float labelWidth=100;
        public static bool editingTextField=>UiLayout.EditingField||!string.IsNullOrEmpty(GUI.GetNameOfFocusedControl())&&
            (GUI.GetNameOfFocusedControl().StartsWith("field")||editingTextArea);
        public static bool editingTextArea=>GUI.GetNameOfFocusedControl()?.StartsWith("area")==true;
        public static void AddCursorRect(Rect rect,MouseCursor cursor){}
        public static GUIContent IconContent(string name)
        {
            if(!icons.TryGetValue(name,out var texture))
            {
                string file=System.IO.Path.Combine(Application.streamingAssetsPath,"Icons",name.Replace('/','_')+".png");
                if(System.IO.File.Exists(file)){texture=new Texture2D(2,2,TextureFormat.RGBA32,false);texture.LoadImage(System.IO.File.ReadAllBytes(file));}
                icons[name]=texture;
            }
            if(texture)return new GUIContent(texture);
            return new GUIContent(iconLabels.TryGetValue(name,out var label)?label:name);
        }
    }
    static class UiDraw
    {
        static readonly Stack<bool> checks=new Stack<bool>();
        public static bool showMixedValue;
        public static void BeginChangeCheck(){checks.Push(GUI.changed);GUI.changed=false;}
        public static bool EndChangeCheck(){bool change=GUI.changed;GUI.changed=checks.Pop()||change;return change;}
        public static void DrawRect(Rect rect,Color color){var previous=GUI.color;GUI.color=color;GUI.DrawTexture(rect,Texture2D.whiteTexture);GUI.color=previous;}
        public sealed class DisabledScope:IDisposable
        {readonly bool old;public DisabledScope(bool disabled){old=GUI.enabled;GUI.enabled=old&&!disabled;}public void Dispose(){GUI.enabled=old;}}
    }
    static class UiLayout
    {
        static int numberDrag;
        static double numberStart,numberDelta;
        public static bool NumberDragging=>numberDrag!=0;
        public static int ColorTransaction {get;private set;}
        static int nextColorTransaction;
        public static void ReleaseNumberDrag(){numberDrag=0;NumberDragChanged=false;}
        public static bool NumberDragChanged {get;private set;}
        public static void BeginFrame(){if(numberDrag==0)NumberDragChanged=false;}
        public static void CancelFocusedEdit()
        {
            string name=activeField??GUI.GetNameOfFocusedControl();activeField=null;
            if(name!=null&&name.StartsWith("field")&&int.TryParse(name.Substring(5),out int id))
            {activeEdits.Remove(id);edits.Remove(id);}
        }
        internal static void ResetFieldEdits()
        {
            // A different selection must not inherit an old field's delayed commit.
            if(numberDrag!=0&&GUIUtility.hotControl==numberDrag)GUIUtility.hotControl=0;
            ClearFieldEditState();
            GUI.FocusControl(null);
        }
        internal static void ClearFieldEditState()
        {
            numberDrag=0;NumberDragChanged=false;
            activeField=null;activeEdits.Clear();changedNumbers.Clear();edits.Clear();
            fieldRects.Clear();
        }
        public static double ScrubNumber(double start,double pixels,bool integer,bool fast,bool fine)
        {
            double sensitivity=integer?1:Math.Max(.01,Math.Pow(Math.Max(1,Math.Abs(start)),.5)*.03);
            double result=start+pixels*sensitivity*(fast?3:1)*(fine?.1:1);
            return integer?Math.Max(int.MinValue,Math.Min(int.MaxValue,Math.Round(result))):result;
        }
        static readonly Dictionary<int,string> edits=new Dictionary<int,string>();
        static readonly HashSet<int> activeEdits=new HashSet<int>();
        static readonly HashSet<int> changedNumbers=new HashSet<int>();
        static readonly Dictionary<string,Rect> fieldRects=new Dictionary<string,Rect>();
        static readonly HashSet<string> drawnFields=new HashSet<string>();
        static string activeField;
        static bool fieldMouseDown;
        static Vector2 fieldMouse;
        public static bool EditingField=>activeField!=null;
        static void RestoreFieldFocus(string name){if(activeField==name)GUI.FocusControl(name);}
        public static void BeginFields()
        {
            ColorTransaction=0;
            drawnFields.Clear();
            var e=Event.current;
            fieldMouseDown=e.type==EventType.MouseDown;fieldMouse=SceneSurface.ToRoot(e.mousePosition);
            if(e.type==EventType.MouseDown&&UiInput.editingTextField)
            {
                string name=activeField??GUI.GetNameOfFocusedControl();
                if(!fieldRects.TryGetValue(name,out var rect)||!rect.Contains(SceneSurface.ToRoot(e.mousePosition)))
                {activeField=null;GUI.FocusControl(null);}
            }
        }
        static void RememberField(string name)
        {
            drawnFields.Add(name);
            if(fieldMouseDown&&GUI.enabled&&fieldRects.TryGetValue(name,out var existing)&&existing.Contains(fieldMouse))
            {activeField=name;GUI.FocusControl(name);}
            if(Event.current.type!=EventType.Repaint)return;
            var rect=GUILayoutUtility.GetLastRect();
            fieldRects[name]=new Rect(SceneSurface.ToRoot(rect.position),rect.size);
        }
        public static void EndFields()
        {
            if(Event.current.type!=EventType.Repaint)return;
            string focused=activeField??GUI.GetNameOfFocusedControl();
            if(activeField!=null&&!drawnFields.Contains(activeField))activeField=null;
            if(UiInput.editingTextField&&!drawnFields.Contains(focused))GUI.FocusControl(null);
            foreach(string name in fieldRects.Keys.Where(n=>!drawnFields.Contains(n)).ToArray())fieldRects.Remove(name);
        }
        public static int FieldScope;
        static int FieldId()=>unchecked(GUIUtility.GetControlID(FieldScope,FocusType.Keyboard)*397^FieldScope);
        static readonly Dictionary<int,int> choices=new Dictionary<int,int>();
        static int Label(string label)
        {if(!string.IsNullOrEmpty(label))GUILayout.Label(label,GUILayout.Width(label.Length==1?14:Math.Min(UiInput.labelWidth,100)));return FieldId();}
        public static string TextField(string value,GUIStyle style,params GUILayoutOption[] options)
        {int id=FieldId();string name="field"+id;RestoreFieldFocus(name);GUI.SetNextControlName(name);
            string result=GUILayout.TextField(value??"",style,options);RememberField(name);return result;}
        public static string TextField(string value,params GUILayoutOption[] options)=>TextField(value,GUI.skin.textField,options);
        public static string TextField(string label,string value,params GUILayoutOption[] options)
        {using(new GUILayout.HorizontalScope()){Label(label);return TextField(value,options);}}
        public static string DelayedTextField(string label,string value,params GUILayoutOption[] options)
        {using(new GUILayout.HorizontalScope()){Label(label);return DelayedTextField(value,options);}}
        public static string DelayedTextField(string value,params GUILayoutOption[] options)
        {
            int id=FieldId();string name="field"+id;RestoreFieldFocus(name);
            bool focused=activeField==name||GUI.GetNameOfFocusedControl()==name;
            string text=(focused||activeEdits.Contains(id))&&edits.TryGetValue(id,out var current)?current:value??"";
            bool before=GUI.changed;GUI.SetNextControlName(name);
            string next=GUILayout.TextField(text,options);edits[id]=next;RememberField(name);
            bool nowFocused=GUI.GetNameOfFocusedControl()==name;
            if(nowFocused)activeEdits.Add(id);
            bool commit=nowFocused&&Event.current.rawType==EventType.KeyDown&&
                (Event.current.keyCode==KeyCode.Return||Event.current.keyCode==KeyCode.KeypadEnter)||
                !nowFocused&&activeEdits.Contains(id);
            GUI.changed=before;
            if(!commit)return value;
            activeEdits.Remove(id);GUI.changed=before||next!=value;return next;
        }
        internal static string FormatNumber(double value,bool integer)
        {
            if(double.IsNaN(value)||double.IsInfinity(value))return value.ToString(CultureInfo.InvariantCulture);
            if(integer)return value.ToString("0",CultureInfo.InvariantCulture);
            return Math.Abs(value)<.000005?"0":value.ToString("0.#####",CultureInfo.InvariantCulture);
        }
        static double Number(string label,double value,bool integer,params GUILayoutOption[] options)
        {
            using(new GUILayout.HorizontalScope())
            {
                int id=Label(label);string name="field"+id;
                Rect handle=string.IsNullOrEmpty(label)?default:GUILayoutUtility.GetLastRect();
                var e=Event.current;
                if(!string.IsNullOrEmpty(label)&&GUI.enabled&&e.type==EventType.MouseDown&&e.button==0&&
                    handle.Contains(e.mousePosition)&&GUIUtility.hotControl==0)
                {
                    numberDrag=id;numberStart=double.IsNaN(value)||double.IsInfinity(value)?0:value;numberDelta=0;
                    NumberDragChanged=false;GUIUtility.hotControl=id;GUI.FocusControl(null);e.Use();
                }
                if(numberDrag==id&&GUIUtility.hotControl==id)
                {
                    if(e.type==EventType.MouseDrag)
                    {
                        numberDelta+=e.delta.x*(e.shift?3:1)*((e.control||e.command)?.1:1);
                        double result=ScrubNumber(numberStart,numberDelta,integer,false,false);
                        NumberDragChanged|=result!=value;
                        GUI.changed|=result!=value;value=result;edits.Remove(id);activeEdits.Remove(id);changedNumbers.Remove(id);e.Use();
                    }
                    if(e.type==EventType.MouseUp)
                    {numberDrag=0;GUIUtility.hotControl=0;e.Use();}
                }
                RestoreFieldFocus(name);
                bool focused=activeField==name||GUI.GetNameOfFocusedControl()==name;
                string text=(focused||activeEdits.Contains(id))&&edits.TryGetValue(id,out var current)?current:FormatNumber(value,integer);
                bool before=GUI.changed;GUI.SetNextControlName(name);
                string next=GUILayout.TextField(text,options);edits[id]=next;RememberField(name);
                if(next!=text)changedNumbers.Add(id);
                if(GCEditorModals.TraceInput&&(Event.current.rawType==EventType.KeyDown||Event.current.rawType==EventType.MouseDown||Event.current.rawType==EventType.MouseUp))
                    Debug.Log("GC_FIELD label="+label+" id="+id+" name="+name+" focused="+GUI.GetNameOfFocusedControl()+" key="+Event.current.keyCode+" char="+(int)Event.current.character+" before="+text+" after="+next+" keyboard="+GUIUtility.keyboardControl);
                bool nowFocused=GUI.GetNameOfFocusedControl()==name;
                if(nowFocused)activeEdits.Add(id);
                bool commit=nowFocused&&Event.current.rawType==EventType.KeyDown&&(Event.current.keyCode==KeyCode.Return||Event.current.keyCode==KeyCode.KeypadEnter)||
                    !nowFocused&&activeEdits.Contains(id);
                GUI.changed=before;
                if(commit)
                {
                    activeEdits.Remove(id);
                    if(!changedNumbers.Remove(id))return value;
                    if(double.TryParse(next,NumberStyles.Float,CultureInfo.InvariantCulture,out double result)&&!double.IsInfinity(result)&&!double.IsNaN(result))
                    {result=integer?Math.Round(result):result;GUI.changed=before||result!=value;return result;}
                }
                GUI.changed=before;return value;
            }
        }
        public static double DoubleField(string label,double value,params GUILayoutOption[] options)=>Number(label,value,false,options);
        public static double DelayedDoubleField(string label,double value,params GUILayoutOption[] options)=>Number(label,value,false,options);
        public static int IntField(string label,int value,params GUILayoutOption[] options)=>(int)Number(label,value,true,options);
        public static int DelayedIntField(string label,int value,params GUILayoutOption[] options)=>(int)Number(label,value,true,options);
        public static bool Toggle(string label,bool value,params GUILayoutOption[] options)
        {using(new GUILayout.HorizontalScope()){Label(label);return GUILayout.Toggle(value,"",options);}}
        internal static Color SettingColor(string label)
        {
            switch(label)
            {
                case "音符移动":case "移动时间细节":return UiStyles.Motion;
                case "小节圆环":case "轨迹可视时间":case "原谱区段速度调整":return UiStyles.Rail;
                case "场景与资源":return UiStyles.Stage;
                case "精确时间":return UiStyles.Timing;
                case "原始数据块":case "精确数值":return UiStyles.Advanced;
                default:return UiStyles.Appearance;
            }
        }
        static Rect SectionRect(string label,Color accent)
        {
            Rect rect=GUILayoutUtility.GetRect(1,26,GUILayout.ExpandWidth(true));
            bool hover=rect.Contains(Event.current.mousePosition);
            UiDraw.DrawRect(rect,new Color(accent.r,accent.g,accent.b,hover?.16f:.09f));
            UiDraw.DrawRect(new Rect(rect.x,rect.y,3,rect.height),accent);
            return rect;
        }
        public static void SectionHeader(string label,Color accent)
        {GUI.Label(SectionRect(label,accent),label,UiStyles.sectionLabel);}
        public static bool Foldout(bool value,string label,bool toggleOnLabelClick=false)
            =>GUI.Toggle(SectionRect(label,SettingColor(label)),value,(value?"▾ ":"▸ ")+label,UiStyles.sectionLabel);
        public static int CategoryTabs(int selected,string[] labels,Color[] colors,params GUILayoutOption[] options)
        {
            int next=UiMotion.Segmented(selected,labels,options);
            if(Event.current.type!=EventType.Repaint||labels.Length==0||colors.Length==0)return next;
            Rect rect=GUILayoutUtility.GetLastRect();float width=rect.width/labels.Length;
            for(int i=0;i<labels.Length;i++)
            {
                Color color=colors[i%colors.Length];
                UiDraw.DrawRect(new Rect(rect.x+i*width+2,rect.y,Math.Max(0,width-4),2),color);
                if(i==next)UiDraw.DrawRect(new Rect(rect.x+i*width+2,rect.yMax-3,Math.Max(0,width-4),3),color);
            }
            return next;
        }
        public static string TextArea(string value,params GUILayoutOption[] options)
        {int id=FieldId();string name="area"+id;GUI.SetNextControlName(name);
            string result=GUILayout.TextArea(value,options);RememberField(name);return result;}
        public static int Popup(int value,string[] items,params GUILayoutOption[] options)=>Popup("",value,items,options);
        public static int Popup(string label,int value,string[] items,params GUILayoutOption[] options)
        {
            using(new GUILayout.HorizontalScope())
            {
                int id=Label(label);
                if(choices.TryGetValue(id,out int selected)){choices.Remove(id);value=selected;GUI.changed=true;}
                if(GUILayout.Button((value>=0&&value<items.Length?items[value]:"—")+" ▾",UiStyles.toolbarButton,options))
                {
                    var menu=new UiMenu();
                    for(int i=0;i<items.Length;i++){int choice=i;menu.AddItem(new GUIContent(items[i]),value==i,()=>choices[id]=choice);}
                    menu.ShowAsContext();
                }
                return value;
            }
        }
        public static int IntSlider(string label,int value,int min,int max)
        {using(new GUILayout.HorizontalScope()){Label(label);value=(int)GUILayout.HorizontalSlider(value,min,max);return (int)Number("",value,true,GUILayout.Width(48));}}
        public static Vector3 Vector3Field(string label,Vector3 value)
        {
            GUILayout.Label(label,UiStyles.miniLabel);
            using(new GUILayout.HorizontalScope())
            {value.x=(float)Number("X",value.x,false,GUILayout.MinWidth(35));value.y=(float)Number("Y",value.y,false,GUILayout.MinWidth(35));value.z=(float)Number("Z",value.z,false,GUILayout.MinWidth(35));}
            return value;
        }
        public static Color ColorField(string label,Color value)
        {
            int id=GUIUtility.GetControlID("GCEditor.ColorField".GetHashCode(),FocusType.Passive);
            using(new GUILayout.HorizontalScope())
            {
                GUILayout.Label(label,GUILayout.Width(80));
                var color=GUI.backgroundColor;GUI.backgroundColor=value;
                if(GUILayout.Button("",GUILayout.Width(30),GUILayout.Height(22)))
                {
                    int transaction=++nextColorTransaction;
                    ColorPicker.Open(value,c=>colorValues[id]=(c,transaction));
                }
                Rect swatch=GUILayoutUtility.GetLastRect();
                UiDraw.DrawRect(new Rect(swatch.x+3,swatch.y+3,swatch.width-6,swatch.height-6),value);
                GUI.backgroundColor=color;
                if(colorValues.TryGetValue(id,out var picked))
                {
                    colorValues.Remove(id);
                    if(value!=picked.color){value=picked.color;ColorTransaction=picked.transaction;GUI.changed=true;}
                }
                GUILayout.Label(ColorUtility.ToHtmlStringRGBA(value),UiStyles.miniLabel);
                return value;
            }
        }
        static readonly Dictionary<int,(Color color,int transaction)> colorValues=new Dictionary<int,(Color,int)>();
        public static void HelpBox(string message,MessageType type)=>GUILayout.Label(message,UiStyles.wordWrappedLabel);
    }
    sealed class UiMenu
    {
        internal readonly List<PopupLayer.Item> Items=new List<PopupLayer.Item>();
        public void AddItem(GUIContent content,bool selected,Action action)=>Items.Add(new PopupLayer.Item{Label=content.text,Action=action,Selected=selected});
        public void AddPreviewItem(GUIContent content,Func<Texture2D> preview,Action action)
            =>Items.Add(new PopupLayer.Item{Label=content.text,Preview=preview,Action=action});
        public void AddDisabledItem(GUIContent content)=>Items.Add(new PopupLayer.Item{Label=content.text});
        public void AddSeparator(string path)=>Items.Add(new PopupLayer.Item{Label=""});
        public void ShowAsContext()=>PopupLayer.Open(Items,SceneSurface.ToRoot(Event.current.mousePosition));
        public void ShowAsWheel()=>PopupLayer.OpenWheel(Items,SceneSurface.ToRoot(Event.current.mousePosition));
    }
    static class PopupLayer
    {
        const int WindowId=872099;
        internal sealed class Item{public string Label;public Action Action;public bool Selected;public Func<Texture2D> Preview;}
        static List<Item> items;
        public static bool Active=>items!=null||ColorPicker.Active;
        static Rect rect;
        static Vector2 scroll;
        static string query="";
        static bool wheel,wheelMoved,leftPressed;
        static double wheelOpened,wheelPainted;
        static readonly float[] wheelHover=new float[8];
        static Vector2 wheelOrigin;
        static readonly Dictionary<(int count,int sector),Texture2D> wheelSlices=
            new Dictionary<(int count,int sector),Texture2D>();
        static Texture2D wheelBackground;
        public static void OpenWheel(List<Item> values,Vector2 mouse)
        {
            items=values.Where(i=>i.Action!=null&&!string.IsNullOrEmpty(i.Label)).ToList();
            if(items.Count>8)throw new InvalidOperationException("右键轮盘最多容纳八项操作。");
            if(items.Count==0){items=null;return;}
            wheel=true;wheelMoved=leftPressed=false;wheelOrigin=mouse;
            wheelOpened=wheelPainted=Time.realtimeSinceStartupAsDouble;
            Array.Clear(wheelHover,0,wheelHover.Length);
            float size=Mathf.Min(240,Mathf.Min(SceneSurface.Width,SceneSurface.Height)-16);
            rect=new Rect(Mathf.Clamp(mouse.x-size/2,8,Mathf.Max(8,SceneSurface.Width-size-8)),
                Mathf.Clamp(mouse.y-size/2,8,Mathf.Max(8,SceneSurface.Height-size-8)),size,size);
            GUI.FocusControl(null);
        }
        internal static int WheelIndex(Vector2 delta,int count,float radius)
        {
            float distance=delta.magnitude;
            if(count<=0||distance<radius*.28f||distance>radius)return -1;
            double angle=Math.Atan2(delta.x,-delta.y)*180/Math.PI;
            return ((int)Math.Floor((angle+360+180.0/count)/(360.0/count)))%count;
        }
        static void DrawWheel()
        {
            var e=Event.current;float radius=rect.width/2;
            int hover=WheelIndex(e.mousePosition-rect.center,items.Count,radius);
            if(e.isMouse&&(e.mousePosition-wheelOrigin).sqrMagnitude>144)wheelMoved=true;
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape)
            {items=null;e.Use();return;}
            if(e.type==EventType.MouseDown&&e.button==1){items=null;e.Use();return;}
            if(e.type==EventType.MouseDown&&e.button==0)
            {
                if(hover<0){items=null;e.Use();return;}
                leftPressed=true;e.Use();
            }
            if(e.type==EventType.MouseUp&&(e.button==0&&leftPressed||e.button==1&&wheelMoved))
            {
                Action action=hover>=0?items[hover].Action:null;
                items=null;e.Use();action?.Invoke();return;
            }
            if(e.type==EventType.Repaint)
            {
                double now=Time.realtimeSinceStartupAsDouble,elapsed=now-wheelPainted;wheelPainted=now;
                Color previous=GUI.color;
                float opacity=UiMotion.Enabled?UiMotion.Progress(now-wheelOpened,.14):1;
                GUI.color=previous*new Color(1,1,1,opacity);
                if(!wheelBackground)
                {
                    const int size=256;var pixels=new Color32[size*size];
                    for(int y=0;y<size;y++)for(int x=0;x<size;x++)
                        if(new Vector2(x+.5f-size/2,y+.5f-size/2).sqrMagnitude<size*size*.25f*.28f*.28f)
                            pixels[y*size+x]=new Color(.08f,.09f,.10f,FloatingPanel.Opacity);
                    wheelBackground=new Texture2D(size,size,TextureFormat.RGBA32,false)
                    {name="Context wheel background",hideFlags=HideFlags.HideAndDontSave};
                    wheelBackground.SetPixels32(pixels);wheelBackground.Apply(false,true);
                }
                GUI.DrawTexture(rect,wheelBackground);
                for(int i=0;i<items.Count;i++)
                {
                    // Precompute sectors so GUI scaling cannot displace rotated wedges.
                    var key=(items.Count,i);
                    if(!wheelSlices.TryGetValue(key,out var wedge)||!wedge)
                    {
                        const int size=256;var pixels=new Color32[size*size];
                        for(int y=0;y<size;y++)for(int x=0;x<size;x++)
                        {
                            var delta=new Vector2(x+.5f-size/2,size/2-y-.5f);
                            if(WheelIndex(delta,items.Count,size/2)==i)pixels[y*size+x]=Color.white;
                        }
                        var texture=new Texture2D(size,size,TextureFormat.RGBA32,false)
                        {name="Context wheel wedge",hideFlags=HideFlags.HideAndDontSave};
                        texture.SetPixels32(pixels);texture.Apply(false,true);wheelSlices[key]=wedge=texture;
                    }
                    wheelHover[i]=UiMotion.Enabled?UiMotion.Approach(wheelHover[i],i==hover?1:0,elapsed):(i==hover?1:0);
                    Color color=GUI.color;
                    Color highlight=items[i].Label=="删除"?new Color(.64f,.23f,.27f):new Color(.15f,.53f,.56f);
                    highlight.a=FloatingPanel.Opacity;
                    GUI.color=color*Color.Lerp(new Color(.12f,.14f,.16f,FloatingPanel.Opacity),highlight,wheelHover[i]);
                    GUI.DrawTexture(rect,wedge);GUI.color=color;
                }
                var label=UiStyles.wheelLabel;
                for(int i=0;i<items.Count;i++)
                {
                    float a=i*2*Mathf.PI/items.Count;
                    Vector2 p=rect.center+new Vector2(Mathf.Sin(a),-Mathf.Cos(a))*radius*.74f;
                    GUI.Label(new Rect(p.x-30,p.y-17,60,34),items[i].Label,label);
                }
                GUI.Label(new Rect(rect.center.x-24,rect.center.y-17,48,34),"取消",label);
                GUI.color=previous;
            }
            if(e.isMouse||e.type==EventType.ScrollWheel)e.Use();
        }
        public static void Open(List<Item> values,Vector2 mouse)
        {
            wheel=false;items=values;query="";scroll=Vector2.zero;
            bool previews=values.Any(i=>i.Preview!=null);
            float width=Mathf.Min(SceneSurface.Width-16,previews?560:values.Count>60?380:320);
            float height=Mathf.Min(SceneSurface.Height-80,previews?600:values.Count*27+44);
            rect=new Rect(Mathf.Clamp(mouse.x,0,SceneSurface.Width-width),Mathf.Clamp(mouse.y,0,SceneSurface.Height-height),width,height);
        }
        public static void Release()
        {
            items=null;
            foreach(var texture in wheelSlices.Values)if(texture)UnityEngine.Object.DestroyImmediate(texture);
            wheelSlices.Clear();
            if(wheelBackground)UnityEngine.Object.DestroyImmediate(wheelBackground);
            wheelBackground=null;
        }
        public static void Draw()
        {
            if(!Active)return;
            int old=GUI.depth;GUI.depth=-200;
            try
            {
                // A root-sized transparent modal keeps root coordinates and owns input
                // even when the menu was opened from another GUI.Window.
                GUI.ModalWindow(WindowId,new Rect(0,0,SceneSurface.Width,SceneSurface.Height),
                    DrawWindow,GUIContent.none,GUIStyle.none);
                GUI.BringWindowToFront(WindowId);
            }
            finally{GUI.depth=old;}
        }
        static void DrawWindow(int id)=>DrawContents();
        static void DrawContents()
        {
            if(items==null){ColorPicker.Draw();return;}
            if(wheel){DrawWheel();return;}
            if(items.Any(i=>i.Preview!=null)){DrawPreviewGrid();return;}
            int old=GUI.depth;GUI.depth=-100;
            if(Event.current.type==EventType.MouseDown&&!rect.Contains(Event.current.mousePosition))
            {items=null;Event.current.Use();GUI.depth=old;return;}
            FloatingPanel.Background(rect);
            GUILayout.BeginArea(new Rect(rect.x+5,rect.y+5,rect.width-10,rect.height-10));
            if(items.Count>12)query=UiLayout.TextField(query,UiStyles.toolbarSearchField);
            scroll=GUILayout.BeginScrollView(scroll);
            Action action=null;
            foreach(var item in items)
            {
                if(item.Label==""){GUILayout.Space(5);continue;}
                if(query.Length>0&&item.Label.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
                using(new UiDraw.DisabledScope(item.Action==null))
                    if(GUILayout.Button((item.Selected?"✓ ":"")+item.Label,UiStyles.toolbarButton,GUILayout.Height(26)))action=item.Action;
            }
            GUILayout.EndScrollView();GUILayout.EndArea();
            if(action!=null){items=null;GUI.FocusControl(null);action();}
            else if(Event.current.type==EventType.KeyDown&&Event.current.keyCode==KeyCode.Escape){items=null;Event.current.Use();}
            GUI.depth=old;
        }
        static void DrawPreviewGrid()
        {
            int old=GUI.depth;GUI.depth=-100;
            var e=Event.current;
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape||
                e.type==EventType.MouseDown&&!rect.Contains(e.mousePosition))
            {items=null;e.Use();GUI.depth=old;return;}
            FloatingPanel.Background(rect);
            GUI.Label(new Rect(rect.x+12,rect.y+7,rect.width-52,24),"模型库",UiStyles.boldLabel);
            if(GUI.Button(new Rect(rect.xMax-35,rect.y+5,26,24),"×",UiStyles.toolbarButton))
            {items=null;GUI.depth=old;return;}
            GUILayout.BeginArea(new Rect(rect.x+10,rect.y+36,rect.width-20,28));
            query=UiLayout.TextField(query,UiStyles.toolbarSearchField);
            GUILayout.EndArea();
            var visible=items.Where(i=>query.Length==0||i.Label.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
            var viewport=new Rect(rect.x+8,rect.y+68,rect.width-16,rect.height-76);
            int columns=Math.Max(1,(int)((viewport.width-18)/120));
            float width=(viewport.width-18)/columns;const float height=112;
            int rows=(visible.Length+columns-1)/columns;
            scroll=GUI.BeginScrollView(viewport,scroll,new Rect(0,0,viewport.width-18,Math.Max(1,rows*height)));
            int first=Math.Max(0,(int)(scroll.y/height)*columns);
            int last=Math.Min(visible.Length,((int)((scroll.y+viewport.height)/height)+1)*columns);
            Action action=null;
            for(int i=first;i<last;i++)
            {
                var item=visible[i];
                var tile=new Rect(i%columns*width,i/columns*height,width-5,height-5);
                if(GUI.Button(tile,new GUIContent("",item.Label),UiStyles.toolbarButton))action=item.Action;
                if(e.type==EventType.Repaint)
                {
                    var image=item.Preview?.Invoke();
                    if(image)GUI.DrawTexture(new Rect(tile.x+5,tile.y+4,tile.width-10,76),image,ScaleMode.ScaleToFit,true);
                    else GUI.Label(new Rect(tile.x+6,tile.y+25,tile.width-12,24),"暂无预览",UiStyles.miniLabel);
                }
                GUI.Label(new Rect(tile.x+5,tile.y+82,tile.width-10,22),new GUIContent(item.Label,item.Label),UiStyles.miniLabel);
            }
            GUI.EndScrollView();
            if(visible.Length==0)GUI.Label(viewport,"没有匹配的模型",UiStyles.miniLabel);
            if(action!=null){items=null;GUI.FocusControl(null);action();}
            GUI.depth=old;
        }
    }
    static class FloatingPanel
    {
        internal const float Opacity=.7f;
        internal static void Background(Rect area,string title=null)
        {
            UiDraw.DrawRect(area,new Color(.10f,.11f,.12f,Opacity));
            UiDraw.DrawRect(new Rect(area.x,area.y,area.width,1),new Color(.65f,.68f,.72f,.3f));
            UiDraw.DrawRect(new Rect(area.x,area.yMax-1,area.width,1),new Color(0,0,0,.35f));
            if(!string.IsNullOrEmpty(title))
                GUI.Label(new Rect(area.x+12,area.y+3,area.width-24,24),title,UiStyles.boldLabel);
        }
        internal static Rect Constrain(Rect area,float width,float height)
        {
            area.width=Mathf.Min(area.width,Mathf.Max(1,width-16));
            area.height=Mathf.Min(area.height,Mathf.Max(1,height-16));
            area.x=Mathf.Clamp(area.x,8,Mathf.Max(8,width-area.width-8));
            area.y=Mathf.Clamp(area.y,8,Mathf.Max(8,height-area.height-8));
            return area;
        }
        internal static void Drag(ref Rect area,string name,float buttonsWidth=0)
        {
            area=Constrain(area,SceneSurface.Width,SceneSurface.Height);
            int control=GUIUtility.GetControlID(name.GetHashCode(),FocusType.Passive);
            var e=Event.current;
            var title=new Rect(area.x,area.y,Mathf.Max(0,area.width-buttonsWidth),26);
            if(e.type==EventType.MouseDown&&e.button==0&&GUIUtility.hotControl==0&&title.Contains(e.mousePosition))
            {GUIUtility.hotControl=control;GUI.FocusControl(null);e.Use();}
            if(GUIUtility.hotControl!=control)return;
            if(e.type==EventType.MouseDrag)
            {area.position+=e.delta;area=Constrain(area,SceneSurface.Width,SceneSurface.Height);e.Use();}
            if(e.type==EventType.MouseUp&&e.button==0){GUIUtility.hotControl=0;e.Use();}
        }
    }
    static class ColorPicker
    {
        static Color color,original;static Action<Color> commit;static Rect area;
        static float hue,saturation,brightness;
        static Texture2D wheel;
        static Vector2 scroll;
        static bool precise;
        static string hex;
        public static bool Active=>commit!=null;
        public static void Open(Color value,Action<Color> action)
        {
            color=original=value;SyncColor();commit=action;scroll=Vector2.zero;
            float width=Mathf.Min(396,SceneSurface.Width-16),height=Mathf.Min(540,SceneSurface.Height-16);
            area=new Rect((SceneSurface.Width-width)/2,(SceneSurface.Height-height)/2,width,height);
        }
        static void SyncColor()
        {
            Color.RGBToHSV(color,out float h,out saturation,out brightness);
            if(saturation>.0001f)hue=h;
            hex=ColorUtility.ToHtmlStringRGBA(color);
        }
        static void ApplyHsv()
        {
            float alpha=color.a;
            color=Color.HSVToRGB(hue,saturation,brightness);color.a=alpha;
            hex=ColorUtility.ToHtmlStringRGBA(color);
        }
        static void EnsureWheel()
        {
            if(wheel)return;
            const int size=192;
            wheel=new Texture2D(size,size,TextureFormat.RGBA32,false);
            wheel.name="Color selection wheel";wheel.hideFlags=HideFlags.HideAndDontSave;
            wheel.wrapMode=TextureWrapMode.Clamp;
            var pixels=new Color[size*size];
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                float dx=(x+.5f-size*.5f)/(size*.5f),dy=(y+.5f-size*.5f)/(size*.5f);
                float radius=Mathf.Sqrt(dx*dx+dy*dy);
                float angle=Mathf.Repeat(Mathf.Atan2(dy,dx)/(2*Mathf.PI),1);
                Color pixel=Color.HSVToRGB(angle,Mathf.Clamp01(radius),1);
                pixel.a=Mathf.Clamp01((1-radius)*size*.5f);
                pixels[y*size+x]=pixel;
            }
            wheel.SetPixels(pixels);wheel.Apply(false,true);
        }
        static void DrawWheel(Rect rect)
        {
            EnsureWheel();
            GUI.DrawTexture(rect,wheel);
            Vector2 center=rect.center;
            float radius=rect.width*.5f;
            int id=GUIUtility.GetControlID(FocusType.Passive);
            var e=Event.current;
            if(e.type==EventType.MouseDown&&e.button==0&&Vector2.Distance(e.mousePosition,center)<=radius)
            {GUIUtility.hotControl=id;GUI.FocusControl(null);}
            if(GUIUtility.hotControl==id&&(e.type==EventType.MouseDown||e.type==EventType.MouseDrag))
            {
                Vector2 delta=e.mousePosition-center;
                saturation=Mathf.Clamp01(delta.magnitude/radius);
                if(saturation>.0001f)hue=Mathf.Repeat(Mathf.Atan2(-delta.y,delta.x)/(2*Mathf.PI),1);
                if(brightness<=.0001f)brightness=1;
                ApplyHsv();e.Use();
            }
            if(GUIUtility.hotControl==id&&e.type==EventType.MouseUp){GUIUtility.hotControl=0;e.Use();}
            var point=center+new Vector2(Mathf.Cos(hue*2*Mathf.PI),-Mathf.Sin(hue*2*Mathf.PI))*saturation*radius;
            var old=OverlayDraw.color;
            OverlayDraw.color=Color.black;OverlayDraw.DrawWireDisc(point,Vector3.forward,6);
            OverlayDraw.color=Color.white;OverlayDraw.DrawWireDisc(point,Vector3.forward,4);
            OverlayDraw.color=old;
        }
        static void Preview(Rect rect,Color value)
        {
            for(float y=rect.y;y<rect.yMax;y+=8)for(float x=rect.x;x<rect.xMax;x+=8)
            {
                bool light=((int)((x-rect.x)/8)+(int)((y-rect.y)/8))%2==0;
                UiDraw.DrawRect(new Rect(x,y,Mathf.Min(8,rect.xMax-x),Mathf.Min(8,rect.yMax-y)),
                    light?new Color(.7f,.7f,.7f):new Color(.35f,.35f,.35f));
            }
            UiDraw.DrawRect(rect,value);
        }
        public static void Draw()
        {
            if(commit==null)return;
            if(Event.current.type==EventType.KeyDown&&Event.current.keyCode==KeyCode.Escape)
            {var action=commit;commit=null;action(original);GUIUtility.hotControl=0;Event.current.Use();return;}
            Color previousColor=color;
            FloatingPanel.Drag(ref area,"GCEditor.ColorWindow");
            int oldDepth=GUI.depth;GUI.depth=-100;
            FloatingPanel.Background(area,"颜色");GUILayout.BeginArea(new Rect(area.x+12,area.y+28,area.width-24,area.height-40));
            scroll=GUILayout.BeginScrollView(scroll);
            using(new GUILayout.HorizontalScope())
            {
                float size=Mathf.Min(200,area.width-132);
                DrawWheel(GUILayoutUtility.GetRect(size,size,GUILayout.Width(size),GUILayout.Height(size)));
                GUILayout.Space(12);
                using(new GUILayout.VerticalScope())
                {
                    GUILayout.Label("原色",UiStyles.miniLabel);
                    Preview(GUILayoutUtility.GetRect(52,48,GUILayout.ExpandWidth(true)),original);
                    GUILayout.Space(10);
                    GUILayout.Label("新颜色",UiStyles.miniLabel);
                    Preview(GUILayoutUtility.GetRect(52,48,GUILayout.ExpandWidth(true)),color);
                    if(GUILayout.Button("还原")){color=original;SyncColor();}
                }
            }
            using(new GUILayout.HorizontalScope())
            {
                GUILayout.Label("亮度",GUILayout.Width(44));
                float next=GUILayout.HorizontalSlider(brightness,0,1);
                GUILayout.Label(Mathf.RoundToInt(next*100)+"%",GUILayout.Width(42));
                if(next!=brightness){brightness=next;ApplyHsv();}
            }
            using(new GUILayout.HorizontalScope())
            {
                GUILayout.Label("透明度",GUILayout.Width(44));
                float next=GUILayout.HorizontalSlider(color.a,0,1);
                GUILayout.Label(Mathf.RoundToInt(next*100)+"%",GUILayout.Width(42));
                if(next!=color.a){color.a=next;hex=ColorUtility.ToHtmlStringRGBA(color);}
            }
            using(new GUILayout.HorizontalScope())
            {
                GUILayout.Label("色值",GUILayout.Width(40));
                hex=UiLayout.TextField(hex);
                if(GUILayout.Button("应用",GUILayout.Width(44))&&ColorUtility.TryParseHtmlString("#"+hex.TrimStart('#'),out var parsed))
                {color=parsed;SyncColor();}
            }
            using(new GUILayout.HorizontalScope())
                foreach(var preset in new[]{Color.white,Color.black,Color.red,Color.green,Color.blue,Color.yellow,Color.cyan,Color.magenta})
                {
                    Color before=GUI.backgroundColor;GUI.backgroundColor=preset;
                    if(GUILayout.Button("",GUILayout.ExpandWidth(true),GUILayout.Height(26))){color=preset;SyncColor();}
                    var r=GUILayoutUtility.GetLastRect();UiDraw.DrawRect(new Rect(r.x+3,r.y+3,r.width-6,r.height-6),preset);
                    GUI.backgroundColor=before;
                }
            precise=UiLayout.Foldout(precise,"精确数值");
            if(precise)
            {
                string[] names={"红","绿","蓝","透明"};
                for(int i=0;i<4;i++)
                {
                    int next=UiLayout.DelayedIntField(names[i],Mathf.RoundToInt(color[i]*255));
                    if(next!=Mathf.RoundToInt(color[i]*255)){color[i]=Mathf.Clamp(next,0,255)/255f;SyncColor();}
                }
            }
            GUILayout.EndScrollView();
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("确定")){var action=commit;commit=null;action(color);}
                if(GUILayout.Button("取消")){var action=commit;commit=null;action(original);}
            }
            GUILayout.EndArea();GUI.depth=oldDepth;
            if(commit!=null&&color!=previousColor)commit(color);
        }
    }
    static class OverlayDraw
    {
        static readonly Dictionary<(int x,int y,int width),Texture2D> lines=new Dictionary<(int,int,int),Texture2D>();
        static readonly Queue<(int x,int y,int width)> lineOrder=new Queue<(int,int,int)>();
        public static Color color=Color.white;
        public static void BeginGUI(){}
        public static void EndGUI(){}
        static Material planeFill;
        static readonly Vector2[] polygonA=new Vector2[80],polygonB=new Vector2[80];
        public static void DrawSolidPolygon(Vector2[] points,int count,Color fill,Rect viewport)
        {
            if(Event.current.type!=EventType.Repaint||count<3||count>72)return;
            for(int i=0;i<count;i++)
            {if(!Finite(points[i]))return;polygonA[i]=points[i];}
            // Clip the convex polygon before issuing a single triangle batch.
            var input=polygonA;var output=polygonB;
            for(int edge=0;edge<4&&count>=3;edge++)
            {
                int written=0;
                float limit=edge==1?viewport.width:edge==3?viewport.height:0;
                Vector2 previous=input[count-1];
                float previousDistance=(edge<2?previous.x:previous.y)-limit;
                if(edge==1||edge==3)previousDistance=-previousDistance;
                for(int i=0;i<count;i++)
                {
                    Vector2 point=input[i];
                    float distance=(edge<2?point.x:point.y)-limit;
                    if(edge==1||edge==3)distance=-distance;
                    if((distance>=0)!=(previousDistance>=0))
                        output[written++]=previous+(point-previous)*(previousDistance/(previousDistance-distance));
                    if(distance>=0)output[written++]=point;
                    previous=point;previousDistance=distance;
                }
                count=written;var swap=input;input=output;output=swap;
            }
            if(count<3)return;
            for(int i=0;i<count;i++)input[i]=SceneSurface.ToRoot(input[i]);
            if(!planeFill)
            {
                var shader=Shader.Find("GrooveCoaster/Stage Vertex Color Transparent");
                if(!shader)return;
                planeFill=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
                planeFill.SetInt("_ZTest",(int)UnityEngine.Rendering.CompareFunction.Always);
            }
            GL.PushMatrix();
            try
            {
                GL.LoadPixelMatrix(0,SceneSurface.Width,SceneSurface.Height,0);
                if(!planeFill.SetPass(0))return;
                GL.Begin(GL.TRIANGLES);GL.Color(fill);
                GL.MultiTexCoord3(1,0,0,0);GL.TexCoord2(0,0);
                for(int i=1;i+1<count;i++)
                {
                    GL.Vertex3(input[0].x,input[0].y,0);
                    GL.Vertex3(input[i].x,input[i].y,0);
                    GL.Vertex3(input[i+1].x,input[i+1].y,0);
                }
                GL.End();
                GL.Begin(GL.LINES);
                var outline=fill;outline.a=.8f;GL.Color(outline);
                for(int i=0;i<count;i++)
                {
                    var next=input[(i+1)%count];
                    GL.Vertex3(input[i].x,input[i].y,0);GL.Vertex3(next.x,next.y,0);
                }
                GL.End();
            }
            finally{GL.PopMatrix();}
        }
        public static void DrawLine(Vector3 a,Vector3 b)=>Line(a,b,1);
        static void Line(Vector2 a,Vector2 b,float width)
        {
            if(Event.current.type!=EventType.Repaint||!Finite(a)||!Finite(b))return;
            var old=GUI.color;GUI.color=color;
            Vector2 delta=b-a;
            if(Mathf.Abs(delta.x)<.001f)
            {GUI.DrawTexture(new Rect(a.x-width*.5f,Mathf.Min(a.y,b.y),width,Mathf.Abs(delta.y)),Texture2D.whiteTexture);GUI.color=old;return;}
            if(Mathf.Abs(delta.y)<.001f)
            {GUI.DrawTexture(new Rect(Mathf.Min(a.x,b.x),a.y-width*.5f,Mathf.Abs(delta.x),width),Texture2D.whiteTexture);GUI.color=old;return;}
            // Rasterized segments keep drawing and hit testing in the same GUI clip coordinates.
            int count=Mathf.Max(1,Mathf.CeilToInt(Mathf.Max(Mathf.Abs(delta.x),Mathf.Abs(delta.y))/192));
            if(count>128){GUI.color=old;return;}
            for(int part=0;part<count;part++)
            {
                Vector2 start=a+delta*((float)part/count),end=a+delta*((float)(part+1)/count);
                int dx=Mathf.RoundToInt(end.x-start.x),dy=Mathf.RoundToInt(end.y-start.y);
                if(dx<0){var swap=start;start=end;end=swap;dx=-dx;dy=-dy;}
                var key=(dx,dy,Mathf.Max(1,Mathf.RoundToInt(width*4)));
                if(!lines.TryGetValue(key,out var texture)||!texture)
                {
                    if(lines.Count>=256)
                    {
                        var oldest=lineOrder.Dequeue();
                        if(lines.TryGetValue(oldest,out var expired)&&expired)UnityEngine.Object.Destroy(expired);
                        lines.Remove(oldest);
                    }
                    byte[] alpha=HitGeometry.LineRaster(dx,dy,key.Item3/4f,out int w,out int h,out _);
                    texture=new Texture2D(w,h,TextureFormat.RGBA32,false)
                    {name="Cached overlay segment",hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};
                    var pixels=new Color32[alpha.Length];
                    for(int pixel=0;pixel<pixels.Length;pixel++)pixels[pixel]=new Color32(255,255,255,alpha[pixel]);
                    texture.SetPixels32(pixels);texture.Apply(false,true);lines[key]=texture;lineOrder.Enqueue(key);
                }
                int padding=Mathf.CeilToInt(width*.5f+1);
                GUI.DrawTexture(new Rect(start.x-padding,start.y+Mathf.Min(0,dy)-padding,
                    texture.width,texture.height),texture);
            }
            GUI.color=old;
        }
        public static void Release()
        {
            if(planeFill)UnityEngine.Object.Destroy(planeFill);planeFill=null;
            foreach(var texture in lines.Values)if(texture)UnityEngine.Object.Destroy(texture);
            lines.Clear();lineOrder.Clear();
            foreach(var texture in rings.Values)if(texture)UnityEngine.Object.Destroy(texture);
            rings.Clear();
            if(disc)UnityEngine.Object.Destroy(disc);disc=null;
            if(diamond)UnityEngine.Object.Destroy(diamond);diamond=null;
        }
        static bool Finite(Vector2 p)=>!float.IsNaN(p.x)&&!float.IsNaN(p.y)&&!float.IsInfinity(p.x)&&!float.IsInfinity(p.y);
        public static void DrawAAPolyLine(float width,params Vector3[] points)
        {for(int i=1;i<points.Length;i++)Line(points[i-1],points[i],width);}
        public static void DrawWireDisc(Vector3 center,Vector3 normal,float radius)
        {
            if(Event.current.type!=EventType.Repaint||radius<=0||!Finite(center))return;
            int diameter=Mathf.Clamp(Mathf.CeilToInt(radius*2),4,512);
            if(!rings.TryGetValue(diameter,out var ring)||!ring)
            {
                ring=new Texture2D(diameter,diameter,TextureFormat.RGBA32,false)
                {name="Cached selection ring",wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
                var pixels=new Color32[diameter*diameter];
                for(int y=0;y<diameter;y++)for(int x=0;x<diameter;x++)
                {
                    float distance=Vector2.Distance(new Vector2(x+.5f,y+.5f),Vector2.one*(diameter*.5f));
                    float alpha=Mathf.Clamp01(1.5f-Mathf.Abs(distance-(diameter*.5f-1.5f)));
                    pixels[y*diameter+x]=new Color32(255,255,255,(byte)(alpha*255));
                }
                ring.SetPixels32(pixels);ring.Apply(false,true);rings[diameter]=ring;
            }
            var old=GUI.color;GUI.color=color;
            GUI.DrawTexture(new Rect(center.x-radius,center.y-radius,radius*2,radius*2),ring);GUI.color=old;
        }
        static readonly Dictionary<int,Texture2D> rings=new Dictionary<int,Texture2D>();
        static Texture2D disc;
        static Texture2D diamond;
        public static void DiamondKey(Rect rect,Color fill,bool selected)
        {
            if(Event.current.type!=EventType.Repaint)return;
            if(!diamond)
            {
                const int size=64;
                diamond=new Texture2D(size,size,TextureFormat.RGBA32,false)
                {name="Cached animation diamond",wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
                byte[] alpha=HitGeometry.DiamondRaster(size);
                var pixels=new Color32[alpha.Length];
                for(int i=0;i<pixels.Length;i++)pixels[i]=new Color32(255,255,255,alpha[i]);
                diamond.SetPixels32(pixels);diamond.Apply(false,true);
            }
            var previous=GUI.color;
            float border=selected?2:1;
            GUI.color=selected?Color.white:new Color(.42f,.44f,.46f,fill.a);
            GUI.DrawTexture(new Rect(rect.x-border,rect.y-border,rect.width+border*2,rect.height+border*2),diamond);
            GUI.color=fill;GUI.DrawTexture(rect,diamond);
            GUI.color=previous;
        }
        public static void DrawSolidDisc(Vector3 center,Vector3 normal,float radius)
        {
            if(Event.current.type!=EventType.Repaint)return;
            if(!disc){disc=new Texture2D(64,64,TextureFormat.RGBA32,false);var pixels=new Color[4096];for(int y=0;y<64;y++)for(int x=0;x<64;x++)pixels[y*64+x]=new Color(1,1,1,Mathf.Clamp01(32-Vector2.Distance(new Vector2(x+.5f,y+.5f),new Vector2(32,32))));disc.SetPixels(pixels);disc.Apply();}
            var old=GUI.color;GUI.color=color;GUI.DrawTexture(new Rect(center.x-radius,center.y-radius,radius*2,radius*2),disc);GUI.color=old;
        }
        public static void PointHandle(Vector2 center,Color tint,bool selected,bool hovered)
        {
            if(Event.current.type!=EventType.Repaint)return;
            Color previous=color;
            float radius=hovered?6:selected?5:4;
            color=new Color(.055f,.06f,.07f,.95f);
            DrawSolidDisc(center,Vector3.forward,radius+2);
            color=hovered?Color.white:tint;
            DrawSolidDisc(center,Vector3.forward,radius);
            if(selected)
            {color=Color.white;DrawWireDisc(center,Vector3.forward,radius+2);}
            color=previous;
        }
        public static void DrawSolidRectangleWithOutline(Rect rect,Color fill,Color outline)
        {UiDraw.DrawRect(rect,fill);var old=color;color=outline;DrawAAPolyLine(1,new Vector3(rect.x,rect.y),new Vector3(rect.xMax,rect.y),new Vector3(rect.xMax,rect.yMax),new Vector3(rect.x,rect.yMax),new Vector3(rect.x,rect.y));color=old;}
    }
    static class HitGeometry
    {
        internal static byte[] DiamondRaster(int size)
        {
            if(size<2||size>512)throw new ArgumentOutOfRangeException(nameof(size));
            var pixels=new byte[size*size];
            double radius=size*.5;
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                double distance=Math.Abs(x+.5-radius)+Math.Abs(y+.5-radius);
                pixels[y*size+x]=(byte)(Math.Max(0,Math.Min(1,(radius-distance)/Math.Sqrt(2)+.5))*255);
            }
            return pixels;
        }
        internal static byte[] LineRaster(int dx,int dy,float thickness,out int width,out int height,out int padding)
        {
            padding=(int)Math.Ceiling(thickness*.5+1);
            width=Math.Abs(dx)+padding*2;height=Math.Abs(dy)+padding*2;
            var pixels=new byte[width*height];
            double ax=padding,ay=padding-Math.Min(0,dy),squared=(double)dx*dx+(double)dy*dy;
            for(int y=0;y<height;y++)for(int x=0;x<width;x++)
            {
                double px=x+.5-ax,py=height-y-.5-ay;
                double t=squared<=0?0:Math.Max(0,Math.Min(1,(px*dx+py*dy)/squared));
                double distance=Math.Sqrt((px-t*dx)*(px-t*dx)+(py-t*dy)*(py-t*dy));
                pixels[y*width+x]=(byte)(Math.Max(0,Math.Min(1,thickness*.5+.5-distance))*255);
            }
            return pixels;
        }
        public static float DistancePointLine(Vector2 p,Vector3 a,Vector3 b)
        {Vector2 d=b-a;return Vector2.Distance(p,(Vector2)a+d*Mathf.Clamp01(Vector2.Dot(p-(Vector2)a,d)/Mathf.Max(.001f,d.sqrMagnitude)));}
    }
    static class SceneSurface
    {
        static Font font;static GUISkin skin;
        static Vector2 rootScreenOrigin;
        public static float Scale=>Mathf.Clamp(Screen.dpi/96f,1,2);
        public static float Width=>Screen.width/Scale;
        public static float Height=>Screen.height/Scale;
        public static Vector2 ToRoot(Vector2 point)=>(GUIUtility.GUIToScreenPoint(point)-rootScreenOrigin)/Scale;
        internal static Matrix4x4 PivotRotation(Vector2 pivot,float degrees)
        {
            double radians=degrees*Math.PI/180;
            float cosine=(float)Math.Cos(radians),sine=(float)Math.Sin(radians);
            var rotation=Matrix4x4.identity;
            rotation.m00=cosine;rotation.m01=-sine;
            rotation.m10=sine;rotation.m11=cosine;
            rotation.m03=pivot.x-cosine*pivot.x+sine*pivot.y;
            rotation.m13=pivot.y-sine*pivot.x-cosine*pivot.y;
            return rotation;
        }
        public static void RotateAroundPivot(float degrees,Vector2 point)
        {
            // Resolve the pivot with the current clip AND DPI matrix still applied.
            Vector2 pivot=GUIUtility.GUIToScreenPoint(point)-rootScreenOrigin;
            GUI.matrix=PivotRotation(pivot,degrees)*GUI.matrix;
        }
        public static void BeginGUI()
        {
            if(!font)font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","Arial"},14);
            if(!skin)
            {
                skin=UnityEngine.Object.Instantiate(GUI.skin);skin.font=font;
                foreach(var style in new[]{skin.label,skin.button,skin.box,skin.textField,skin.textArea,skin.toggle})
                {style.font=font;style.fontSize=14;style.normal.textColor=new Color(.9f,.92f,.94f);}
                skin.button.fixedHeight=26;skin.textField.fixedHeight=24;
                foreach(var state in new[]{skin.button.hover,skin.button.active,skin.button.focused,
                    skin.button.onNormal,skin.button.onHover,skin.button.onActive,skin.button.onFocused})
                    state.textColor=Color.white;
                skin.button.alignment=TextAnchor.MiddleCenter;
                var edge=new Color(.29f,.3f,.32f);
                skin.button.border=new RectOffset(5,5,5,5);
                skin.button.normal.background=Chrome(new Color(.20f,.21f,.225f),edge);
                skin.button.hover.background=Chrome(new Color(.27f,.28f,.30f),new Color(.43f,.45f,.48f));
                skin.button.active.background=Chrome(new Color(.12f,.27f,.25f),UiStyles.Accent);
                skin.button.focused.background=Chrome(new Color(.20f,.21f,.225f),UiStyles.Accent);
                var selected=Chrome(new Color(.13f,.31f,.28f),new Color(.24f,.65f,.57f));
                foreach(var state in new[]{skin.button.onNormal,skin.button.onHover,skin.button.onActive,skin.button.onFocused})
                    state.background=selected;
                skin.button.padding=new RectOffset(8,8,3,3);
                skin.box.normal.background=Solid(new Color(.12f,.13f,.14f));
                skin.box.border=new RectOffset(0,0,0,0);
                var field=Chrome(new Color(.095f,.10f,.11f),new Color(.25f,.26f,.28f));
                var fieldHover=Chrome(new Color(.12f,.125f,.14f),new Color(.40f,.42f,.45f));
                var fieldFocus=Chrome(new Color(.10f,.15f,.15f),UiStyles.Accent);
                foreach(var style in new[]{skin.textField,skin.textArea})
                {
                    style.normal.background=field;style.hover.background=fieldHover;
                    style.focused.background=style.active.background=fieldFocus;
                    style.normal.textColor=new Color(.91f,.93f,.95f);
                    style.hover.textColor=style.focused.textColor=style.active.textColor=Color.white;
                    style.border=new RectOffset(5,5,5,5);style.padding=new RectOffset(6,6,3,3);
                }
                skin.settings.selectionColor=new Color(.20f,.60f,.52f,.65f);
                skin.settings.cursorColor=Color.white;
                var track=Solid(new Color(.10f,.105f,.115f));
                var thumb=Chrome(new Color(.32f,.34f,.37f),new Color(.32f,.34f,.37f));
                var thumbHover=Chrome(new Color(.45f,.47f,.50f),new Color(.45f,.47f,.50f));
                foreach(var style in new[]{skin.horizontalScrollbar,skin.verticalScrollbar})
                    style.normal.background=track;
                foreach(var style in new[]{skin.horizontalScrollbarThumb,skin.verticalScrollbarThumb,
                    skin.horizontalSliderThumb,skin.verticalSliderThumb})
                {
                    style.border=new RectOffset(5,5,5,5);
                    style.normal.background=thumb;style.hover.background=thumbHover;
                    style.active.background=style.focused.background=selected;
                }
            }
            GUI.skin=skin;
            GUI.matrix=Matrix4x4.Scale(new Vector3(Scale,Scale,1));
            rootScreenOrigin=GUIUtility.GUIToScreenPoint(Vector2.zero);
        }
        static Texture2D Solid(Color color)
        {
            var texture=new Texture2D(1,1,TextureFormat.RGBA32,false)
                {wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
            texture.SetPixel(0,0,color);texture.Apply(false,true);return texture;
        }
        static Texture2D Chrome(Color fill,Color stroke)
        {
            const int size=16;
            var texture=new Texture2D(size,size,TextureFormat.RGBA32,false)
                {name="GCEditor control",wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
            var pixels=new Color[size*size];
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                float dx=Mathf.Max(Mathf.Abs(x+.5f-size*.5f)-4,0);
                float dy=Mathf.Max(Mathf.Abs(y+.5f-size*.5f)-4,0);
                float distance=Mathf.Sqrt(dx*dx+dy*dy)-3.5f;
                Color pixel=Color.Lerp(fill,stroke,Mathf.Clamp01(distance+1));
                pixel.a*=Mathf.Clamp01(.5f-distance);pixels[y*size+x]=pixel;
            }
            texture.SetPixels(pixels);texture.Apply(false,true);return texture;
        }
    }
}
