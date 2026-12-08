using System;
using System.IO;
using System.Linq;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    public sealed partial class GCEditorScene
    {
        float imageObjectWidth=20;
        float frameworkAngle=25;
        void CreateStageFramework(bool structural)
        {
            Run(()=>{
                var stage=StageDocument.Read(doc);
                var indices=SelectedStageIndices(stage).Where(i=>stage.Props[i].Model>=0&&stage.Props[i].Model<stage.Models.Count).ToArray();
                if(indices.Length==0){status="请先选择模型";return;}
                // Resolve the complete batch before changing the chart.
                var imports=new System.Collections.Generic.Dictionary<int,StageAssetImport.Result>();
                foreach(int index in indices)
                {
                    int model=stage.Props[index].Model;
                    if(!imports.ContainsKey(model))
                        imports[model]=StageAssetImport.Framework(chartScene.ModelResource(stage.Models[model]+".tumo"),
                            stage.Models[model],structural,frameworkAngle);
                }
                EditStage(stage,()=>{
                    foreach(int index in indices)
                    {
                        var original=stage.Props[index];var asset=imports[original.Model];
                        foreach(var file in asset.Files)doc.ImportedAssets[file.Key]=file.Value;
                        int model=stage.Models.IndexOf(asset.Name);
                        if(model<0){model=stage.Models.Count;stage.Models.Add(asset.Name);}
                        original.Model=model;original.Header[8]=1;
                    }
                    stageTreeDirty=true;
                },preserveTransport:true);
                RevealStageInHierarchy();status="已将 "+indices.Length+" 个物体变为"+(structural?"轮廓":"网格");
            });
        }
        void ExportStageMesh()
        {
            DesktopDialogs.Defer(()=>Run(()=>{
                var stage=ReadStageForUI();
                var names=SelectedStageIndices(stage).Select(i=>stage.Props[i].Model)
                    .Where(i=>i>=0&&i<stage.Models.Count).Select(i=>stage.Models[i]).Distinct().ToArray();
                if(names.Length==0){status="请先选择模型";return;}
                var files=names.ToDictionary(n=>n,n=>StageAssetImport.MeshObj(chartScene.ModelResource(n+".tumo")));
                string destination=DesktopDialogs.OpenFolderPanel("导出模型网格 OBJ","","");
                if(string.IsNullOrEmpty(destination))return;
                string output=Path.Combine(destination,"网格_"+Guid.NewGuid().ToString("N").Substring(0,12));
                foreach(var file in files)ChartDocument.GuardOutput(Path.Combine(output,file.Key+".obj"));
                foreach(var file in files)ChartDocument.AtomicWrite(Path.Combine(output,file.Key+".obj"),file.Value);
                status="已导出 "+names.Length+" 个网格："+output;
            }));
        }
        void ExportStageAssets()
        {
            DesktopDialogs.Defer(()=>Run(()=>{
                var stage=StageDocument.Read(doc);
                var names=SelectedStageIndices(stage).Select(i=>stage.Props[i].Model).Where(i=>i>=0&&i<stage.Models.Count)
                    .Select(i=>stage.Models[i]).Distinct().ToArray();
                if(names.Length==0){status="请先选择模型";return;}
                string destination=DesktopDialogs.OpenFolderPanel("提取所选模型与贴图","","");
                if(string.IsNullOrEmpty(destination))return;
                var files=new System.Collections.Generic.Dictionary<string,byte[]>();
                foreach(string name in names)
                {
                    byte[] model=chartScene.ModelResource(name+".tumo");files[name+".tumo"]=model;
                    foreach(string texture in Native.StageBackground.ModelTextureNames(model))
                    {
                        bool found=false;
                        foreach(string extension in new[]{".png",".atx",".bntx"})
                            try{files[texture+extension]=chartScene.ModelResource(texture+extension);found=true;}
                            catch(FileNotFoundException){}
                        if(!found)throw new FileNotFoundException("找不到模型贴图："+texture);
                    }
                }
                string output=Path.Combine(destination,"模型提取_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+"_"+Guid.NewGuid().ToString("N").Substring(0,6));
                foreach(var file in files)ChartDocument.GuardOutput(Path.Combine(output,file.Key));
                foreach(var file in files)ChartDocument.AtomicWrite(Path.Combine(output,file.Key),file.Value);
                status="已提取 "+names.Length+" 个模型与贴图："+output;
            }));
        }
        Vector3 StagePlacementPosition()
        {
            Vector3 position=chartScene!=null&&nativeView==1?chartScene.ScenePivot:
                chartScene?.TrackPosition(cursor/1000)??Vector3.zero;
            position.z=-position.z;return position;
        }
        void ImportStageAsset(bool image)
        {
            DesktopDialogs.Defer(()=>Run(()=>{
                var target=doc;
                string path=DesktopDialogs.OpenFilePanelWithFilters(image?"图片转物体":"导入模型","",
                    new[]{image?"图片":"模型",image?ImportFileTypes.Image:ImportFileTypes.Model});
                if(string.IsNullOrEmpty(path))return;
                if(doc!=target)return;
                if(image){BeginVectorImage(path);return;}
                var imported=StageAssetImport.Model(path);
                AddImportedStageAsset(imported);
                status="模型已导入";
            }));
        }
        void AddImportedStageAsset(StageAssetImport.Result imported,Color? tint=null)
        {
                var stage=StageDocument.Read(doc);
                EditStage(stage,()=>{
                    foreach(var file in imported.Files)
                    {
                        if(doc.ImportedAssets.TryGetValue(file.Key,out var old)&&!System.Linq.Enumerable.SequenceEqual(old,file.Value))
                            throw new InvalidDataException("已有同名贴图："+file.Key+"，请先重命名贴图后再导入");
                    }
                    foreach(var file in imported.Files)doc.ImportedAssets[file.Key]=file.Value;
                    stage.Models.Add(imported.Name);
                    var prop=new StageDocument.Prop{Model=stage.Models.Count-1,Scene=-1,Color=tint??Color.white};
                    prop.Vector(23,Vector3.one);prop.Vector(11,StagePlacementPosition());
                    stage.Props.Add(prop);SelectStage(stage.Props.Count-1);
                    nativeView=1;showHierarchy=showInspector=true;focusPreview=false;stageKey=-1;
                });
        }
    }
}
