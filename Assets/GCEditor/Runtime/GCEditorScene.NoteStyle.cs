using System;
using System.Collections.Generic;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        int noteStyleTab, textureSlot=6, texturePage;
        bool textureBrowser;
        bool noteMovementAdvanced;
        double defaultNoteAppear=4;
        double DefaultNoteAppear
        {
            get=>doc!=null&&doc.DefaultNoteAppear>0?doc.DefaultNoteAppear:defaultNoteAppear>0?defaultNoteAppear:4;
            set{if(doc!=null&&doc.DefaultNoteAppear!=value)Change(()=>doc.DefaultNoteAppear=value);defaultNoteAppear=value;AppSettings.SetString("GCEditor.DefaultNoteAppear",value.ToString(System.Globalization.CultureInfo.InvariantCulture));}
        }
        Note NewNote(double time,int type)
        {
            var note=doc.BrushTemplate?.Clone()??new Note{Duration=1};
            note.Time=time;note.Type=type;note.Hidden=false;note.Extension=false;note.Appear=DefaultNoteAppear;
            note.Raw=doc.Record(note);
            if(!doc.BrushUsesCustomColor||doc.BrushTemplate==null||doc.BrushTemplate.Type!=type)
                NotePalette.Apply(note,(doc.DefaultNoteColors??NotePalette.Create())[Mathf.Clamp(type,0,15)]);
            if(NotePlacement.Directional(type)&&type!=10&&ChartDocument.F(note.Raw,25)==0)
                ChartDocument.PutF(note.Raw,25,1);
            if(NotePlacement.Directional(type))SetNoteInputAngle(note,NoteViewAngle(note));
            if(!NotePlacement.SupportsMovement(type))
            {
                note.Raw[37]=0;note.HasMovementDirection=note.MovementFreePlane=false;
            }
            else if(!NotePlacement.Directional(type))
            {
                ChartEditing.WorldMovementAngles(doc.BrushTemplate??note,out double yaw,out double pitch);
                ChartEditing.SetWorldMovementAngles(note,yaw,pitch);
            }
            if(doc.Sustained(note)&&note.Duration<=0)note.Duration=1;
            return note;
        }
        static readonly int[] styleTypes={1,9,2,3,5,4,10,15};
        static readonly string[] styleNames={"单击","双击","滑动","长按","连打","摇动","滑动长按","双击长按"};
        int NoteTypePopup(string label,int type,params GUILayoutOption[] options)
        {
            int index=Array.IndexOf(styleTypes,type==11?2:type);
            string[] names=index<0?styleNames.Concat(new[]{"原谱："+doc.Names[Mathf.Clamp(type,0,15)]}).ToArray():styleNames;
            int next=UiLayout.Popup(label,index<0?styleTypes.Length:index,names,options);
            return next==index?type:next<styleTypes.Length?styleTypes[next]:type;
        }
        void EditNoteBytes(List<Note> notes,Action<byte[]> edit)
        {
            Change(()=>{foreach(var note in notes){EnsureRaw(note);edit(note.Raw);}});
        }
        void NoteFloat(List<Note> notes,string label,int offset)
        {
            float value=ChartDocument.F(doc.Record(notes[0]),offset);
            UiDraw.showMixedValue=notes.Exists(n=>ChartDocument.F(doc.Record(n),offset)!=value);
            UiDraw.BeginChangeCheck();
            float next=(float)UiLayout.DelayedDoubleField(label,value);
            if(UiDraw.EndChangeCheck())EditNoteBytes(notes,b=>ChartDocument.PutF(b,offset,next));
            UiDraw.showMixedValue=false;
        }
        void NoteInt(List<Note> notes,string label,int offset)
        {
            int value=ChartDocument.I(doc.Record(notes[0]),offset);
            UiDraw.showMixedValue=notes.Exists(n=>ChartDocument.I(doc.Record(n),offset)!=value);
            UiDraw.BeginChangeCheck();
            int next=UiLayout.DelayedIntField(label,value);
            if(UiDraw.EndChangeCheck())EditNoteBytes(notes,b=>ChartDocument.PutI(b,offset,next));
            UiDraw.showMixedValue=false;
        }
        void NoteReference(List<Note> notes,string label,int offset)
        {
            int value=unchecked((short)ChartDocument.U16(doc.Record(notes[0]),offset));
            using(new GUILayout.HorizontalScope())
            {
                UiDraw.BeginChangeCheck();
                int next=UiLayout.DelayedIntField(label,value);
                if(UiDraw.EndChangeCheck())
                    EditNoteBytes(notes,b=>PutReference(b,offset,Mathf.Clamp(next,short.MinValue,short.MaxValue)));
                if((offset==6||offset==8||offset==16)&&GUILayout.Button("素材",GUILayout.Width(38)))
                {textureSlot=offset;textureBrowser=true;texturePage=0;}
                if((offset==10||offset==12||offset==18)&&GUILayout.Button("选择",GUILayout.Width(38)))
                {
                    int capturedOffset=offset;
                    var ids=chartScene?.EffectPrograms??Array.Empty<int>();
                    var menu=new UiMenu();
                    menu.AddItem(new GUIContent("禁用"),value<0,()=>EditNoteBytes(notes,b=>PutReference(b,capturedOffset,-1)));
                    foreach(int id in ids)
                    {
                        int captured=id;
                        menu.AddItem(new GUIContent("程序 "+id+" / "+chartScene.EffectFrames(id)+" 帧"),value==id,
                            ()=>EditNoteBytes(notes,b=>PutReference(b,capturedOffset,captured)));
                    }
                    menu.ShowAsContext();
                }
            }
        }
        static void PutReference(byte[] bytes,int offset,int value)
        {bytes[offset]=(byte)(value>>8);bytes[offset+1]=(byte)value;}
        void NoteFlag(List<Note> notes,string label,int offset)
        {
            byte current=doc.Record(notes[0])[offset];
            UiDraw.BeginChangeCheck();
            bool next=UiLayout.Toggle(label,current!=0);
            if(UiDraw.EndChangeCheck())EditNoteBytes(notes,b=>b[offset]=(byte)(next?1:0));
        }
        void DrawNoteAppearance(List<Note> notes)
        {
            byte[] raw=doc.Record(notes[0]);
            UiDraw.showMixedValue=notes.Any(n=>ChartDocument.I(doc.Record(n),55)!=ChartDocument.I(raw,55));
            UiDraw.BeginChangeCheck();
            Color32 tint=UiLayout.ColorField("音符颜色",new Color32(raw[55],raw[56],raw[57],raw[58]));
            if(UiDraw.EndChangeCheck())
            {
                EditNoteBytes(notes,b=>{b[55]=tint.r;b[56]=tint.g;b[57]=tint.b;b[58]=tint.a;});
                if(doc.BrushTemplate!=null&&notes.Contains(doc.BrushTemplate))
                {doc.DefaultNoteColors[doc.BrushTemplate.Type]=tint;doc.BrushUsesCustomColor=false;}
            }
            UiDraw.showMixedValue=false;
            GUILayout.Space(8);
            noteStyleTab=UiLayout.CategoryTabs(noteStyleTab,new[]{"外观","移动","特效","高级"},
                new[]{UiStyles.Appearance,UiStyles.Motion,UiStyles.Effects,UiStyles.Advanced});
            switch(noteStyleTab)
            {
                case 0:
                    NoteReference(notes,"主体纹理",6);
                    using(new GUILayout.HorizontalScope())
                    {
                        if(GUILayout.Button("原版样式"))
                        {
                            var menu=new UiMenu();
                            for(int i=0;i<styleTypes.Length;i++)
                            {
                                int type=styleTypes[i];
                                menu.AddItem(new GUIContent(styleNames[i]),false,()=>{
                                    byte[] preset=doc.Record(new Note{Type=type});
                                    EditNoteBytes(notes,b=>Array.Copy(preset,6,b,6,18));
                                });
                            }
                            menu.ShowAsContext();
                        }
                        if(GUILayout.Button("恢复本类型样式"))
                            Change(()=>{foreach(var n in notes){EnsureRaw(n);byte[] preset=doc.Record(new Note{Type=n.Type});Array.Copy(preset,6,n.Raw,6,18);}});
                    }
                    break;
                case 1:
                    DrawNoteMovement(notes);
                    break;
                case 2:
                    UiDraw.showMixedValue=notes.Any(n=>ChartDocument.I(doc.Record(n),59)!=ChartDocument.I(raw,59));
                    UiDraw.BeginChangeCheck();
                    Color32 effectTint=UiLayout.ColorField("特效颜色",new Color32(raw[59],raw[60],raw[61],raw[62]));
                    if(UiDraw.EndChangeCheck())
                        EditNoteBytes(notes,b=>{b[59]=effectTint.r;b[60]=effectTint.g;b[61]=effectTint.b;b[62]=effectTint.a;});
                    UiDraw.showMixedValue=false;
                    NoteReference(notes,"击中纹理",8);
                    NoteReference(notes,"击中程序",10);
                    NoteReference(notes,"优先击中程序",12);
                    NoteReference(notes,"持续尾迹纹理",16);
                    NoteReference(notes,"持续尾迹程序",18);
                    int current=unchecked((short)ChartDocument.U16(raw,20));
                    UiDraw.BeginChangeCheck();
                    int mode=UiLayout.Popup("特效散射",Mathf.Clamp(current,0,2),new[]{"无","随机方向","横向"});
                    if(UiDraw.EndChangeCheck())EditNoteBytes(notes,b=>PutReference(b,20,mode));
                    break;
                case 3:
                    DrawRawNote(notes);
                    break;
            }
            if(textureBrowser)DrawTextureBrowser(notes);
            if(notes.Any(n=>selected.Contains(n.Id))&&GUILayout.Button("设为画笔样式"))
                SampleNote(notes[0]);
        }
        void DrawTextureBrowser(List<Note> notes)
        {
            GUILayout.Space(6);
            using(new GUILayout.HorizontalScope())
            {
                GUILayout.Label(textureSlot==6?"音符素材":textureSlot==8?"击中特效素材":"持续尾迹素材",UiStyles.boldLabel);
                if(GUILayout.Button("关闭",GUILayout.Width(42)))textureBrowser=false;
            }
            var raw=doc.Record(notes[0]);
            var ids=chartScene?.NoteTextureReferences(raw,textureSlot)??Array.Empty<int>();
            if(ids.Length==0)GUILayout.Label(textureSlot==6?"没有可用的音符素材":"请先选择有效的特效程序",UiStyles.miniLabel);
            int pages=Math.Max(1,(ids.Length+15)/16);
            texturePage=Mathf.Clamp(texturePage,0,pages-1);
            using(new GUILayout.HorizontalScope())
            {
                if(GUILayout.Button("<",GUILayout.Width(28)))texturePage=Math.Max(0,texturePage-1);
                GUILayout.Label((texturePage+1)+" / "+pages,UiStyles.centeredGreyMiniLabel);
                if(GUILayout.Button(">",GUILayout.Width(28)))texturePage=Math.Min(pages-1,texturePage+1);
                if(GUILayout.Button("禁用",GUILayout.Width(42)))
                    EditNoteBytes(notes,b=>PutReference(b,textureSlot,-1));
            }
            int selectedTexture=unchecked((short)ChartDocument.U16(doc.Record(notes[0]),textureSlot));
            for(int row=0;row<4;row++)
                using(new GUILayout.HorizontalScope())
                    for(int col=0;col<4;col++)
                    {
                        int index=texturePage*16+row*4+col;
                        if(index>=ids.Length){GUILayout.FlexibleSpace();continue;}
                        int reference=ids[index];
                        Rect area=GUILayoutUtility.GetRect(48,58,GUILayout.MinWidth(40),GUILayout.MaxWidth(70));
                        if(GUI.Button(area,new GUIContent("",reference.ToString())))
                            EditNoteBytes(notes,b=>PutReference(b,textureSlot,reference));
                        var sprite=chartScene.NoteStyleSprite(raw,textureSlot,reference);
                        if(sprite)
                        {
                            Rect uv=sprite.rect;var texture=sprite.texture;
                            uv=new Rect(uv.x/texture.width,uv.y/texture.height,uv.width/texture.width,uv.height/texture.height);
                            var image=new Rect(area.x+6,area.y+3,area.width-12,area.height-22);
                            float size=Mathf.Min(image.width/sprite.rect.width,image.height/sprite.rect.height);
                            image=new Rect(image.center.x-sprite.rect.width*size/2,image.center.y-sprite.rect.height*size/2,sprite.rect.width*size,sprite.rect.height*size);
                            GUI.DrawTextureWithTexCoords(image,texture,uv);
                        }
                        GUI.Label(new Rect(area.x+4,area.yMax-21,area.width-8,20),reference.ToString(),UiStyles.miniLabel);
                        if(reference==selectedTexture)DrawBorder(area,Color.cyan,2);
                    }
        }
    }
}
