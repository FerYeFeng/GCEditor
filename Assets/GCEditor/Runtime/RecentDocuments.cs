using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace GCEditor
{
    [Serializable]
    public sealed class RecentDocument
    {
        public string Path="",Music="",Title="",OpenedUtc="";
        public bool Workspace;
        public double Cursor;
    }
    public sealed class RecentDocuments
    {
        public List<RecentDocument> Items=new List<RecentDocument>();
        public void Remember(string path,string music,string title,bool workspace,double cursor=0)
        {
            path=System.IO.Path.GetFullPath(path);
            Items.RemoveAll(item=>string.Equals(item.Path,path,StringComparison.OrdinalIgnoreCase));
            Items.Insert(0,new RecentDocument{Path=path,Music=music??"",Title=title??"",Workspace=workspace,
                Cursor=cursor,OpenedUtc=DateTime.UtcNow.ToString("o")});
            if(Items.Count>20)Items.RemoveRange(20,Items.Count-20);
        }
        public static RecentDocuments Load(string path)
        {
            if(!File.Exists(path))return new RecentDocuments();
            try
            {
                var result=JsonConvert.DeserializeObject<RecentDocuments>(File.ReadAllText(path))??new RecentDocuments();
                result.Items=(result.Items??new List<RecentDocument>()).Where(i=>i!=null&&!string.IsNullOrEmpty(i.Path))
                    .GroupBy(i=>i.Path,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).Take(20).ToList();
                return result;
            }
            catch(Exception error) when(error is IOException||error is JsonException||error is UnauthorizedAccessException)
            {return new RecentDocuments();}
        }
        public void Save(string path)=>ChartDocument.AtomicWrite(path,System.Text.Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(this,Formatting.Indented)));
    }
}
