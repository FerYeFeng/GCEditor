using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using GCEditor.Native;
using UnityEngine;

namespace GCEditor
{
    public static class EffectCoverageVerification
    {
        public static void Run()
        {
            var lines=new List<string>();var types=new Dictionary<byte,int>();var modes=new Dictionary<byte,int>();
            int programs=0,unsupported=0,errors=0;
            using(var archive=WindowsArchive.Read(Path.Combine(Application.streamingAssetsPath,"GrooveCoaster/WindowsData/Effect.aar")))
            {
                var tables=new WindowsEffectTables(archive);
                foreach(bool common in new[]{false,true})
                {
                    int count=common?tables.CData.Count:tables.Fect.Count;
                    for(int id=0;id<count;id++)
                    {
                        try
                        {
                            var program=tables.ReadProgram(id,common);programs++;bool incomplete=false;
                            foreach(var layer in program.Layers)
                            {
                                types[layer.Type]=types.TryGetValue(layer.Type,out int number)?number+1:1;
                                if(layer.Type!=0&&layer.Type!=2&&layer.Type!=5)incomplete=true;
                                foreach(var channel in layer.Channels)
                                    for(int key=0;key<channel.Keys.Length;key++)
                                    {
                                        byte mode=channel.Keys[key].Mode;
                                        modes[mode]=modes.TryGetValue(mode,out int n)?n+1:1;
                                        if(key+1<channel.Keys.Length&&mode>1)incomplete=true;
                                    }
                            }
                            incomplete|=!tables.CanPreviewProgram(id,common);
                            if(incomplete){unsupported++;lines.Add("INCOMPLETE "+(common?"common":"effect")+" program="+id);}
                        }
                        catch(Exception error){errors++;lines.Add("PARSE_ERROR "+(common?"common":"effect")+" program="+id+" "+error.Message);}
                    }
                }
            }
            lines.Insert(0,"Layer types: "+string.Join(", ",types.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value)));
            lines.Insert(1,"Key interpolation modes: "+string.Join(", ",modes.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value)));
            lines.Add("SUMMARY programs="+programs+" unsupportedPreview="+unsupported+" parseErrors="+errors);
            File.WriteAllLines(Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/effect-coverage.txt")),lines);
            Debug.Log(lines.Last());
        }
    }
}
