using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace GCEditor.SceneUI
{
    internal static class ImportFileTypes
    {
        internal const string NativeChart="bytes,dat,bytes.gz,dat.gz";
        internal const string Chart=NativeChart+",gcedit,osu";
        internal const string Audio="ogg,wav,mp3";
        internal const string Image="png,jpg,jpeg";
        internal const string Model="obj,tumo";

        internal static bool Accepts(string path,string extensions)
        {
            if(string.IsNullOrWhiteSpace(path))return false;
            string name=Path.GetFileName(path);
            foreach(string value in extensions.Split(','))
            {
                string suffix=value.Trim();
                if(suffix=="*")return true;
                if(suffix.Length>0&&name.Length>suffix.Length+1&&
                    name.EndsWith("."+suffix,StringComparison.OrdinalIgnoreCase))return true;
            }
            return false;
        }
        internal static void Require(string path,string extensions,string label)
        {
            if(!Accepts(path,extensions))
                throw new InvalidDataException(label+"类型不支持，请选择："+Patterns(extensions));
        }
        internal static string Patterns(string extensions)
            =>string.Join("; ",Array.ConvertAll(extensions.Split(','),v=>v.Trim()=="*"?"*.*":"*."+v.Trim()));
    }

    static class DesktopDialogs
    {
        static Action pendingAction;
        public static bool IsActive { get; private set; }
        public static bool HasPending=>pendingAction!=null;
        public static void Defer(Action action)
        {
            if(IsActive||HasPending)return;
            pendingAction=action;
        }
        public static void ClearPending()=>pendingAction=null;
        public static void ProcessPending()
        {
            if(IsActive||!HasPending)return;
            var action=pendingAction;
            pendingAction=null;
            IsActive=true;
            try{action();}
            finally{IsActive=false;}
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        sealed class OpenFileName
        {
            public int size=Marshal.SizeOf(typeof(OpenFileName));
            public IntPtr owner=GetActiveWindow(),instance;
            public IntPtr filter,customFilter;
            public int maxCustomFilter,filterIndex=1;
            public IntPtr file;
            public int maxFile=32768;
            public IntPtr fileTitle;
            public int maxFileTitle;
            public string initialDirectory,title;
            public int flags=0x00080000|0x00000008|0x00000800;
            public short fileOffset,extensionOffset;
            public string defaultExtension;
            public IntPtr customData,hook,template;
            public IntPtr reserved;
            public int reserved2,flagsEx;
        }
        [DllImport("user32.dll")]static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int MessageBox(IntPtr window,string text,string caption,uint flags);
        [DllImport("comdlg32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool GetOpenFileName([In,Out]OpenFileName value);
        [DllImport("comdlg32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool GetSaveFileName([In,Out]OpenFileName value);
        [DllImport("comdlg32.dll",ExactSpelling=true)]static extern uint CommDlgExtendedError();
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct BrowseInfo
        {
            public IntPtr owner,root;
            public IntPtr displayName;
            public string title;
            public uint flags;
            public IntPtr callback,parameter;
            public int image;
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SHBrowseForFolder(ref BrowseInfo value);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern bool SHGetPathFromIDList(IntPtr id,StringBuilder path);
        [DllImport("ole32.dll")]static extern void CoTaskMemFree(IntPtr memory);
        public static string OpenFilePanel(string title,string directory,string extension)
            =>FileDialog(title,directory,"",extension,false,new[]{"文件",string.IsNullOrEmpty(extension)?"*":extension});
        public static string OpenFilePanelWithFilters(string title,string directory,string[] filters)
            =>FileDialog(title,directory,"","",false,filters);
        public static string SaveFilePanel(string title,string directory,string name,string extension)
            =>FileDialog(title,directory,name,extension,true,new[]{extension+" 文件",extension,"所有文件","*"});
        static string FileDialog(string title,string directory,string name,string extension,bool save,string[] filters)
        {
            var filter=new StringBuilder();
            for(int i=0;i+1<filters.Length;i+=2)
            {
                string patterns=ImportFileTypes.Patterns(filters[i+1]);
                filter.Append(filters[i]).Append(" (").Append(patterns).Append(')').Append('\0');
                filter.Append(patterns.Replace("; ",";")).Append('\0');
            }
            filter.Append('\0');
            IntPtr filterMemory=IntPtr.Zero,fileMemory=IntPtr.Zero;
            try
            {
                filterMemory=Marshal.StringToHGlobalUni(filter.ToString());
                var buffer=new char[32768];
                if(!string.IsNullOrEmpty(name))name.CopyTo(0,buffer,0,Math.Min(name.Length,buffer.Length-1));
                fileMemory=Marshal.AllocHGlobal(buffer.Length*sizeof(char));
                Marshal.Copy(buffer,0,fileMemory,buffer.Length);
                var value=new OpenFileName{filter=filterMemory,file=fileMemory,
                    initialDirectory=Directory.Exists(directory)?directory:null,title=title,defaultExtension=extension};
                if(save)value.flags|=2;else value.flags|=0x1000;
                while(save?GetSaveFileName(value):GetOpenFileName(value))
                {
                    string path=Marshal.PtrToStringUni(fileMemory)??"";
                    if(save)return path;
                    bool allowed=false;
                    for(int i=1;i<filters.Length;i+=2)
                        allowed|=ImportFileTypes.Accepts(path,filters[i]);
                    if(allowed)return path;
                    MessageBox(value.owner,"该文件类型不受支持，请选择窗口中列出的文件类型。",title,0x30);
                }
                uint error=CommDlgExtendedError();
                if(error!=0)throw new IOException("文件窗口打开失败，系统错误：0x"+error.ToString("X"));
                return "";
            }
            finally
            {
                if(fileMemory!=IntPtr.Zero)Marshal.FreeHGlobal(fileMemory);
                if(filterMemory!=IntPtr.Zero)Marshal.FreeHGlobal(filterMemory);
            }
        }
        public static string OpenFolderPanel(string title,string directory,string name)
        {
            var info=new BrowseInfo{owner=GetActiveWindow(),title=title,flags=0x0040|0x0001};
            IntPtr id=SHBrowseForFolder(ref info);
            if(id==IntPtr.Zero)return "";
            try{var path=new StringBuilder(32768);return SHGetPathFromIDList(id,path)?path.ToString():"";}
            finally{CoTaskMemFree(id);}
        }
        public static string SaveFolderPanel(string title,string directory,string name)=>OpenFolderPanel(title,directory,name);
        public static bool DisplayDialog(string title,string message,string ok)=>MessageBox(GetActiveWindow(),message,title,0)==1;
        public static bool DisplayDialog(string title,string message,string ok,string cancel)
            =>MessageBox(GetActiveWindow(),message+"\n\n确定："+ok+"\n取消："+cancel,title,1)==1;
        public static int DisplayDialogComplex(string title,string message,string ok,string cancel,string alternate)
        {
            int result=MessageBox(GetActiveWindow(),message+"\n\n是："+ok+"\n否："+alternate+"\n取消："+cancel,title,3);
            return result==6?0:result==7?2:1;
        }
        public static void OpenWithDefaultApp(string path)
        {if(File.Exists(path)||Directory.Exists(path))Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}
        public static void RevealInFinder(string path)
        {Process.Start(new ProcessStartInfo("explorer.exe",Directory.Exists(path)?"\""+path+"\"":"/select,\""+path+"\""){UseShellExecute=true});}
    }
}
