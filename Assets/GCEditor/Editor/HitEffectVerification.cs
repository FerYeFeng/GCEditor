using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using GCEditor.Native;
using UnityEditor;
using UnityEngine;

namespace GCEditor
{
    public static class HitEffectVerification
    {
        const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static readonly List<string> results=new List<string>();
        static int failures;
        static object Field(object value,string name)=>value.GetType().GetField(name,Flags).GetValue(value);
        static WindowsProgramVisual Visual(object marker,string name)=>(WindowsProgramVisual)Field(marker,name);
        static void Check(bool ok,string label)
        {
            results.Add((ok?"PASS ":"FAIL ")+label);
            if(!ok)failures++;
        }
        static int ActiveTrails(object marker)=>((IEnumerable)Field(marker,"Trails")).Cast<WindowsProgramVisual>()
            .Count(v=>v.Root.activeSelf);

        [MenuItem("GCEditor/验证打击特效")]
        public static void Run()
        {
            results.Clear();failures=0;
            string output=Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/HitEffectVerification"));
            Directory.CreateDirectory(output);
            try
            {
                foreach(int type in new[]{1,2,3,4,5,9,10,11,15})
                {
                    var document=ChartDocument.New();
                    var note=new Note{Type=type,Time=1000,Duration=2,Yaw=90,Pitch=0};
                    document.Notes.Add(note);
                    byte[] raw=document.Record(note);
                    Check(ChartDocument.I(raw,59)==-1,"new note has visible independent effect tint: "+type);
                    ChartDocument.PutI(raw,55,unchecked((int)0xff0000ff));
                    note.Raw=raw;
                    string snapshot=document.Snapshot();
                    using(var scene=new ChartScene())
                    {
                        scene.Ensure(document,Path.Combine(Application.streamingAssetsPath,"GrooveCoaster"),1);
                        Check(scene.Error==null,"preview loads note "+type+": "+scene.Error);
                        if(scene.Error!=null)continue;
                        scene.ShowHitEffects=true;scene.ShowStage=false;scene.ShowBackground=false;
                        scene.ShowSky=false;scene.ShowRail=false;scene.ShowParticles=false;
                        scene.ShowAvatar=false;scene.ShowBeatGuides=false;scene.NoteScale=1;
                        scene.LockView=true;
                        scene.Camera.transform.SetPositionAndRotation(new Vector3(0,0,-20),Quaternion.identity);
                        scene.Camera.orthographic=true;scene.Camera.orthographicSize=6;
                        object marker=((IList)Field(scene,"markers"))[0];
                        var entry=(Chart.Event)Field(marker,"Event");
                        Color32 color=WindowsFlickMotion.EffectColor(entry);
                        Check(color.r==255&&color.g==255&&color.b==255&&color.a==255,
                            "effect tint does not follow red note color: "+type);
                        scene.Update(1,1);
                        if(entry.Sustained)
                        {
                            Check(Visual(marker,"Hit")==null,"sustain head has no settlement burst: "+type);
                            Check(!Visual(marker,"Release").Root.activeSelf,"release waits until tail: "+type);
                            scene.Update(1.2,1);
                            Check(type==10?ActiveTrails(marker)==0:ActiveTrails(marker)>0,
                                "sustain emission matches type: "+type);
                            scene.Update(entry.EndSeconds,1);
                            var release=Visual(marker,"Release");
                            Check(release.Root.activeSelf&&Vector3.Distance(release.Root.transform.position,
                                scene.TrackPosition(entry.EndSeconds))<1e-5,
                                "completion starts at note center without tip offset: "+type);
                            if(type==10)
                            {
                                Check(release.TryVisibleBounds(out var first)&&
                                    Vector3.Distance(first.center,scene.TrackPosition(entry.EndSeconds))<.1f,
                                    "SLIDE HOLD initial geometry is centered");
                                float angle=(float)Field(marker,"DirectionAngle")*Mathf.Deg2Rad;
                                Vector3 direction=new Vector3(Mathf.Sin(angle),Mathf.Cos(angle),0);
                                scene.Update(entry.EndSeconds+10/60d,1);
                                Check(release.TryVisibleBounds(out var later)&&
                                    Vector3.Dot(later.center-first.center,direction)>.1f,
                                    "SLIDE HOLD geometry moves along arrow");
                            }
                            scene.Update(entry.EndSeconds+4,1);
                            Check(!release.Root.activeSelf&&ActiveTrails(marker)==0,
                                "completion and emitted particles finish without residue: "+type);
                            scene.Update(.9,1);
                            Check(!release.Root.activeSelf&&ActiveTrails(marker)==0,
                                "rewind before head clears future effects: "+type);
                            scene.Update(entry.EndSeconds,1);
                            Check(release.Root.activeSelf,"scrub forward replays completion: "+type);
                        }
                        else
                        {
                            var hit=Visual(marker,"Hit");
                            double delay=type==2||type==11?WindowsFlickMotion.FlickDuration(500):0;
                            Check(hit.Root.activeSelf==(delay==0),"main burst uses correct start time: "+type);
                            scene.Update(1+delay,1);
                            Check(hit.Root.activeSelf,"main burst starts at authored delay: "+type);
                            Check(((IList)Field(marker,"Trails")).Count==0,"no SLIDE trajectory particles: "+type);
                            if(type==11)
                                Check(Visual(marker,"SecondHit").Root.activeSelf,"DUAL SLIDE has both main bursts");
                            foreach(int fps in new[]{30,60,144})
                            {
                                for(int i=0;i<=fps;i++)
                                {
                                    double elapsed=i/(double)fps;
                                    scene.Update(1+delay+elapsed,1);
                                    Check(hit.Root.activeSelf==
                                        (WindowsFlickMotion.AnimationFrame(elapsed)<hit.DurationFrames),
                                        "main lifetime type="+type+" fps="+fps+" step="+i);
                                }
                            }
                            scene.Update(.9,1);
                            Check(!hit.Root.activeSelf,"rewind hides main burst: "+type);
                        }
                        Check(document.Snapshot()==snapshot,"effect sampling preserves chart data: "+type);
                    }
                }
                VerifyDirections();
                VerifyLongScrub();
                VerifySlideHoldDirections(output);
            }
            catch(Exception error){Check(false,error.ToString());Debug.LogException(error);}
            results.Add("SUMMARY checks="+results.Count+" failures="+failures);
            File.WriteAllLines(Path.Combine(output,"report.txt"),results);
            Debug.Log("GCEDITOR_HIT_EFFECT_VERIFY "+results.Last());
            if(failures>0)throw new Exception("Hit-effect verification failed: "+failures);
        }

