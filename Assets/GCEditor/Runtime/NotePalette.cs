using UnityEngine;

namespace GCEditor
{
    public static class NotePalette
    {
        public static readonly int[] Types={1,9,3,4,5,15,2,10};
        public static readonly string[] Names={"单点","双击","Hold","螺旋 Hold","连点","双击 Hold","Slide","Slide Hold"};
        public static Color32[] Create()
        {
            var colors=new Color32[16];for(int i=0;i<colors.Length;i++)colors[i]=new Color32(255,255,255,255);
            colors[9]=colors[5]=new Color32(65,145,255,255);
            colors[3]=new Color32(255,220,50,255);
            colors[4]=colors[10]=new Color32(65,220,110,255);
            colors[15]=new Color32(255,145,45,255);return colors;
        }
        public static void Apply(Note note,Color32 color)
        {note.Raw[55]=color.r;note.Raw[56]=color.g;note.Raw[57]=color.b;note.Raw[58]=color.a;}
    }
    public sealed partial class GCEditorScene
    {
        bool HasModal=>opening!=null||audioSettingsOpen||newChartSetup!=null||vectorSource||mcpPanelOpen;
        internal void DrawModalSurface()
        {
            if(!HasModal||doc==null||music==null||SceneUI.DesktopDialogs.IsActive)return;
            int depth=GUI.depth;GUI.depth=-100;
            SceneUI.SceneSurface.BeginGUI();SceneUI.UiLayout.FieldScope=872000;SceneUI.UiLayout.BeginFields();
            var type=Event.current.type;bool enabled=GUI.enabled;
            // The surface blocks workspace input; dialogs remain normal windows so a
            // child popup can own the single topmost modal window.
            bool popupInput=SceneUI.PopupLayer.Active&&type!=EventType.Layout&&type!=EventType.Repaint;
            if(popupInput){Event.current.type=EventType.Ignore;GUI.enabled=false;}
            if(!SceneUI.PopupLayer.Active&&Event.current.type!=EventType.Layout&&Event.current.type!=EventType.Repaint)GUI.FocusWindow(mcpPanelOpen?872045:vectorSource?872044:newChartSetup!=null?872043:audioSettingsOpen?872042:872041);
            DrawOpenSession();DrawAudioSettings();DrawNewChartSettings();DrawVectorImage();DrawMcpPanel();
            if(popupInput){Event.current.type=type;GUI.enabled=enabled;}
            SceneUI.PopupLayer.Draw();SceneUI.UiLayout.EndFields();SceneUI.UiLayout.FieldScope=0;GUI.depth=depth;
        }
        void DrawDefaultNoteColors()
        {
            if(doc.DefaultNoteColors==null||doc.DefaultNoteColors.Length!=16)doc.DefaultNoteColors=NotePalette.Create();
            GUILayout.Label("按类型设置默认颜色",SceneUI.UiStyles.boldLabel);
            for(int i=0;i<NotePalette.Types.Length;i++)
            {
                int type=NotePalette.Types[i];SceneUI.UiDraw.BeginChangeCheck();
                Color32 color=SceneUI.UiLayout.ColorField(NotePalette.Names[i],doc.DefaultNoteColors[type]);
                if(SceneUI.UiDraw.EndChangeCheck())Change(()=>{doc.DefaultNoteColors[type]=color;doc.BrushUsesCustomColor=false;});
            }
        }
    }
}
