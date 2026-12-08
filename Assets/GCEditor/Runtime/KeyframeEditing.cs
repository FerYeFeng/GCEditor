using System;
using System.Collections.Generic;
using System.Linq;

namespace GCEditor
{
    static class KeyframeEditing
    {
        // Resolve every index against the original table before sorting any edited frame.
        public static List<byte[]> Apply(IReadOnlyList<byte[]> original,int[] indices,byte[][] values,bool remove,bool insert)
        {
            if(indices.Length!=values.Length)throw new ArgumentException("关键帧数量不匹配");
            if(!insert&&indices.Any(i=>i<0||i>=original.Count))throw new ArgumentException("关键帧已失效");
            var touched=new HashSet<int>(indices);
            var next=original.Where((frame,index)=>insert||!touched.Contains(index)).ToList();
            if(!remove)
            {
                var times=new HashSet<int>();
                foreach(var frame in values)
                {
                    if(frame==null||frame.Length<4||ChartDocument.I(frame,0)<0)throw new ArgumentException("关键帧时间无效");
                    if(!times.Add(ChartDocument.I(frame,0)))throw new ArgumentException("同一轨道的关键帧不能重叠");
                }
                next.RemoveAll(k=>times.Contains(ChartDocument.I(k,0)));
                next.AddRange(values);
            }
            return next.OrderBy(k=>ChartDocument.I(k,0)).ToList();
        }
    }
}