        static void VerifyDirections()
        {
            var node=new GameObject("Effect direction verification");
            try
            {
                var camera=node.AddComponent<Camera>();camera.enabled=false;
                var note=new Chart.Event{Type=3,Resource20=2};
                Check(Vector3.Distance(WindowsFlickMotion.HitDisplacement(note,camera,Vector3.up),
                    Vector3.right)<1e-5,"hold scatter follows rail tangent");
                Check(Vector3.Distance(WindowsFlickMotion.HitDisplacement(note,camera,Vector3.right),
                    Vector3.down)<1e-5,"hold scatter rotates with rail");
                camera.transform.rotation=Quaternion.Euler(20,30,15);
                var scatter=WindowsFlickMotion.HitDisplacement(note,camera,Vector3.up);
                Check(Mathf.Abs(Vector3.Dot(scatter,Vector3.up))<1e-5&&
                    Mathf.Abs(Vector3.Dot(scatter,camera.transform.forward))<1e-5,
                    "scatter follows camera plane and rail");
                Check(WindowsFlickMotion.SustainInterval(3)==4&&WindowsFlickMotion.SustainInterval(4)==4&&
                    WindowsFlickMotion.SustainInterval(15)==4&&WindowsFlickMotion.SustainInterval(5)==3&&
                    WindowsFlickMotion.SustainInterval(10)==0,"sustain emission cadence matches gameplay");
                for(int segment=0;segment<16;segment++)
                {
                    note.Type=4;
                    var particle=WindowsFlickMotion.SustainMotion(note,Vector3.forward,segment,segment*4);
                    Check(Mathf.Abs(particle.Displacement.z+4)<1e-5&&
                        Mathf.Abs(new Vector2(particle.Displacement.x,particle.Displacement.y).magnitude-4)<1e-5,
                        "scratch particles rotate around rail segment "+segment);
                }
                for(int frame=0;frame<60;frame+=3)
                {
                    note.Type=5;
                    var first=WindowsFlickMotion.SustainMotion(note,Vector3.forward,0,frame,0);
                    var second=WindowsFlickMotion.SustainMotion(note,Vector3.forward,0,frame,1);
                    Check(first.Offset.x*second.Offset.x<0&&first.Speed>=.75&&first.Speed<1.25&&
                        second.Speed>=.75&&second.Speed<1.25,"BEAT emits varied pairs at frame "+frame);
                }
                var document=ChartDocument.New();var source=new Note{Type=2};
                source.Raw=document.Record(source);
                ChartDocument.PutI(source.Raw,59,0);
                Check(ChartDocument.I(document.Record(source),59)==0,"explicit transparent effect tint remains unchanged");
            }
            finally{UnityEngine.Object.DestroyImmediate(node);}
        }

