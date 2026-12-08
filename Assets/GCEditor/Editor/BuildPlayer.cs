using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace GCEditor
{
    static class BuildPlayer
    {
        [MenuItem("GCEditor/构建 Windows 程序")]
        public static void Build()
        {
            string root=Path.GetFullPath(Path.Combine(Application.dataPath,".."));
            string output=Path.Combine(root,"Build/GCEditor");
            Directory.CreateDirectory(output);
            try
            {
                const string scenePath="Assets/GCEditor/Player.unity";
                if(!File.Exists(scenePath))throw new FileNotFoundException("缺少编辑器运行场景。",scenePath);
                string mcpBridge=Path.Combine(Application.streamingAssetsPath,"Mcp","gceditor-mcp.exe");
                if(!File.Exists(mcpBridge))throw new FileNotFoundException("缺少 MCP STDIO 转接程序，请运行 Tools/Build-McpBridge.ps1。",mcpBridge);
                PlayerSettings.companyName="GCEditor";PlayerSettings.productName="GCEditor";
                PlayerSettings.defaultScreenWidth=2160;PlayerSettings.defaultScreenHeight=1440;
                PlayerSettings.resizableWindow=true;PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
                PlayerSettings.runInBackground=true;
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone,ScriptingImplementation.Mono2x);
                PlayerSettings.SetApiCompatibilityLevel(BuildTargetGroup.Standalone,ApiCompatibilityLevel.NET_4_6);
                PlayerSettings.stripEngineCode=false;
                var shaders=AssetDatabase.FindAssets("t:Shader",new[]{"Assets/GCEditor/Shaders"}).Select(g=>AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(g))).Where(s=>s).ToArray();
                var settings=new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
                var always=settings.FindProperty("m_AlwaysIncludedShaders");
                foreach(var shader in shaders)
                {
                    bool found=false;for(int i=0;i<always.arraySize;i++)if(always.GetArrayElementAtIndex(i).objectReferenceValue==shader)found=true;
                    if(!found){int index=always.arraySize;always.InsertArrayElementAtIndex(index);always.GetArrayElementAtIndex(index).objectReferenceValue=shader;}
                }
                settings.ApplyModifiedPropertiesWithoutUndo();
                ExportIcons();
                AssetDatabase.SaveAssets();
                GCEditorScene.ReleaseChartScenes();
                var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=new[]{scenePath},locationPathName=Path.Combine(output,"GCEditor.exe"),
                    target=BuildTarget.StandaloneWindows64,options=BuildOptions.None});
                File.WriteAllText(Path.Combine(root,"Logs/player-build.txt"),report.summary.result+" errors="+report.summary.totalErrors+" size="+report.summary.totalSize+"\n"+
                    string.Join("\n",report.steps.SelectMany(s=>s.messages).Where(m=>m.type==LogType.Error||m.type==LogType.Exception).Select(m=>m.content)));
                if(report.summary.result==BuildResult.Succeeded)
                {
                    foreach(string name in new[]{"MCP使用说明.md","MCP开发说明.md"})
                        File.Copy(Path.Combine(root,name),Path.Combine(output,name),true);
                    string fmodLicense=Path.Combine(root,"Assets/Plugins/FMODCore/LICENSE.txt");
                    if(File.Exists(fmodLicense))File.Copy(fmodLicense,Path.Combine(output,"FMOD-LICENSE.txt"),true);
                    string tutorial=Path.Combine(root,"使用说明.md");
                    File.Copy(File.Exists(tutorial)?tutorial:Path.Combine(root,"README.md"),Path.Combine(output,"使用说明.md"),true);
                    string images=Path.Combine(root,"教程图片");
                    if(Directory.Exists(images))
                    {
                        string destination=Path.Combine(output,"教程图片");
                        Directory.CreateDirectory(destination);
                        foreach(string image in Directory.GetFiles(images,"*.png"))
                            File.Copy(image,Path.Combine(destination,Path.GetFileName(image)),true);
                    }
                    Debug.Log("GCEDITOR_PLAYER_READY "+output);
                }
            }
            catch(Exception error){File.WriteAllText(Path.Combine(root,"Logs/player-build.txt"),error.ToString());Debug.LogException(error);}
        }
        static void ExportIcons()
        {
            string folder=Path.Combine(Application.streamingAssetsPath,"Icons");Directory.CreateDirectory(folder);
            foreach(string name in new[]{"SaveAs","d_FolderOpened Icon","UndoHistory","Redo","PlayButton","PauseButton","Animation.FirstKey",
                "Animation.Play","PreMatQuad","TreeEditor.Trash","TreeEditor.Duplicate","editicon.sml","MoveTool","RotateTool","ScaleTool","SceneViewOrtho",
                "ViewToolOrbit","scenevis_visible_hover","scenevis_hidden_hover"})
            {
                var icon=EditorGUIUtility.IconContent(name).image;if(!icon)continue;
                var target=RenderTexture.GetTemporary(icon.width,icon.height,0,RenderTextureFormat.ARGB32);
                var previous=RenderTexture.active;
                try
                {
                    Graphics.Blit(icon,target);RenderTexture.active=target;
                    var readable=new Texture2D(icon.width,icon.height,TextureFormat.RGBA32,false);
                    readable.ReadPixels(new Rect(0,0,icon.width,icon.height),0,0);readable.Apply();
                    File.WriteAllBytes(Path.Combine(folder,name+".png"),readable.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(readable);
                }
                finally{RenderTexture.active=previous;RenderTexture.ReleaseTemporary(target);}
            }
        }
    }
}
