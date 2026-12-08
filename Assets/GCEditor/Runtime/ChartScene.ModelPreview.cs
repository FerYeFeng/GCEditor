using System;
using System.Collections.Generic;
using UnityEngine;

namespace GCEditor
{
    sealed partial class ChartScene
    {
        readonly Dictionary<string,Texture2D> modelThumbnails=new Dictionary<string,Texture2D>(StringComparer.OrdinalIgnoreCase);
        readonly Queue<string> modelThumbnailOrder=new Queue<string>();
        readonly HashSet<string> failedModelThumbnails=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int thumbnailFrame=-1;
        public Texture2D ModelThumbnail(string name)
        {
            if(modelThumbnails.TryGetValue(name,out var image)&&image)return image;
            if(stage==null||Event.current==null||Event.current.type!=EventType.Repaint||
                thumbnailFrame==Time.frameCount||failedModelThumbnails.Contains(name))return null;
            thumbnailFrame=Time.frameCount;
            try {image=stage.CreateThumbnail(name);}
            catch(Exception error)
            {failedModelThumbnails.Add(name);Debug.LogWarning("模型预览 "+name+"："+error.Message);return null;}
            if(modelThumbnails.Count>=96)
            {
                string oldest=modelThumbnailOrder.Dequeue();
                if(modelThumbnails.TryGetValue(oldest,out var previous)&&previous)UnityEngine.Object.Destroy(previous);
                modelThumbnails.Remove(oldest);
            }
            modelThumbnails[name]=image;modelThumbnailOrder.Enqueue(name);
            return image;
        }
        void ReleaseModelThumbnails()
        {
            foreach(var image in modelThumbnails.Values)if(image)UnityEngine.Object.Destroy(image);
            modelThumbnails.Clear();modelThumbnailOrder.Clear();failedModelThumbnails.Clear();thumbnailFrame=-1;
        }
    }
}
