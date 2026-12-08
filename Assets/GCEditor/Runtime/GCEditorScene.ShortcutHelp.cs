using System;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        bool shortcutHelpPinned;
        float shortcutHelpScroll;
        static readonly string[] shortcutModes={"音符","轨迹","镜头","物件","天空","特效"};
        static readonly string[] controlHelp={
            "Ctrl+N    新建谱面","Ctrl+O    打开谱面",
            "Ctrl+S    保存编辑工程","Ctrl+Shift+S    另存为",
            "Ctrl+E    导出游戏谱面","Ctrl+I    导入模型",
            "Ctrl+Shift+I    图片转物体","Ctrl+Z    撤销",
            "Ctrl+Y / Ctrl+Shift+Z    重做","Ctrl+C / X / V    复制 / 剪切 / 粘贴",
            "Ctrl+A    全选当前区域","Ctrl+Shift+A    取消全选",
            "Ctrl+D    重复音符 / 复制物件或事件","Ctrl+P    播放 / 暂停",
            "Ctrl+F    聚焦选择","Ctrl+Shift+F    镜头模式记录机位",
            "Ctrl+点击    追加 / 取消选择","Ctrl+滚轮（时轴）    缩放",
            "Ctrl+拖动数值标签    精细调整"};
        static readonly string[] altHelp={
            "Alt+1    音符","Alt+2    轨迹","Alt+3    镜头",
            "Alt+4    物件","Alt+5    天空","Alt+6    特效",
            "Alt+S    开关节拍吸附","Alt+T    开关演出时轴",
            "Alt+I    展开 / 收起属性","Alt+G    循环切换三种视角",
            "Alt+P    编辑聚焦 / 完整预览","Alt+L    隔离选段 / 恢复",
            "Alt+拖动音符（音乐行）    暂不吸附",
            "Alt+左键（场景）    环绕观察",
            "Alt+右键（场景）    推进 / 拉远",
            "Alt+左键音符（游戏 / 音乐行）    取样后连续放置"};

        bool AltShortcut(KeyCode key)
        {
            if(key>=KeyCode.Alpha1&&key<=KeyCode.Alpha6)
            {SetViewportMode((int)key-(int)KeyCode.Alpha1);return true;}
            switch(key)
            {
                case KeyCode.S:snap=!snap;status=snap?"节拍吸附已开启":"节拍吸附已关闭";return true;
                case KeyCode.T:showEventTimeline=!showEventTimeline;focusPreview=false;return true;
                case KeyCode.I:showInspector=!showInspector;focusPreview=false;return true;
                case KeyCode.G:SetNativeView(nativeView==0?2:nativeView==2?1:0);return true;
                case KeyCode.P:SetEditorFocus(!editorFocus);return true;
                case KeyCode.L:ToggleFocusIsolation();return true;
                default:return false;
            }
        }
        bool ShortcutHelpVisible=>opening==null&&!SceneUI.PopupLayer.Active&&
            (shortcutHelpPinned||(!UiInput.editingTextField&&!UiLayout.NumberDragging&&GUIUtility.hotControl==0&&
            (Event.current.control||Event.current.command||Event.current.alt)));
        internal static int[] ShortcutHelpGroups(bool control,bool alt,bool pinned)
            =>control&&alt?new[]{0,1}:control?new[]{0}:alt?new[]{1}:pinned?new[]{0,1,2}:Array.Empty<int>();
        int[] VisibleShortcutGroups=>ShortcutHelpGroups(Event.current.control||Event.current.command,Event.current.alt,shortcutHelpPinned);
        string[] ShortcutHelpRows(int group)
        {
            if(group==2)return ContextShortcutHelp();
            string modifier=group==0?"Ctrl+":"Alt+";
            return (group==0?controlHelp:altHelp).Concat(ContextShortcutHelp().Where(row=>row.Contains(modifier))).Distinct().ToArray();
        }
        float ShortcutHelpWidth=>Math.Max(1,Math.Min(VisibleShortcutGroups.Length==1?560:1080,position.width-20));
        Rect ShortcutHelpRect=>new Rect(10,76,ShortcutHelpWidth,
            Math.Max(1,Math.Min(ShortcutHelpContentHeight+72,Math.Min(650,position.height-110))));
        int ShortcutHelpColumns=>Math.Max(1,Math.Min(VisibleShortcutGroups.Length,ShortcutHelpWidth>=870?3:ShortcutHelpWidth>=580?2:1));
        float ShortcutHelpGroupHeight=>VisibleShortcutGroups.Select(group=>ShortcutHelpRows(group).Length*23+28).DefaultIfEmpty(28).Max();
        float ShortcutHelpContentHeight=>Mathf.Ceil((float)VisibleShortcutGroups.Length/ShortcutHelpColumns)*ShortcutHelpGroupHeight;
        void ShortcutHelpInput()
        {
            if(!shortcutHelpPinned||!ShortcutHelpVisible)return;
            var e=Event.current;
            if(!ShortcutHelpRect.Contains(e.mousePosition))return;
            if(e.type==EventType.ScrollWheel)
            {
                shortcutHelpScroll=Mathf.Clamp(shortcutHelpScroll+e.delta.y*24,0,
                    Math.Max(0,ShortcutHelpContentHeight-(ShortcutHelpRect.height-70)));
                e.Use();
            }
            // A pinned reference sheet must not send clicks through to the chart.
            else if(e.isMouse)e.Use();
        }
        void DrawShortcutHelp()
        {
            if(Event.current.type!=EventType.Repaint||!ShortcutHelpVisible)return;
            Rect panel=ShortcutHelpRect;
            FloatingPanel.Background(panel);
            DrawBorder(panel,new Color(.35f,.7f,.72f));
            string target=musicNoteFocus?"音乐音符行":eventFocus&&showEventTimeline?"演出关键帧":
                editModels?"场景物件":editRail?"轨迹节点":shortcutModes[ViewportMode];
            GUI.Label(new Rect(panel.x+12,panel.y+8,panel.width-24,24),
                "快捷键 · 当前区域："+target+"    F1 固定 / 关闭",UiStyles.boldLabel);
            GUI.Label(new Rect(panel.x+12,panel.y+32,panel.width-24,24),
                shortcutHelpPinned?"滚轮查看下方内容；Esc 关闭。":"松开修饰键收起；F1 固定后可滚轮查看。");
            var clip=new Rect(panel.x+10,panel.y+64,panel.width-20,panel.height-72);
            GUI.BeginClip(clip);
            int cols=ShortcutHelpColumns;
            float colWidth=clip.width/cols;
            float maxScroll=Math.Max(0,ShortcutHelpContentHeight-clip.height);
            shortcutHelpScroll=Mathf.Clamp(shortcutHelpScroll,0,maxScroll);
            int[] groups=VisibleShortcutGroups;
            for(int index=0;index<groups.Length;index++)
            {
                int group=groups[index];
                float x=index%cols*colWidth,y=index/cols*ShortcutHelpGroupHeight-shortcutHelpScroll;
                string[] rows=ShortcutHelpRows(group);
                GUI.Label(new Rect(x+4,y,colWidth-10,24),
                    group==0?"Ctrl · 文件与编辑":group==1?"Alt · 模式与视图":"常用操作 · "+target,UiStyles.boldLabel);
                for(int row=0;row<rows.Length;row++)
                    GUI.Label(new Rect(x+4,y+28+row*23,colWidth-10,23),rows[row]);
            }
            GUI.EndClip();
        }
        string[] ContextShortcutHelp()
        {
            if(eventFocus&&showEventTimeline&&!musicNoteFocus)return new[]{
                "Ctrl+A    全选当前可见事件","Ctrl+Shift+A    清除事件选择",
                "Ctrl+C / X / V    复制 / 剪切 / 粘贴事件",
                "Ctrl+D    复制所选事件","← / →    移动事件一格",
                "Shift+← / →    移动四格","Delete    删除所选事件",
                "双击轨道空白    在该时间新增事件","拖动关键帧    调整事件时间",
                "I / Shift+I    插帧菜单 / 当前属性插帧",
                "Esc    取消当前拖动","Space    播放 / 暂停","F11    最大化画面"};
            if(editModels&&!musicNoteFocus&&!eventFocus)return new[]{
                "G / R / S    移动 / 旋转 / 缩放","X / Y / Z    变换时限制轴向",
                "数字 / Enter    输入变换量 / 确认","Esc / 右键    取消变换",
                "I / Shift+I    插帧菜单 / 当前属性插帧","F / 双击物件    聚焦选择",
                "H / Shift+H    隐藏选择 / 恢复隐藏","右键+WASD    场景漫游",
                "右键+Q / E    降低 / 升高","右键+Shift    加速漫游",
                "右键+滚轮    调节漫游速度","中键拖动    平移观察",
                "Shift+点击    层级连续选择","拖动空白区域    框选物件",
                "Delete    删除选择","拖数值标签+Shift    加速调整",
                "Space    播放 / 暂停","F11    最大化画面","Esc    取消拖动 / 清除选择"};
            if(editRail&&!musicNoteFocus&&!eventFocus)return new[]{
                "V / W    选择与移动","B / E    新增 / 删除工具",
                "等速转向    拖动圆环，固定前段距离","自由变速 G / R / S    节点或选段变换",
                "Shift+A    形状：圆、半圆、圆弧等",
                "X/Y/Z → 数字    限制轴向并输入数值",
                "Enter 确认 / Esc 或右键取消",
                "I / Shift+I    插帧菜单 / 当前属性插帧",
                "单击线段    选择整段","拖动线段 / 中心圆点    平面移动",
                "拖动 XYZ 手柄    沿指定轴移动","Shift+点击节点    连选区段",
                "双击线段 / Insert    插入节点","PageUp / PageDown    前后转折点",
                "曲线    显示琥珀色控制点","拖动控制点    实时调整曲线",
                "Ctrl+拖动    位移增量吸附","Shift+拖动    精细移动",
                "Alt+S    节拍吸附开关","F / 双击节点    聚焦选择",
                "Delete    删除当前节点","Esc    取消拖动并恢复",
                "Ctrl+Z / Ctrl+Y    撤销 / 重做","小节圈设置    调整直径和颜色"};
            return new[]{
                "Space    播放 / 暂停","Home / End    跳到开头 / 结尾",
                "← / →    移动选择或播放头一格","Shift+← / →    移动四格",
                "Delete / Backspace    删除选择","V / B / E    选择 / 新增 / 删除工具",
                "F    聚焦当前选择","F11    最大化画面",
                "Shift+点击音符    按时间范围连选","拖动音符行空白    框选（关闭 +音符）",
                "单击第二次    确认持续音符长度","方向默认 45 度吸附；Shift 临时自由调整",
                "Enter    确认音符放置","Esc / 右键    取消音符放置",
                "拖动持续音符尾端    修改长度","双击轨迹    插入节点（选择工具）",
                "1-8    选择新增音符类型","Shift+1-8    更换所选音符类型",
                "Tab / Shift+Tab    下一组 / 上一组音符",
                "Shift+Space    带预备拍试听，结束后返回",
                "F（音乐音符行）    时轴适合选段 / 全曲",
                "双击演出轨道空白    新增事件","Esc    取消拖动 / 清除选择"};
        }
    }
}