        static void VerifyLongScrub()
        {
            var document=ChartDocument.New();
            document.Notes.Add(new Note{Type=3,Time=1000,Duration=40});
            using(var scene=new ChartScene())
            {
                scene.Ensure(document,Path.Combine(Application.streamingAssetsPath,"GrooveCoaster"),1);
                if(scene.Error!=null)throw new Exception(scene.Error);
                scene.ShowHitEffects=true;scene.Update(10,16f/9);
                object marker=((IList)Field(scene,"markers"))[0];
                Check(ActiveTrails(marker)>0,"opening timeline in middle of long hold shows live particles");
                scene.ShowHitEffects=false;scene.Update(10,16f/9);
                Check(ActiveTrails(marker)==0,"visibility toggle removes live particles");
                scene.ShowHitEffects=true;scene.Update(10,16f/9);
                Check(ActiveTrails(marker)>0,"visibility toggle restores live particles");
                scene.AuthoringNotes=true;scene.Update(10,16f/9);
                Check(ActiveTrails(marker)==0,"authoring mode hides hit feedback");
            }
        }

        static void VerifySlideHoldDirections(string output)
        {
            var sheet=new Texture2D(1280,720,TextureFormat.RGB24,false);
            try
            {
                for(int column=0;column<4;column++)
                {
                    float yaw=column*90;
                    var document=ChartDocument.New();
                    document.Rail[1].Position=new Vector3(0,240,0);
                    var note=new Note{Type=10,Time=1000,Duration=2};
                    document.Notes.Add(note);
                    using(var scene=new ChartScene())
                    {
                        scene.Ensure(document,Path.Combine(Application.streamingAssetsPath,"GrooveCoaster"),1);
                        if(scene.Error!=null)throw new Exception(scene.Error);
                        scene.ShowHitEffects=true;scene.ShowStage=false;scene.ShowBackground=false;
                        scene.ShowSky=false;scene.ShowRail=false;scene.ShowParticles=false;
                        scene.ShowAvatar=false;scene.ShowBeatGuides=false;scene.NoteScale=1;
                        scene.LockView=true;
                        scene.Camera.transform.SetPositionAndRotation(scene.TrackPosition(2)-Vector3.forward*20,Quaternion.identity);
                        scene.Camera.orthographic=true;scene.Camera.orthographicSize=6;
                        scene.SetNoteDirectionAngle(note,yaw);scene.PreviewNoteTimes();
                        object marker=((IList)Field(scene,"markers"))[0];
                        scene.Update(2,4f/3);
                        float angle=(float)Field(marker,"DirectionAngle");
                        Check(Mathf.Abs(Mathf.DeltaAngle(angle,yaw))<.01f,"arrow preview reflects edited direction "+yaw);
                        var release=Visual(marker,"Release");
                        foreach(var transform in release.Root.GetComponentsInChildren<Transform>(true))
                            transform.gameObject.layer=29;
                        scene.Camera.cullingMask=1<<29;
                        Check(release.TryVisibleBounds(out var first)&&
                            Vector3.Distance(first.center,scene.TrackPosition(2))<.1f,
                            "SLIDE HOLD starts at center for arrow "+yaw);
                        for(int row=0;row<3;row++)
                        {
                            scene.Update(2+row*5/60d,4f/3);
                            if(row==1)
                            {
                                Vector3 direction=new Vector3(Mathf.Sin(yaw*Mathf.Deg2Rad),Mathf.Cos(yaw*Mathf.Deg2Rad),0);
                                Check(release.TryVisibleBounds(out var later)&&
                                    Vector3.Dot(later.center-first.center,direction)>.1f,
                                    "SLIDE HOLD rendered motion follows arrow rather than vertical rail "+yaw);
                            }
                            foreach(string field in new[]{"Body","Arrow","Back","End"})
                                Visual(marker,field)?.Root.SetActive(false);
                            var image=scene.Capture(320,240);
                            try
                            {
                                Color32[] pixels=image.GetPixels32();
                                Check(pixels.Count(p=>p.r>20||p.g>20||p.b>20)>20,
                                    "SLIDE HOLD frame renders nonblank yaw="+yaw+" frame="+row*5);
                                sheet.SetPixels32(column*320,(2-row)*240,320,240,pixels);
                            }
                            finally{UnityEngine.Object.DestroyImmediate(image);}
                        }
                    }
                }
                sheet.Apply();
                File.WriteAllBytes(Path.Combine(output,"slide-hold-directions.png"),sheet.EncodeToPNG());
            }
            finally{UnityEngine.Object.DestroyImmediate(sheet);}
        }

        public static void RunAndBuild()
        {
            Run();
            BuildPlayer.Build();
            string report=File.ReadAllText(Path.GetFullPath(Path.Combine(Application.dataPath,"../Logs/player-build.txt")));
            if(!report.StartsWith("Succeeded"))throw new Exception(report);
        }
    }
}
