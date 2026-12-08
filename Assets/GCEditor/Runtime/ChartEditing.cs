using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace GCEditor
{
    public static partial class ChartEditing
    {
        internal static bool CanHideNote(Note note)=>(note.Type>=1&&note.Type<=11)||note.Type==15;
        internal static bool PreservesNativeHidden(Note note)=>note.Hidden&&note.Raw!=null&&note.Raw.Length>=6&&
            note.Raw[5]!=0&&note.Raw[4]==note.Type;
        internal static void SetHiddenNotes(IEnumerable<Note> notes,bool hidden)
        {
            foreach(var note in notes)
            {
                if(hidden&&!CanHideNote(note))continue;
                note.Hidden=hidden;
                if(!hidden&&(note.Type==7||note.Type==8))note.Type=1;
            }
        }
        public static Vector3 SphereTurn(Vector3 radial,Vector3 from,Vector3 to,Vector3 constraint,float angleStep)
        {
            bool constrained=constraint.sqrMagnitude>.000001f;
            if(constrained)
            {
                constraint.Normalize();
                from-=constraint*Vector3.Dot(from,constraint);
                to-=constraint*Vector3.Dot(to,constraint);
            }
            if(from.sqrMagnitude<.000001f||to.sqrMagnitude<.000001f)return radial;
            from.Normalize();to.Normalize();
            Vector3 cross=Vector3.Cross(from,to);
            float cosine=Mathf.Clamp(Vector3.Dot(from,to),-1,1);
            Vector3 axis=constrained?constraint:cross.normalized;
            if(!constrained&&cross.sqrMagnitude<.000001f)
            {
                if(cosine>0)return radial;
                axis=Vector3.Cross(from,Mathf.Abs(from.x)<.8f?Vector3.right:Vector3.up).normalized;
            }
            float sine=constrained?Vector3.Dot(cross,axis):cross.magnitude;
            float angle=Mathf.Atan2(sine,cosine)*Mathf.Rad2Deg;
            if(angleStep>0)angle=Mathf.Round(angle/angleStep)*angleStep;
            angle*=Mathf.Deg2Rad;
            return radial*Mathf.Cos(angle)+Vector3.Cross(axis,radial)*Mathf.Sin(angle)+
                axis*Vector3.Dot(axis,radial)*(1-Mathf.Cos(angle));
        }
        public static bool TurnRailFixedDistance(IList<RailPoint> rail,IList<RailPoint> basis,int pivot,int end,Vector3 target)
        {
            if(rail.Count!=basis.Count||pivot<0||end<=pivot||end>=basis.Count)return false;
            Vector3 center=basis[pivot].Position,from=basis[end].Position-center,to=target-center;
            if(from.sqrMagnitude<.000001f||to.sqrMagnitude<.000001f)return false;
            Vector3 a=from.normalized,b=to.normalized,cross=Vector3.Cross(a,b);
            float cosine=Mathf.Clamp(Vector3.Dot(a,b),-1,1);
            Vector3 fallback=Vector3.Cross(a,Math.Abs(a.x)<.8f?Vector3.right:Vector3.up).normalized;
            Func<Vector3,Vector3> rotate=v=>cosine<-.999999f?
                2*fallback*Vector3.Dot(fallback,v)-v:
                v+Vector3.Cross(cross,v)+Vector3.Cross(cross,Vector3.Cross(cross,v))/Math.Max(.000001f,1+cosine);
            Vector3 shift=center+rotate(from)-basis[end].Position;
            for(int i=pivot;i<rail.Count;i++)
            {
                var original=basis[i];var point=rail[i];
                point.Position=i<=end?center+rotate(original.Position-center):original.Position+shift;
                // The end node owns the outgoing curve, which only translates with the suffix.
                point.CurveBend=i<end?rotate(original.CurveBend):original.CurveBend;
                point.CurveOffset=i<=end?rotate(original.CurveOffset):original.CurveOffset;
            }
            return true;
        }
        public static readonly int[] GridDivisions={0,1,2,3,4,6,8,12,16};
        public static readonly string[] GridNames={"整小节","1/4","1/8","1/12","1/16","1/24","1/32","1/48","1/64"};
        public static double GridStep(int index)=>index<=0?4:1.0/GridDivisions[Math.Min(index,GridDivisions.Length-1)];
        public static float GuideHalfLength(double fullLength,float previous)
            =>double.IsNaN(fullLength)||double.IsInfinity(fullLength)?previous:(float)Math.Max(1,Math.Min(10000,fullLength))*.5f;
        public static float GuideWorldRadius(float noteScale,float guideRadius,double beat)
        {
            bool measure=Math.Abs(beat/4-Math.Round(beat/4))<1e-6;
            bool whole=Math.Abs(beat-Math.Round(beat))<1e-6;
            return .75f*noteScale*(guideRadius/28)*(measure?1:whole?.85f:.7f);
        }
        public static float RailVisibilityDefault(ChartDocument document)
        {
            byte[] header=document.Sections[0];
            return header.Length<25?8:ChartDocument.F(header,header.Length-21);
        }
        public static float VisibilityBeats(double value)
        {
            if(double.IsNaN(value)||double.IsInfinity(value))throw new ArgumentException("可视拍数必须为有效数值。");
            return (float)Math.Max(0,Math.Min(1024,value));
        }
        public static void SetRailVisibilityDefault(ChartDocument document,double value)
        {
            float beats=VisibilityBeats(value);
            if(document.Sections[0].Length<25)throw new ArgumentException("谱面缺少轨迹样式数据。");
            ChartDocument.PutF(document.Sections[0],document.Sections[0].Length-21,beats);
        }
        public static float RailVisibilityAt(ChartDocument document,double time)
        {
            float result=RailVisibilityDefault(document);
            foreach(var key in ChartTables.Read(document.Sections[1],8).OrderBy(k=>ChartDocument.I(k,0)))
                if(ChartDocument.I(key,0)<=time)result=ChartDocument.F(key,4);else break;
            return result;
        }
        public static int SetRailVisibility(ChartDocument document,double time,double value)
        {
            float beats=VisibilityBeats(value);
            if(double.IsNaN(time)||double.IsInfinity(time)||time<0||time>int.MaxValue)
                throw new ArgumentException("可视事件时间无效。");
            int milliseconds=(int)Math.Round(time);
            var records=ChartTables.Read(document.Sections[1],8);
            var frame=new byte[8];ChartDocument.PutI(frame,0,milliseconds);ChartDocument.PutF(frame,4,beats);
            records=KeyframeEditing.Apply(records,new[]{-1},new[]{frame},false,true);
            document.Sections[1]=ChartTables.Write(records,8);
            return records.FindIndex(k=>ChartDocument.I(k,0)==milliseconds);
        }
        public static Vector3 RailWorld(Vector3 position)=>new Vector3(position.x,position.y,-position.z);
        public static float SegmentParameter(Vector2 point,Vector2 start,Vector2 end)
        {
            Vector2 delta=end-start;
            return delta.sqrMagnitude<.000001f?0:Mathf.Clamp01(Vector2.Dot(point-start,delta)/delta.sqrMagnitude);
        }
        public static Color GuideColor(ChartDocument document,double beat,double gridStep=1)
        {
            double fraction=beat/4-Math.Floor(beat/4);
            if(fraction<1e-6||fraction>1-1e-6)return document.MeasureColor;
            bool ternary=false;
            if(gridStep>0)
            {
                double divisions=4/gridStep;
                for(int power=0;power<20;power++)
                    if(Math.Abs(divisions-(3<<power))<1e-6){ternary=true;break;}
            }
            for(int tier=0;tier<4;tier++)
            {
                int denominator=(ternary?3:2)<<tier;
                if(Math.Abs(fraction*denominator-Math.Round(fraction*denominator))>1e-6)continue;
                switch(tier)
                {
                    case 0:return document.BeatColor;
                    case 1:return document.EighthColor;
                    case 2:return document.SixteenthColor;
                    default:return document.SubdivisionColor;
                }
            }
            return document.SubdivisionColor;
        }
        public static bool TryGridFraction(string text,out double step)
        {
            step=0;
            var parts=(text??"").Trim().Split('/');
            if(parts.Length!=2||
                !int.TryParse(parts[0].Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out int numerator)||
                !int.TryParse(parts[1].Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out int denominator)||
                numerator<=0||denominator<=0)return false;
            step=4.0*numerator/denominator;
            return true;
        }
        public static IEnumerable<double> GridBeats(ChartDocument document,double from,double to,double step)
        {
            if(step<=0||double.IsNaN(step)||double.IsInfinity(step)||to<from)yield break;
            double first=Math.Ceiling(document.Beat(Math.Max(0,from))/step-1e-7);
            double last=Math.Floor(document.Beat(to)/step+1e-7);
            double stride=Math.Max(1,Math.Ceiling((last-first+1)/2048));
            if(stride>1)
            {
                double bar=Math.Max(1,Math.Round(4/step));
                stride=Math.Ceiling(stride/bar)*bar;
                first=Math.Ceiling(first/stride)*stride;
            }
            for(double tick=first;tick<=last;tick+=stride)yield return tick*step;
        }
        public static void Shift(ChartDocument document,IList<Note> notes,double beats)
        {
            if(notes.Count==0)return;
            beats=Math.Max(beats,document.Beat(0)-notes.Min(n=>document.Beat(n.Time)));
            foreach(var note in notes)note.Time=document.Time(document.Beat(note.Time)+beats);
            Extend(document,notes);
        }
        public static void Quantize(ChartDocument document,IList<Note> notes,int subdivision)
        {
            QuantizeStep(document,notes,1.0/Math.Max(1,subdivision));
        }
        public static double SnapTime(ChartDocument document,double time,double step)
        {
            if(step<=0||double.IsNaN(step)||double.IsInfinity(step))throw new ArgumentOutOfRangeException(nameof(step));
            return Math.Max(0,document.Time(Math.Round(document.Beat(time)/step,MidpointRounding.AwayFromZero)*step));
        }
        public static void QuantizeStep(ChartDocument document,IList<Note> notes,double step)
        {
            foreach(var note in notes)note.Time=SnapTime(document,note.Time,step);
            Extend(document,notes);
        }
        public static bool SpeedRange(IList<RailPoint> rail,int first,int last)
        {
            if(first<0||last<=first||last>=rail.Count)return false;
            for(int i=first+1;i<=last;i++)
                if(rail[i].Time<=rail[i-1].Time)return false;
            return true;
        }
        public static double SpeedAt(ChartDocument doc,double time)
        {
            var key=doc.RailSpeeds.LastOrDefault(k=>k.Time<=time);
            if(key!=null)return key.Speed;
            for(int i=0;i+1<doc.Rail.Count;i++)
            {
                var a=doc.Rail[i];var b=doc.Rail[i+1];
                if(a.Time<0||b.Time<a.Time)break;
                if(time>=a.Time&&time<b.Time)
                    return Vector3.Distance(a.Position,b.Position)*1000/(b.Time-a.Time);
            }
            return 0;
        }
        public static List<RailSpeedPoint> ReadNativeRailSpeeds(IList<RailPoint> rail)
        {
            var result=new List<RailSpeedPoint>();
            for(int i=0;i+1<rail.Count;i++)
            {
                var a=rail[i];var b=rail[i+1];
                if(a.Time<0||b.Time<a.Time||double.IsNaN(a.Time)||double.IsNaN(b.Time))break;
                if(b.Time==a.Time)continue;
                double speed=Vector3.Distance(a.Position,b.Position)*1000/(b.Time-a.Time);
                if(double.IsNaN(speed)||double.IsInfinity(speed))break;
                if(result.Count==0&&a.Time>0)result.Add(new RailSpeedPoint{Time=0,Speed=0});
                var last=result.LastOrDefault();
                if(last==null||Math.Abs(last.Speed-speed)>Math.Max(.00001,Math.Max(last.Speed,speed)*.0001))
                    result.Add(new RailSpeedPoint{Time=(int)Math.Round(a.Time),Speed=speed});
            }
            return result;
        }
        public static void SetNativeRailSpeed(ChartDocument doc,int index,double speed)
        {
            var keys=ReadNativeRailSpeeds(doc.Rail);
            if(index<0||index>=keys.Count||double.IsNaN(speed)||double.IsInfinity(speed)||speed<=0)
                throw new InvalidOperationException("速度必须为有效正数。");
            var key=keys[index];
            if(key.Speed<=0)throw new InvalidOperationException("此段为原谱停顿；请修改节点的位置或时间来编辑停顿。");
            double end=index+1<keys.Count?keys[index+1].Time:doc.Rail
                .TakeWhile(p=>p.Time>=0).Select(p=>p.Time).DefaultIfEmpty(key.Time).Max();
            double factor=key.Speed/speed,shift=(end-key.Time)*(factor-1);
            var times=new List<double>();double previous=double.NegativeInfinity,originalPrevious=double.NegativeInfinity;
            foreach(var point in doc.Rail)
            {
                if(point.Time<0||point.Time<originalPrevious)break;
                double next=point.Time<=key.Time?point.Time:point.Time<=end?
                    Math.Round(key.Time+(point.Time-key.Time)*factor):Math.Round(point.Time+shift);
                if(next<0||next>int.MaxValue||next<previous||point.Time>originalPrevious&&next==previous)
                    throw new InvalidOperationException("速度使节点间隔不足一毫秒或超出范围。");
                times.Add(next);previous=next;originalPrevious=point.Time;
            }
            for(int i=0;i<times.Count;i++)doc.Rail[i].Time=times[i];
            doc.Length=Math.Max(doc.Length,times.DefaultIfEmpty(0).Max());
        }
        public static void RetimeRailForTempo(ChartDocument document,IList<Tempo> previous)
        {
            var old=new ChartDocument{Tempos=previous.Select(t=>t.Clone()).ToList(),BeatGridOffset=document.BeatGridOffset};
            double prior=double.NegativeInfinity,originalPrior=double.NegativeInfinity;
            var times=new List<double>();
            foreach(var point in document.Rail)
            {
                if(point.Time<0||point.Time<originalPrior)break;
                double next=Math.Round(document.Time(old.Beat(point.Time)));
                if(next<0||next>int.MaxValue||next<prior||point.Time>originalPrior&&next==prior)
                    throw new InvalidOperationException("BPM 调整后轨迹节点间隔不足一毫秒或超出范围。");
                times.Add(next);prior=next;originalPrior=point.Time;
            }
            for(int i=0;i<times.Count;i++){document.Rail[i].Time=times[i];document.Rail[i].SpeedSample=false;}
            document.RailSpeeds.Clear();
            document.Length=Math.Max(document.Length,times.DefaultIfEmpty(0).Max());
        }
        public static void BakeRailSpeeds(ChartDocument doc)
        {
            if(doc.RailSpeeds.Count==0)return;
            var keys=doc.RailSpeeds.OrderBy(k=>k.Time).ToArray();
            if(keys[0].Time!=0||keys.Any(k=>k.Time<0||k.Speed<=0||double.IsNaN(k.Speed)||double.IsInfinity(k.Speed))||
                keys.Select(k=>k.Time).Distinct().Count()!=keys.Length)
                throw new InvalidOperationException("速度必须大于零、时间不可重复，并保留零时刻的初始速度。");
            int count=0;
            foreach(var p in doc.Rail)
            {
                var v=p.Position;
                if(p.Time<0||(count>0&&p.Time<doc.Rail[count-1].Time)||float.IsNaN(v.x)||float.IsInfinity(v.x)||
                    float.IsNaN(v.y)||float.IsInfinity(v.y)||float.IsNaN(v.z)||float.IsInfinity(v.z))break;
                count++;
            }
            var path=doc.Rail.Take(count).Where(p=>!p.SpeedSample).ToArray();
            if(path.Length<2)throw new InvalidOperationException("轨迹至少需要两个转折点。");
            double origin=path[0].Time;
            double DistanceAt(double time)
            {
                double result=0,at=origin;
                for(int i=0;i<keys.Length&&at<time;i++)
                {
                    double from=Math.Max(at,keys[i].Time),to=Math.Min(time,i+1<keys.Length?keys[i+1].Time:time);
                    if(to>from){result+=(to-from)*keys[i].Speed/1000;at=to;}
                }
                return result;
            }
            double TimeAt(double distance)
            {
                double at=origin;
                for(int i=0;i<keys.Length;i++)
                {
                    double from=Math.Max(at,keys[i].Time),to=i+1<keys.Length?keys[i+1].Time:double.PositiveInfinity;
                    if(to<=from)continue;
                    double span=(to-from)*keys[i].Speed/1000;
                    if(distance<=span)return from+distance*1000/keys[i].Speed;
                    distance-=span;at=to;
                }
                throw new InvalidOperationException("无法计算轨迹速度。");
            }
            var distances=new double[path.Length];var times=new double[path.Length];
            times[0]=origin;
            for(int i=1;i<path.Length;i++)
            {
                double length=Vector3.Distance(path[i-1].Position,path[i].Position);
                if(length<.000001)throw new InvalidOperationException("匀速轨迹含重叠节点，请移动或删除重叠点；停顿请用原谱节点时间模式。");
                distances[i]=distances[i-1]+length;
                times[i]=Math.Round(TimeAt(distances[i]));
                if(times[i]<=times[i-1]||times[i]>int.MaxValue||double.IsNaN(times[i]))
                    throw new InvalidOperationException("速度使节点间隔不足一毫秒或超出时间范围，请降低速度或减少采样节点。");
            }
            var samples=new List<RailPoint>();
            foreach(var key in keys.Where(k=>k.Time>origin&&k.Time<times.Last()))
            {
                double distance=DistanceAt(key.Time);
                int right=Array.FindIndex(distances,d=>d>=distance);
                if(right<=0||times.Any(t=>t==key.Time))continue;
                float amount=(float)((distance-distances[right-1])/(distances[right]-distances[right-1]));
                float t0=path[right-1].CurveSample?path[right-1].CurveT:0;
                float t1=path[right].CurveSample?path[right].CurveT:1;
                samples.Add(new RailPoint{Time=key.Time,Position=Vector3.Lerp(path[right-1].Position,path[right].Position,amount),
                    SpeedSample=true,CurveT=Mathf.Lerp(t0,t1,amount)});
            }
            // Native interpolation needs a spatial sample at every speed boundary.
            for(int i=0;i<path.Length;i++)path[i].Time=times[i];
            doc.Rail=path.Concat(samples).OrderBy(p=>p.Time).Concat(doc.Rail.Skip(count)).ToList();
            doc.RailSpeeds=keys.ToList();doc.Length=Math.Max(doc.Length,times.Last());
        }
        public static double RailSpeed(IList<RailPoint> rail,int first,int last)
        {
            if(!SpeedRange(rail,first,last))return 0;
            double distance=0;
            for(int i=first+1;i<=last;i++)distance+=Vector3.Distance(rail[i-1].Position,rail[i].Position);
            return distance*1000/(rail[last].Time-rail[first].Time);
        }
        public static void SetRailSpeed(ChartDocument document,int first,int last,double speed,bool changeTime,bool uniform)
        {
            var rail=document.Rail;
            if(!SpeedRange(rail,first,last)||speed<0||double.IsNaN(speed)||double.IsInfinity(speed))
                throw new InvalidOperationException("请选择时间递增的轨迹区段，并填写有效速度。");
            var positions=rail.Select(p=>p.Position).ToArray();
            double current=RailSpeed(rail,first,last);
            if(current<=.000001)throw new InvalidOperationException("区段没有移动距离，请先拖动节点建立方向。");
            if(changeTime)
            {
                if(speed<=0)throw new InvalidOperationException("修改通过时间时速度必须大于零。停顿请使用相同位置的两个节点。");
                // Do not reorder the special terminal samples found in original charts.
                if(!SpeedRange(rail,first,rail.Count-1))throw new InvalidOperationException("后方存在特殊尾节点，不能顺延时间。请改用保持时间模式。");
                double end=rail[last].Time,at=rail[first].Time;
                double scale=current/speed;
                var times=new double[last-first];
                for(int i=first+1;i<=last;i++)
                {
                    double duration=uniform?Vector3.Distance(positions[i-1],positions[i])*1000/speed:
                        (rail[i].Time-rail[i-1].Time)*scale;
                    at+=Math.Max(1,Math.Round(duration));
                    if(at>int.MaxValue||double.IsInfinity(at))throw new InvalidOperationException("速度过低，超出一代时间范围。");
                    times[i-first-1]=at;
                }
                double delta=at-end;
                if(rail.Last().Time+delta>int.MaxValue)throw new InvalidOperationException("顺延后超出一代时间范围。");
                for(int i=first+1;i<=last;i++)rail[i].Time=times[i-first-1];
                for(int i=last+1;i<rail.Count;i++)rail[i].Time+=delta;
                document.Length=Math.Max(document.Length,rail.Last().Time);
            }
            else
            {
                double scale=speed/current;
                // Compute first so invalid input never leaves a partially changed rail.
                var changed=new Vector3[last-first+1];changed[0]=positions[first];
                for(int i=first+1;i<=last;i++)
                {
                    Vector3 segment=positions[i]-positions[i-1];
                    double length=uniform?speed*(rail[i].Time-rail[i-1].Time)/1000:segment.magnitude*scale;
                    if(segment.sqrMagnitude<.00000001f&&length>.000001)
                        throw new InvalidOperationException("区段含停顿点，无法为该段推断方向。可关闭匀速或单独选择移动区段。");
                    changed[i-first]=changed[i-first-1]+segment.normalized*(float)length;
                    Vector3 value=changed[i-first];
                    if(float.IsNaN(value.x)||float.IsInfinity(value.x)||float.IsNaN(value.y)||float.IsInfinity(value.y)||float.IsNaN(value.z)||float.IsInfinity(value.z))
                        throw new InvalidOperationException("速度过大，轨迹坐标超出范围。");
                }
                Vector3 delta=changed.Last()-positions[last];
                for(int i=last+1;i<rail.Count;i++)
                {
                    Vector3 value=positions[i]+delta;
                    if(float.IsNaN(value.x)||float.IsInfinity(value.x)||float.IsNaN(value.y)||float.IsInfinity(value.y)||float.IsNaN(value.z)||float.IsInfinity(value.z))
                        throw new InvalidOperationException("后续轨迹坐标超出范围。");
                }
                for(int i=first+1;i<=last;i++)rail[i].Position=changed[i-first];
                for(int i=last+1;i<rail.Count;i++)rail[i].Position=positions[i]+delta;
            }
        }
        public static List<Note> PlaceCopies(ChartDocument document,IList<Note> sources,IList<double> beats,double offset)
        {
            var result=new List<Note>();
            var existing=new HashSet<string>(document.Notes.Select(n=>Key(document,n)));
            for(int i=0;i<sources.Count;i++)
            {
                var note=sources[i].Clone();
                note.Time=document.Time(beats[i]+offset);
                if(note.Time<0||!existing.Add(Key(document,note)))continue;
                document.Notes.Add(note);result.Add(note);
            }
            Extend(document,result);return result;
        }
        public static List<Note> Repeat(ChartDocument document,IList<Note> sources,int copies)
        {
            if(sources.Count==0)return new List<Note>();
            double start=Math.Floor(sources.Min(n=>document.Beat(n.Time))/4)*4;
            double end=sources.Max(n=>document.Beat(document.NoteEnd(n)));
            double lastStart=sources.Max(n=>document.Beat(n.Time));
            double span=Math.Max((Math.Floor((lastStart-start)/4+1e-8)+1)*4,
                Math.Ceiling((end-start)/4-1e-8)*4);
            var beats=sources.Select(n=>document.Beat(n.Time)).ToArray();
            var result=new List<Note>();
            for(int i=1;i<=copies;i++)result.AddRange(PlaceCopies(document,sources,beats,span*i));
            return result;
        }
        static string Key(ChartDocument document,Note note)
            =>(note.Extension?"扩展":"主谱")+Convert.ToBase64String(document.Record(note));
        static void Extend(ChartDocument document,IEnumerable<Note> notes)
        {
            foreach(var note in notes)document.Length=Math.Max(document.Length,document.NoteEnd(note)+1000);
        }
        public static void MirrorHorizontal(IEnumerable<Note> notes)
        {
            foreach(var note in notes)
                if(NotePlacement.Directional(note.Type))
                    note.Yaw=((-note.Yaw%360)+360)%360;
        }
        internal static void DragNoteGroup(IEnumerable<Note> notes,IReadOnlyDictionary<string,double> originals,double anchor,double target)
        {
            if(originals.Count==0||double.IsNaN(target)||double.IsInfinity(target)||
                double.IsNaN(anchor)||double.IsInfinity(anchor))return;
            double delta=Math.Max(-originals.Values.Min(),target-anchor);
            var list=notes.ToArray();
            var capacity=SlideCounts(list);
            var previous=list.Where(n=>originals.ContainsKey(n.Id)).Select(n=>(note:n,time:n.Time)).ToArray();
            foreach(var note in list)
                if(originals.TryGetValue(note.Id,out double start))note.Time=start+delta;
            if(!SlideCapacityFits(list,capacity))
                foreach(var item in previous)item.note.Time=item.time;
        }
        internal static int SlideArrowCount(Note note)
            =>note.HiddenType?0:note.Type==11?2:note.Type==2||note.Type==10?1:0;
        internal static Dictionary<double,int> SlideCounts(IEnumerable<Note> notes)
            =>notes.Where(n=>SlideArrowCount(n)>0).GroupBy(n=>Math.Round(n.Time))
                .ToDictionary(g=>g.Key,g=>g.Sum(SlideArrowCount));
        internal static bool SlideCapacityFits(IEnumerable<Note> notes,IReadOnlyDictionary<double,int> before)
            =>SlideCounts(notes).All(p=>p.Value<=Math.Max(2,before.TryGetValue(p.Key,out int old)?old:0));
        internal static bool CanPlaceSlide(IEnumerable<Note> notes,Note added)
            =>SlideArrowCount(added)==0||SlideArrowCount(added)+notes.Where(n=>Math.Round(n.Time)==Math.Round(added.Time))
                .Sum(SlideArrowCount)<=2;
        internal static void SetSlideBidirectional(IList<Note> all,IEnumerable<Note> selection,bool enabled)
        {
            var chosen=selection.Distinct().ToArray();
            if(chosen.Any(n=>n.Type==10))throw new InvalidOperationException("滑动长按不支持双向。");
            chosen=chosen.Where(n=>n.Type==2||n.Type==11).ToArray();
            var counts=SlideCounts(all);
            foreach(var note in chosen)
            {
                double time=Math.Round(note.Time);
                int delta=(enabled?2:1)-SlideArrowCount(note);
                counts[time]=(counts.TryGetValue(time,out int count)?count:0)+delta;
            }
            var before=SlideCounts(all);
            if(counts.Any(p=>p.Value>Math.Max(2,before.TryGetValue(p.Key,out int old)?old:0)))
                throw new InvalidOperationException("同一时刻最多两个滑动箭头；双向滑动已占两个。");
            foreach(var note in chosen)note.Type=enabled?11:2;
        }
        internal static bool PairSlide(Note note)=>note!=null&&note.Type==2&&!note.HiddenType;
        internal static bool SameSlideMoment(Note a,Note b)
            =>a.Extension==b.Extension&&a.Lane==b.Lane&&Math.Round(a.Time)==Math.Round(b.Time);
        internal static Note[] SelectedSlidePair(IEnumerable<Note> all,IEnumerable<Note> selection)
        {
            var pair=selection.ToArray();
            if(pair.Length!=2||pair[0].Id==pair[1].Id||!pair.All(PairSlide)||!SameSlideMoment(pair[0],pair[1]))
                return Array.Empty<Note>();
            var atTime=all.Where(n=>PairSlide(n)&&SameSlideMoment(n,pair[0])).Take(3).ToArray();
            return atTime.Length==2&&atTime.All(n=>pair.Any(p=>p.Id==n.Id))?pair:Array.Empty<Note>();
        }
        internal static double SlidePairDelta(double first,double second)
        {
            double difference=NotePlacement.SnapAngle(second-first,false);
            return difference>180?difference-360:difference;
        }
        internal static double SlidePairCenter(double first,double second)
            =>NotePlacement.SnapAngle(first+SlidePairDelta(first,second)*.5,false);
        internal static void RotateSlidePair(IList<Note> pair,Func<Note,double> read,Action<Note,double> write,double center)
        {
            if(pair.Count!=2||!pair.All(PairSlide)||!SameSlideMoment(pair[0],pair[1])||
                double.IsNaN(center)||double.IsInfinity(center))return;
            double first=read(pair[0]),second=read(pair[1]),delta=center-SlidePairCenter(first,second);
            write(pair[0],NotePlacement.SnapAngle(first+delta,false));
            write(pair[1],NotePlacement.SnapAngle(second+delta,false));
        }
        internal static void SetSlidePairSeparation(IList<Note> pair,Func<Note,double> read,Action<Note,double> write,double separation)
        {
            if(pair.Count!=2||!pair.All(PairSlide)||!SameSlideMoment(pair[0],pair[1])||
                double.IsNaN(separation)||double.IsInfinity(separation))return;
            double first=read(pair[0]),second=read(pair[1]),difference=SlidePairDelta(first,second);
            double center=SlidePairCenter(first,second),half=Math.Max(1,Math.Min(180,separation))*.5;
            double sign=difference<0&&half<90?-1:1;
            write(pair[0],NotePlacement.SnapAngle(center-sign*half,false));
            write(pair[1],NotePlacement.SnapAngle(center+sign*half,false));
        }
        internal static int SeparateSlidePairs(IEnumerable<Note> all,IEnumerable<Note> changed,
            Func<Note,double> read,Action<Note,double> write,double separation)
        {
            var edited=changed.ToArray();
            var ids=new HashSet<string>(edited.Select(n=>n.Id));
            if(ids.Count==0)return 0;
            var times=new HashSet<(double,bool,int)>(edited.Where(PairSlide).Select(n=>(Math.Round(n.Time),n.Extension,n.Lane)));
            int count=0;
            foreach(var group in all.Where(n=>PairSlide(n)&&times.Contains((Math.Round(n.Time),n.Extension,n.Lane)))
                .GroupBy(n=>(Math.Round(n.Time),n.Extension,n.Lane)))
            {
                var pair=group.ToArray();
                if(pair.Length!=2||!pair.Any(n=>ids.Contains(n.Id)))continue;
                double a=read(pair[0]),b=read(pair[1]);
                if(Math.Abs((a-b+540)%360-180)>.1)continue;
                double center=NotePlacement.SnapAngle(a+((b-a+540)%360-180)*.5,false);
                double half=Math.Max(1,Math.Min(90,separation))*.5;
                write(pair[0],NotePlacement.SnapAngle(center-half,false));
                write(pair[1],NotePlacement.SnapAngle(center+half,false));
                count++;
            }
            return count;
        }
        internal static Note[] AdjacentNoteGroup(IEnumerable<Note> notes,double time,bool previous)
        {
            double stamp=Math.Round(time),nearest=previous?double.NegativeInfinity:double.PositiveInfinity;
            var result=new List<Note>();
            foreach(var note in notes)
            {
                if(note.Type==0||note.Type==14)continue;
                double value=Math.Round(note.Time);
                if(previous?value>=stamp:value<=stamp)continue;
                if(previous?value>nearest:value<nearest){nearest=value;result.Clear();}
                if(value==nearest)result.Add(note);
            }
            return result.ToArray();
        }
        internal static void AuditionRange(ChartDocument document,IEnumerable<Note> selection,double cursor,out double start,out double end)
        {
            var notes=selection.ToArray();
            double first=notes.Length>0?notes.Min(n=>n.Time):cursor;
            double last=notes.Length>0?notes.Max(n=>document.NoteEnd(n)):document.Time(document.Beat(cursor)+4);
            start=Math.Max(0,document.Time(document.Beat(first)-1));
            end=Math.Min(document.Length,document.Time(document.Beat(last)+1));
        }
        internal static Vector2 ArrowSourceOffset(Vector2 offset,double degrees)
        {
            double radians=degrees*Math.PI/180,cos=Math.Cos(radians),sin=Math.Sin(radians);
            // Texture Y points up; positive authored yaw turns clockwise from up.
            return new Vector2((float)(cos*offset.x-sin*offset.y),(float)(sin*offset.x+cos*offset.y));
        }
        internal static Vector3 NoteMovementVector(Note note)
        {
            bool slide=NotePlacement.Directional(note.Type);
            bool independent=note.HasMovementDirection&&!slide;
            double yaw=(independent?note.MovementYaw:note.Yaw)*Math.PI/180,
                pitch=(independent?note.MovementPitch:note.Pitch)*Math.PI/180;
            var direction=new Vector3((float)(Math.Sin(yaw)*Math.Cos(pitch)),(float)Math.Sin(pitch),
                (float)(-Math.Cos(yaw)*Math.Cos(pitch)));
            if(note.MovementFreePlane&&!slide)
            {
                var right=note.MovementPlaneRight.normalized;
                var up=(note.MovementPlaneUp-right*Vector3.Dot(right,note.MovementPlaneUp)).normalized;
                var planar=right*Vector3.Dot(direction,right)+up*Vector3.Dot(direction,up);
                direction=planar.sqrMagnitude>.00000001f?planar.normalized:up;
            }
            return direction;
        }
        internal static Vector3 ProjectMovementPlane(Vector3 direction,Vector3 right,Vector3 up)
        {
            right=right.normalized;
            up=(up-right*Vector3.Dot(right,up)).normalized;
            var projected=right*Vector3.Dot(direction,right)+up*Vector3.Dot(direction,up);
            return projected.sqrMagnitude>.00000001f?projected.normalized:up;
        }
        internal static void SetMovementVector(Note note,Vector3 direction)
        {
            if(direction.sqrMagnitude<.00000001f)return;
            double yaw=(Math.Atan2(direction.x,-direction.z)*180/Math.PI+360)%360;
            double pitch=Math.Atan2(direction.y,Math.Sqrt(direction.x*direction.x+direction.z*direction.z))*180/Math.PI;
            note.MovementYaw=yaw;note.MovementPitch=pitch;
            if(NotePlacement.Directional(note.Type))
            {
                // The native arrow guide and body movement share this single direction.
                note.Yaw=yaw;note.Pitch=pitch;
                note.HasMovementDirection=false;note.MovementAlongSlideAngle=true;
            }
            else note.HasMovementDirection=true;
        }
        internal static void SetWorldMovementAngles(Note note,double yaw,double pitch)
        {
            if(!NotePlacement.SupportsMovement(note.Type)||double.IsNaN(yaw)||double.IsInfinity(yaw)||
                double.IsNaN(pitch)||double.IsInfinity(pitch))return;
            yaw*=Math.PI/180;pitch=Math.Max(-90,Math.Min(90,pitch))*Math.PI/180;
            note.MovementFreePlane=false;
            SetMovementVector(note,new Vector3((float)(Math.Sin(yaw)*Math.Cos(pitch)),(float)Math.Sin(pitch),
                (float)(-Math.Cos(yaw)*Math.Cos(pitch))));
        }
        internal static void WorldMovementAngles(Note note,out double yaw,out double pitch)
        {
            var direction=NoteMovementVector(note);
            yaw=(Math.Atan2(direction.x,-direction.z)*180/Math.PI+360)%360;
            pitch=Math.Atan2(direction.y,Math.Sqrt(direction.x*direction.x+direction.z*direction.z))*180/Math.PI;
        }
        // Bake a rail-relative preset into native world yaw/pitch. No camera or extra chart fields.
        internal static Vector3 RailNormalDirection(IList<RailPoint> rail,double time,bool inward,double offsetDegrees)
        {
            if(rail.Count<2)throw new System.IO.InvalidDataException("需要至少两个轨迹节点才能设置沿线方向。");
            var points=new List<Vector3>();var times=new List<double>();var lengths=new List<double>();
            foreach(var node in rail)
            {
                var position=RailWorld(node.Position);
                lengths.Add(points.Count==0?0:lengths[lengths.Count-1]+Vector3.Distance(points[points.Count-1],position));
                points.Add(position);times.Add(node.Time);
            }
            if(lengths[lengths.Count-1]<1e-6)throw new System.IO.InvalidDataException("轨迹没有有效长度。");
            var incoming=new Vector3[points.Count];var outgoing=new Vector3[points.Count];
            for(int i=1;i<points.Count;i++)
            {
                var edge=points[i]-points[i-1];
                incoming[i]=edge.sqrMagnitude>1e-10f?edge.normalized:incoming[i-1];
            }
            for(int i=points.Count-2;i>=0;i--)
            {
                var edge=points[i+1]-points[i];
                outgoing[i]=edge.sqrMagnitude>1e-10f?edge.normalized:outgoing[i+1];
            }
            int segment=0;
            while(segment<points.Count-2&&times[segment+1]<time)segment++;
            double fraction=times[segment+1]<=times[segment]?0:
                Math.Max(0,Math.Min(1,(time-times[segment])/(times[segment+1]-times[segment])));
            double distance=lengths[segment]+(lengths[segment+1]-lengths[segment])*fraction;
            var tangent=(points[segment+1]-points[segment]).normalized;
            if(tangent.sqrMagnitude<1e-8f)tangent=outgoing[segment].sqrMagnitude>1e-8f?
                outgoing[segment]:incoming[segment];
            if(fraction>1-1e-6&&segment+2<points.Count||fraction<1e-6&&segment>0)
            {
                int knot=fraction>1-1e-6?segment+1:segment;
                var average=incoming[knot]+outgoing[knot];
                if(average.sqrMagnitude>1e-8f)tangent=average.normalized;
            }
            Vector3 normal=Vector3.zero;double nearest=double.PositiveInfinity;
            for(int i=1;i<points.Count-1;i++)
            {
                double gap=Math.Abs(lengths[i]-distance);
                if(gap>=nearest)continue;
                if(incoming[i].sqrMagnitude<1e-8f||outgoing[i].sqrMagnitude<1e-8f)continue;
                var turn=outgoing[i]-incoming[i];
                turn-=tangent*Vector3.Dot(turn,tangent);
                if(turn.sqrMagnitude<1e-8f)continue;
                normal=turn.normalized;nearest=gap;
            }
            if(normal.sqrMagnitude<1e-8f)
            {
                normal=Vector3.Cross(Vector3.up,tangent);
                if(normal.sqrMagnitude<1e-8f)normal=Vector3.Cross(Vector3.forward,tangent);
                normal.Normalize();
            }
            if(!inward)normal=-normal;
            return MovementPlaneGeometry.Rotate(normal,tangent,(float)(offsetDegrees%360)).normalized;
        }
        internal static void SetRailNormalMovement(ChartDocument document,Note note,bool inward,double offsetDegrees)
        {
            if(!NotePlacement.SupportsMovement(note.Type))return;
            var direction=RailNormalDirection(document.Rail,note.Time,inward,offsetDegrees);
            note.Raw=document.Record(note);
            // Side describes the starting offset from the rail; remove a negative-distance reversal.
            ChartDocument.PutF(note.Raw,25,Math.Abs(ChartDocument.F(note.Raw,25)));
            note.MovementFreePlane=false;SetMovementVector(note,direction);
        }
        static Vector3 NoteMotionDirection(Note note)
        {
            var direction=NoteMovementVector(note);
            return note.Raw!=null&&note.Raw.Length>=29&&ChartDocument.F(note.Raw,25)<0?-direction:direction;
        }
        internal static void SetNoteMovementFreePlane(IEnumerable<Note> notes,bool enabled,Vector3 eye,Vector3 target,Vector3 up)
        {
            var forward=(target-eye).normalized;
            if(enabled&&forward.sqrMagnitude<.000001f)return;
            var right=Vector3.Cross(up,forward).normalized;
            if(enabled&&right.sqrMagnitude<.000001f)return;
            var vertical=Vector3.Cross(forward,right).normalized;
            foreach(var note in notes)
            {
                if(enabled&&NotePlacement.Directional(note.Type))
                    SetMovementVector(note,ProjectMovementPlane(NoteMovementVector(note),right,vertical));
                note.MovementFreePlane=enabled;
                if(enabled){note.MovementPlaneRight=right;note.MovementPlaneUp=vertical;}
            }
        }
        internal static void SetNoteMovementAlongSlide(IEnumerable<Note> notes,bool enabled)
        {
            foreach(var note in notes)
            {
                if(!NotePlacement.Directional(note.Type))continue;
                note.MovementAlongSlideAngle=true;
            }
        }
        internal static double NoteMotionScreenAngle(Note note,Vector3 point,Vector3 eye,Vector3 target,Vector3 up,float perspective)
        {
            var direction=Native.WindowsNoteDirection.Project(point+NoteMotionDirection(note),point,eye,target,up,perspective);
            return (Math.Atan2(direction.x,direction.y)*180/Math.PI+360)%360;
        }
        internal static void SetCameraPlaneDirection(Note note,double angle,Vector3 eye,Vector3 target,Vector3 up)
        {
            if(double.IsNaN(angle)||double.IsInfinity(angle))return;
            var forward=(target-eye).normalized;
            if(forward.sqrMagnitude<.000001f)return;
            var right=Vector3.Cross(up,forward).normalized;
            if(right.sqrMagnitude<.000001f)
                right=Vector3.Cross(Math.Abs(forward.y)<.99f?Vector3.up:Vector3.back,forward).normalized;
            var vertical=Vector3.Cross(forward,right).normalized;
            double radians=angle*Math.PI/180;
            var direction=right*(float)Math.Sin(radians)+vertical*(float)Math.Cos(radians);
            if(note.Raw!=null&&note.Raw.Length>=29&&ChartDocument.F(note.Raw,25)<0)direction=-direction;
            SetMovementVector(note,direction);
        }
        internal static void AlignCameraPlaneDirections(IEnumerable<Note> notes,Vector3 eye,Vector3 target,Vector3 up,float perspective)
        {
            double? angle=null;
            foreach(var note in notes)
            {
                if(!angle.HasValue)angle=NoteMotionScreenAngle(note,target,eye,target,up,perspective);
                SetCameraPlaneDirection(note,angle.Value,eye,target,up);
            }
        }
        internal static bool HasUnexportableNoteMovement(Note note)
        {
            if((!note.HasMovementDirection&&!note.MovementFreePlane)||!NotePlacement.Directional(note.Type)||note.Raw==null||note.Raw.Length<38||
                ChartDocument.F(note.Raw,25)==0||note.Raw[37]==0&&note.Type!=10)return false;
            var legacy=note.Clone();legacy.HasMovementDirection=false;legacy.MovementFreePlane=false;
            return (NoteMotionDirection(note)-NoteMotionDirection(legacy)).sqrMagnitude>.00000001f;
        }
        internal static void SetViewDirection(Note note,double delta,Vector3 point,Vector3 eye,Vector3 target,Vector3 up,float perspective)
        {
            Vector3 forward=(target-eye).normalized,right=Vector3.Cross(up,forward).normalized;
            Vector3 vertical=Vector3.Cross(forward,right),relative=point-eye;
            double weight=Math.Max(0,Math.Min(1,perspective));weight=weight*weight*weight;
            double basis=1-weight+weight*Vector3.Dot(relative,forward);
            if(Math.Abs(basis)<1e-8)return;
            double yaw=note.Yaw*Math.PI/180,pitch=note.Pitch*Math.PI/180;
            var direction=new Vector3((float)(Math.Sin(yaw)*Math.Cos(pitch)),(float)Math.Sin(pitch),
                (float)(-Math.Cos(yaw)*Math.Cos(pitch)));
            double depth=Vector3.Dot(direction,forward);
            // Off-center perspective adds a depth-dependent screen offset. Rotate in
            // projected coordinates, then invert it instead of reflecting world X.
            double offsetX=weight*Vector3.Dot(relative,right)*depth,offsetY=weight*Vector3.Dot(relative,vertical)*depth;
            double x=basis*Vector3.Dot(direction,right)-offsetX,y=basis*Vector3.Dot(direction,vertical)-offsetY;
            // A guide parallel to the viewing ray has no screen angle to rotate.
            if(x*x+y*y<1e-12)
            {x=0;y=basis;depth=0;offsetX=offsetY=0;}
            double radians=delta*Math.PI/180,cos=Math.Cos(radians),sin=Math.Sin(radians);
            double rotatedX=x*cos+y*sin,rotatedY=-x*sin+y*cos;
            Vector3 result=right*(float)((rotatedX+offsetX)/basis)+vertical*(float)((rotatedY+offsetY)/basis)+forward*(float)depth;
            note.Yaw=(Math.Atan2(result.x,-result.z)*180/Math.PI+360)%360;
            note.Pitch=Math.Atan2(result.y,Math.Sqrt(result.x*result.x+result.z*result.z))*180/Math.PI;
        }
        public static bool RailRange(IList<RailPoint> rail,int a,int b)
        {
            if(a<0||b<0||a>=rail.Count||b>=rail.Count||Math.Abs(a-b)<2)return false;
            int first=Math.Min(a,b),last=Math.Max(a,b);
            for(int i=first+1;i<=last;i++)if(rail[i].Time<=rail[i-1].Time)return false;
            return true;
        }
        public static void ShapeRail(IList<RailPoint> rail,int a,int b,bool smooth)
        {
            if(!RailRange(rail,a,b))return;
            int first=Math.Min(a,b),last=Math.Max(a,b);
            var original=rail.Select(p=>p.Position).ToArray();
            for(int i=first;i<last;i++)rail[i].CurveSegment=false;
            for(int i=first+1;i<last;i++)
            {
                if(smooth)
                {
                    float t=(float)((rail[i].Time-rail[i-1].Time)/(rail[i+1].Time-rail[i-1].Time));
                    rail[i].Position=Vector3.Lerp(original[i],Vector3.Lerp(original[i-1],original[i+1],t),.5f);
                }
                else
                {
                    float t=(float)((rail[i].Time-rail[first].Time)/(rail[last].Time-rail[first].Time));
                    rail[i].Position=Vector3.Lerp(original[first],original[last],t);
                }
            }
        }
        public static RailPoint InsertMidpoint(IList<RailPoint> rail,int left)
        {
            if(left<0||left+1>=rail.Count||rail[left+1].Time-rail[left].Time<2)return null;
            var point=new RailPoint{Time=(rail[left].Time+rail[left+1].Time)/2,
                Position=(rail[left].Position+rail[left+1].Position)/2,EditorKey=true};
            rail.Insert(left+1,point);return point;
        }
        public static RailPoint InsertRailAt(IList<RailPoint> rail,int left,double time)
        {
            if(left<0||left+1>=rail.Count||double.IsNaN(time)||double.IsInfinity(time))return null;
            var a=rail[left];var b=rail[left+1];
            if(time-a.Time<1||b.Time-time<1)return null;
            float fraction=(float)((time-a.Time)/(b.Time-a.Time));
            var point=new RailPoint{Time=time,Position=Vector3.Lerp(a.Position,b.Position,fraction),
                CurveT=Mathf.Lerp(RailKey(a)?0:a.CurveT,RailKey(b)?1:b.CurveT,fraction),EditorKey=true};
            rail.Insert(left+1,point);PromoteRailPoint(rail,left+1);return point;
        }
        public static List<Note[]> ConflictingNoteGroups(IEnumerable<Note> notes)
        {
            var conflicts=new List<Note[]>();
            foreach(var chord in notes.Where(n=>!n.Hidden&&n.Type>0&&(n.Type<=11||n.Type==15)&&
                !double.IsNaN(n.Time)&&!double.IsInfinity(n.Time))
                .GroupBy(n=>(Math.Round(n.Time),n.Lane,n.Extension)))
            {
                var entries=chord.ToArray();
                bool Slide(Note n)=>n.Type==2||n.Type==10;
                if(entries.Length==2&&entries.All(Slide))continue;
                var slides=entries.Where(Slide).ToArray();
                if(slides.Length>2)conflicts.Add(slides);
                foreach(var duplicate in entries.Where(n=>slides.Length<=2||!Slide(n)).GroupBy(n=>n.Type))
                    if(duplicate.Count()>1)conflicts.Add(duplicate.ToArray());
            }
            return conflicts;
        }
        public static void ArcRail(IList<RailPoint> rail,int first,int last,float degrees,Vector3 normal,
            float radius,int segments,bool preserveLength)
        {
            if(!SpeedRange(rail,first,last))throw new InvalidOperationException("请选择时间递增的轨迹区段。");
            if(float.IsNaN(degrees)||float.IsInfinity(degrees)||Math.Abs(degrees)<1||Math.Abs(degrees)>360||
                float.IsNaN(radius)||float.IsInfinity(radius)||radius<0||
                float.IsNaN(normal.sqrMagnitude)||float.IsInfinity(normal.sqrMagnitude)||normal.sqrMagnitude<.000001f)
                throw new InvalidOperationException("圆弧角度须在 1 到 360 度，半径须为非负有效数值。");
            var a=rail[first];var b=rail[last];
            double length=0;
            for(int i=first+1;i<=last;i++)length+=Vector3.Distance(rail[i-1].Position,rail[i].Position);
            if(double.IsNaN(length)||double.IsInfinity(length)||length<.000001)
                throw new InvalidOperationException("选段没有有效长度，请先放置两个不同位置的节点。");
            int parts=(int)Math.Ceiling(Math.Abs(degrees)/90);
            segments=Math.Max(parts*4,Math.Min(256,segments));
            segments=(segments+parts-1)/parts*parts;
            if(b.Time-a.Time<segments)throw new InvalidOperationException("选段时间过短，请扩大时间范围或减少采样段数。");
            normal=normal.normalized;
            Vector3 direction=b.Position-a.Position;
            direction-=normal*Vector3.Dot(direction,normal);
            if(direction.sqrMagnitude<.000001f)
                for(int i=first+1;i<=last;i++)
                {
                    direction=rail[i].Position-a.Position;direction-=normal*Vector3.Dot(direction,normal);
                    if(direction.sqrMagnitude>.000001f)break;
                }
            if(direction.sqrMagnitude<.000001f)
                direction=Vector3.Cross(normal,Math.Abs(normal.x)<.8f?Vector3.right:Vector3.up);
            Vector3 forward=direction.normalized,side=Vector3.Cross(normal,forward).normalized;
            double angle=degrees*Math.PI/180,absolute=Math.Abs(angle);
            bool full=Math.Abs(degrees)>=359.999f;
            double chosenRadius=radius;
            if(preserveLength||chosenRadius==0)
                chosenRadius=preserveLength||full?
                    length/(2*segments*Math.Sin(absolute/(2*segments))):
                    direction.magnitude/(2*Math.Sin(absolute/2));
            if(chosenRadius<.000001||chosenRadius>10000000)
                throw new InvalidOperationException("圆弧半径超出可编辑范围。");
            Vector3 radial=full?-side*(float)Math.Sign(angle):
                -forward*(float)Math.Sin(absolute/2)-side*(float)(Math.Cos(absolute/2)*Math.Sign(angle));
            radial*=(float)chosenRadius;
            Vector3 origin=a.Position;
            Func<double,Vector3> at=t=>{
                if(t==0||full&&t==1)return origin;
                double theta=angle*t;
                return origin+radial*((float)Math.Cos(theta)-1)+Vector3.Cross(normal,radial)*(float)Math.Sin(theta);
            };
            var samples=new List<RailPoint>{a};
            int perPart=segments/parts;
            for(int i=1;i<segments;i++)
                samples.Add(new RailPoint{Time=Math.Round(a.Time+(b.Time-a.Time)*i/segments),
                    Position=at((double)i/segments),CurveSample=i%perPart!=0,EditorKey=i%perPart==0});
            samples.Add(b);
            Vector3 end=at(1),shift=end-b.Position;
            for(int part=0;part<parts;part++)
            {
                int left=part*perPart,right=(part+1)*perPart;
                Vector3 start=at((double)left/segments),finish=at((double)right/segments);
                Vector3 bend=at((left+right)*.5/segments)-(start+finish)*.5f;
                for(int i=left;i<right;i++)
                {
                    var point=samples[i];float t=(float)(i-left)/perPart;
                    if(i!=0)point.Position=at((double)i/segments);
                    point.SpeedSample=false;point.CurveSegment=i==left;
                    point.CurveBend=i==left?bend:Vector3.zero;
                    point.CurveT=t;
                    point.CurveOffset=i==left?Vector3.zero:
                        point.Position-(Vector3.Lerp(start,finish,t)+4*t*(1-t)*bend);
                }
            }
            a.EditorKey=b.EditorKey=true;a.CurveSample=b.CurveSample=false;a.SpeedSample=b.SpeedSample=false;
            b.Position=end;
            for(int i=last+1;i<rail.Count;i++)rail[i].Position+=shift;
            for(int i=last;i>=first;i--)rail.RemoveAt(i);
            for(int i=0;i<samples.Count;i++)rail.Insert(first+i,samples[i]);
        }
        public static void CurveRail(IList<RailPoint> rail,int first,int last,Vector3 bend,int segments)
        {
            if(!SpeedRange(rail,first,last))throw new InvalidOperationException("请选择时间递增的轨迹区段。");
            if(float.IsNaN(bend.sqrMagnitude)||float.IsInfinity(bend.sqrMagnitude))
                throw new InvalidOperationException("曲线偏移必须是有效数值。");
            segments=Mathf.Clamp(segments,2,256);
            var a=rail[first];var b=rail[last];
            double from=a.Time,to=b.Time;
            Vector3 start=a.Position,end=b.Position;
            bool existingCurve=a.CurveSegment&&NextRailKey(rail,first,1)==last;
            // Bake the quadratic into native samples while preserving existing records and their times.
            var samples=new List<RailPoint>();
            for(int i=first;i<=last;i++)samples.Add(rail[i]);
            var parameters=samples.ToDictionary(p=>p,p=>existingCurve&&!RailKey(p)?p.CurveT:
                (float)((p.Time-from)/(to-from)));
            if(bend.sqrMagnitude>0)
                for(int i=1;i<segments;i++)
                {
                    float t=(float)i/segments;
                    if(parameters.Values.Any(p=>Math.Abs(p-t)<.00001f))continue;
                    var left=samples.Where(p=>parameters[p]<t).OrderBy(p=>parameters[p]).Last();
                    var right=samples.Where(p=>parameters[p]>t).OrderBy(p=>parameters[p]).First();
                    double time=Math.Round(left.Time+(right.Time-left.Time)*(t-parameters[left])/(parameters[right]-parameters[left]));
                    if(time-from<1||to-time<1||samples.Any(p=>Math.Abs(p.Time-time)<1))continue;
                    var sample=new RailPoint{Time=time,CurveSample=true};
                    samples.Add(sample);parameters.Add(sample,t);
                }
            samples.Sort((x,y)=>x.Time.CompareTo(y.Time));
            foreach(var point in samples)
            {
                float t=parameters[point];
                Vector3 residual=existingCurve&&bend.sqrMagnitude>0?point.CurveOffset:Vector3.zero;
                point.Position=Vector3.Lerp(start,end,t)+4*t*(1-t)*bend+residual;
                point.CurveOffset=residual;
                // Curve geometry participates in speed baking; only speed-boundary samples are disposable.
                if(point.SpeedSample){point.SpeedSample=false;point.CurveSample=true;}
            }
            a.CurveSample=b.CurveSample=false;
            a.EditorKey=b.EditorKey=true;
            var keys=samples.Where(p=>!p.CurveSample).ToArray();
            for(int k=0;k+1<keys.Length;k++)
            {
                var left=keys[k];var right=keys[k+1];
                float span=parameters[right]-parameters[left];
                left.CurveSegment=bend.sqrMagnitude>0;
                left.CurveBend=bend*span*span;
                foreach(var sample in samples.Where(p=>p.CurveSample&&p.Time>left.Time&&p.Time<right.Time))
                {
                    sample.CurveT=(parameters[sample]-parameters[left])/span;
                    sample.CurveSegment=false;
                }
            }
            for(int i=last;i>=first;i--)rail.RemoveAt(i);
            for(int i=0;i<samples.Count;i++)rail.Insert(first+i,samples[i]);
        }
        public static float RailCurvature(Vector3 start,Vector3 end,Vector3 bend)
        {
            Vector3 chord=end-start;float length=chord.magnitude;
            return length<.000001f?0:8*Vector3.Cross(chord,bend).magnitude/(length*length*length);
        }
        public static Vector3 RailCurvatureBend(Vector3 start,Vector3 end,Vector3 bend,float curvature)
        {
            if(float.IsNaN(curvature)||float.IsInfinity(curvature)||curvature<0)
                throw new ArgumentException("曲率必须是非负有限数值。");
            Vector3 chord=end-start;float length=chord.magnitude;
            if(length<.000001f)throw new ArgumentException("重合端点请先使用圆形轨迹控制点。");
            Vector3 axis=chord/length,parallel=axis*Vector3.Dot(bend,axis),normal=bend-parallel;
            if(normal.sqrMagnitude<.00000001f)
            {
                Vector3 reference=Mathf.Abs(axis.y)<.9f?Vector3.up:Vector3.right;
                normal=reference-axis*Vector3.Dot(reference,axis);
            }
            return parallel+normal.normalized*(curvature*length*length/8);
        }
        public static void RetimeRailCurve(ChartDocument doc,RailPoint start,RailPoint end,double speed)
        {
            if(doc.RailSpeeds.Count>0){BakeRailSpeeds(doc);return;}
            int first=doc.Rail.IndexOf(start),last=doc.Rail.IndexOf(end);
            if(!SpeedRange(doc.Rail,first,last)||speed<=0||double.IsNaN(speed)||double.IsInfinity(speed))
                throw new ArgumentException("匀速曲线需要有效的区段和速度。");
            double at=start.Time,oldEnd=end.Time;
            var times=new double[last-first];
            for(int i=first+1;i<=last;i++)
            {
                at+=Vector3.Distance(doc.Rail[i-1].Position,doc.Rail[i].Position)*1000/speed;
                times[i-first-1]=Math.Round(at);
                if(times[i-first-1]<=(i==first+1?start.Time:times[i-first-2])||at>int.MaxValue)
                    throw new InvalidOperationException("匀速采样间隔不足一毫秒，请减少采样段数或降低速度。");
            }
            double shift=times.Last()-oldEnd;
            for(int i=last+1;i<doc.Rail.Count;i++)
                if(doc.Rail[i].Time>=oldEnd&&doc.Rail[i].Time+shift>int.MaxValue)
                    throw new InvalidOperationException("轨迹时间超出一代范围。");
            for(int i=first+1;i<=last;i++)doc.Rail[i].Time=times[i-first-1];
            for(int i=last+1;i<doc.Rail.Count;i++)
                if(doc.Rail[i].Time>=oldEnd)doc.Rail[i].Time+=shift;
            doc.Length=Math.Max(doc.Length,end.Time);
        }
        public static void LimitRailCurveLength(IList<RailPoint> rail,int first,int last,double maximum)
        {
            if(!SpeedRange(rail,first,last)||maximum<=0||double.IsNaN(maximum)||double.IsInfinity(maximum))
                throw new ArgumentException("曲线长度限制无效。");
            double length=0;
            for(int i=first+1;i<=last;i++)length+=Vector3.Distance(rail[i-1].Position,rail[i].Position);
            if(length<.000001)return;
            float scale=(float)(maximum/length);
            Vector3 origin=rail[first].Position,oldEnd=rail[last].Position;
            for(int i=first;i<=last;i++)
            {
                rail[i].Position=origin+(rail[i].Position-origin)*scale;
                if(i<last)rail[i].CurveBend*=scale;
                rail[i].CurveOffset*=scale;
            }
            Vector3 shift=rail[last].Position-oldEnd;
            for(int i=last+1;i<rail.Count;i++)rail[i].Position+=shift;
        }
        public static bool RailKey(RailPoint point)=>!point.SpeedSample&&!point.CurveSample;
        public static void PromoteRailPoint(IList<RailPoint> rail,int index)
        {
            int first=NextRailKey(rail,index,-1),last=NextRailKey(rail,index,1);
            var point=rail[index];
            if(first>=0&&last>=0&&rail[first].CurveSegment)
            {
                var start=rail[first];Vector3 bend=start.CurveBend;
                float t=Mathf.Clamp(point.CurveT,.00001f,.99999f);
                start.CurveBend=bend*t*t;
                point.CurveBend=bend*(1-t)*(1-t);point.CurveSegment=true;
                for(int i=first+1;i<last;i++)
                {
                    if(i==index)continue;
                    var sample=rail[i];
                    sample.CurveT=i<index?sample.CurveT/t:(sample.CurveT-t)/(1-t);
                    var left=i<index?start:point;var right=i<index?point:rail[last];
                    float u=sample.CurveT;
                    sample.CurveOffset=sample.Position-(Vector3.Lerp(left.Position,right.Position,u)+4*u*(1-u)*left.CurveBend);
                }
            }
            point.CurveSample=point.SpeedSample=false;
            point.EditorKey=true;point.CurveOffset=Vector3.zero;
        }
        public static int NextRailKey(IList<RailPoint> rail,int index,int direction)
        {
            if(direction==0)return -1;
            direction=direction>0?1:-1;
            for(index+=direction;index>=0&&index<rail.Count;index+=direction)
                if(RailKey(rail[index]))return index;
            return -1;
        }
        public static void RefreshRailCurves(IList<RailPoint> rail)
        {
            int first=-1;
            for(int i=0;i<rail.Count;i++)
            {
                if(!RailKey(rail[i]))continue;
                if(first>=0&&rail[first].CurveSegment)
                {
                    var start=rail[first];var end=rail[i];
                    for(int j=first+1;j<i;j++)
                    {
                        var sample=rail[j];if(!sample.CurveSample)continue;
                        float t=sample.CurveT;
                        sample.Position=Vector3.Lerp(start.Position,end.Position,t)+4*t*(1-t)*start.CurveBend+sample.CurveOffset;
                    }
                }
                first=i;
            }
        }
        public static void RecoverRailCurves(IList<RailPoint> rail)
        {
            var indices=Enumerable.Range(0,rail.Count).Where(i=>RailKey(rail[i])).ToArray();
            if(indices.Length>=7&&indices.All(i=>!rail[i].CurveRecovered&&!rail[i].CurveSegment)&&
                RecoverEllipticRailRun(rail,indices,0,indices.Length-1))
            {
                foreach(var point in rail)point.CurveRecovered=true;
                return;
            }
            int first=0;
            for(int i=1;i<indices.Length;i++)
            {
                var previous=rail[indices[i-1]];var point=rail[indices[i]];
                bool existingCurve=false;
                for(int j=indices[i-1]+1;j<indices[i];j++)
                    if(rail[j].CurveSample){existingCurve=true;break;}
                if(existingCurve||(previous.CurveRecovered&&point.CurveRecovered)||
                    point.Time<=previous.Time||point.Position.Equals(previous.Position))
                {
                    RecoverRailRun(rail,indices,first,i-1);first=i;continue;
                }
                bool corner=false;
                if(i+1<indices.Length)
                {
                    // Use native tangents, not the long chords left after hiding samples.
                    int index=indices[i];
                    Vector3 incoming=point.Position-rail[index-1].Position,outgoing=rail[index+1].Position-point.Position;
                    corner=incoming.sqrMagnitude>.00000001f&&outgoing.sqrMagnitude>.00000001f&&
                        Vector3.Dot(incoming.normalized,outgoing.normalized)<.9063078f&&
                        !ContinuousRailTurn(rail,indices,i);
                }
                if(point.EditorKey||point.CurveSegment||corner)
                {RecoverRailRun(rail,indices,first,i);first=i;}
            }
            RecoverRailRun(rail,indices,first,indices.Length-1);
            // Recovery is a one-time interpretation of native samples. Re-fitting the
            // remaining handles would treat fitted chords as new source geometry.
            foreach(var point in rail)point.CurveRecovered=true;
        }
        static bool ContinuousRailTurn(IList<RailPoint> rail,int[] indices,int at)
        {
            bool Similar(int left,int right)
            {
                if(left<1||right+1>=indices.Length)return false;
                if(indices[left]-indices[left-1]!=1||indices[left+1]-indices[left]!=1||
                    indices[right]-indices[right-1]!=1||indices[right+1]-indices[right]!=1)return false;
                var a=rail[indices[left-1]];var b=rail[indices[left]];
                var c=rail[indices[right]];var d=rail[indices[right+1]];
                if(b.EditorKey||c.EditorKey||b.Time<=a.Time||d.Time<=c.Time)return false;
                Vector3 u=b.Position-a.Position,v=rail[indices[left+1]].Position-b.Position;
                Vector3 w=c.Position-rail[indices[right-1]].Position,x=d.Position-c.Position;
                if(u.sqrMagnitude<.00000001f||v.sqrMagnitude<.00000001f||
                    w.sqrMagnitude<.00000001f||x.sqrMagnitude<.00000001f)return false;
                float angle=Vector3.Angle(u,v),other=Vector3.Angle(w,x);
                if(angle<.1f||other<.1f||angle>80||other>80||
                    Vector3.Dot(Vector3.Cross(u,v).normalized,Vector3.Cross(w,x).normalized)<.98f)return false;
                float curvature=angle/(u.magnitude+v.magnitude),next=other/(w.magnitude+x.magnitude);
                return curvature>next*.15f&&curvature<next*6;
            }
            // Sparse circular samples may turn more than 25 degrees at each record.
            // Require continuing curvature on BOTH sides, so isolated corners stay editable.
            bool before=Similar(at-1,at),after=Similar(at,at+1);
            return before&&after||at==1&&after||at==indices.Length-2&&before;
        }
        static bool CircularRailRun(IList<RailPoint> rail,int[] indices,int first,int last,float length,out float radius)
        {
            radius=0;if(last-first<3)return false;
            Vector3 origin=rail[indices[first]].Position;
            Vector3 a=rail[indices[first+(last-first)/3]].Position-origin;
            Vector3 b=rail[indices[first+(last-first)*2/3]].Position-origin;
            Vector3 normal=Vector3.Cross(a,b);
            if(normal.sqrMagnitude<.00000001f)return false;
            Vector3 center=origin+(Vector3.Cross(b,normal)*a.sqrMagnitude+
                Vector3.Cross(normal,a)*b.sqrMagnitude)/(2*normal.sqrMagnitude);
            radius=Vector3.Distance(origin,center);
            if(radius<.00001f||float.IsNaN(radius)||float.IsInfinity(radius))return false;
            normal.Normalize();float tolerance=Math.Max(.0001f,radius*.001f);
            for(int i=first;i<=last;i++)
            {
                Vector3 point=rail[indices[i]].Position;
                if(Math.Abs(Vector3.Dot(point-origin,normal))>tolerance||
                    Math.Abs(Vector3.Distance(point,center)-radius)>tolerance)return false;
            }
            return length<=radius*6.4f;
        }
        static void RecoverRailRun(IList<RailPoint> rail,int[] indices,int first,int last)
        {
            var pending=new Stack<(int first,int last)>();pending.Push((first,last));
            while(pending.Count>0)
            {
                var range=pending.Pop();first=range.first;last=range.last;
                if(last-first<2)continue;
                if(RecoverEllipticRailRun(rail,indices,first,last))continue;
                var start=rail[indices[first]];var end=rail[indices[last]];
                var distances=new float[last-first+1];
                for(int i=first+1;i<=last;i++)
                    distances[i-first]=distances[i-first-1]+Vector3.Distance(rail[indices[i-1]].Position,rail[indices[i]].Position);
                float length=distances[last-first];
                if(length<=.000001f||float.IsNaN(length)||float.IsInfinity(length))continue;
                bool circular=CircularRailRun(rail,indices,first,last,length,out float radius);
                if(circular&&length>radius*1.65f)
                {
                    int middle=(first+last)/2;
                    pending.Push((middle,last));pending.Push((first,middle));continue;
                }
                Vector3 bend=Vector3.zero;float error=float.PositiveInfinity;
                int split=(first+last)/2;float[] parameters=null;
                // Native records contain positions and timestamps, not Bezier parameters.
                // Include geometric chord projection so timing and sampling density do not dictate shape.
                Vector3 chord=end.Position-start.Position;
                for(int mode=0;mode<4;mode++)
                {
                    var trial=new float[last-first+1];trial[trial.Length-1]=1;
                    Vector3 numerator=Vector3.zero;float denominator=0;
                    for(int i=first+1;i<last;i++)
                    {
                        float t=mode==0?distances[i-first]/length:mode==1?(float)(i-first)/(last-first):
                            mode==2?(float)((rail[indices[i]].Time-start.Time)/(end.Time-start.Time)):
                            chord.sqrMagnitude>1e-10f?Mathf.Clamp01(Vector3.Dot(rail[indices[i]].Position-start.Position,chord)/chord.sqrMagnitude):
                            distances[i-first]/length;
                        if(t<=trial[i-first-1]||t>=1){denominator=0;break;}
                        trial[i-first]=t;float w=4*t*(1-t);
                        numerator+=(rail[indices[i]].Position-Vector3.Lerp(start.Position,end.Position,t))*w;
                        denominator+=w*w;
                    }
                    if(denominator<=.000001f)continue;
                    Vector3 candidate=numerator/denominator;float candidateError=0;int candidateSplit=split;
                    for(int i=first+1;i<last;i++)
                    {
                        float t=trial[i-first];
                        float residual=Vector3.Distance(rail[indices[i]].Position,
                            Vector3.Lerp(start.Position,end.Position,t)+4*t*(1-t)*candidate);
                        if(residual>candidateError){candidateError=residual;candidateSplit=i;}
                    }
                    if(candidateError<error)
                    {error=candidateError;bend=candidate;split=candidateSplit;parameters=trial;}
                }
                if(parameters==null)continue;
                float tolerance=Math.Max(.0001f,length*(circular?.035f:.006f));
                if(error>tolerance)
                    RefineRailFit(rail,indices,first,last,ref bend,ref parameters,ref error,ref split);
                if(error>tolerance)
                {
                    split=Math.Max(first+1,Math.Min(last-1,split));
                    pending.Push((split,last));pending.Push((first,split));continue;
                }
                // Group only editor handles. Keep every native record, time and position;
                // residuals retain the exact original path when a control is later moved.
                start.CurveSegment=true;start.CurveBend=bend;
                for(int i=first+1;i<last;i++)
                {
                    var sample=rail[indices[i]];float t=parameters[i-first];
                    sample.CurveSample=true;sample.CurveSegment=false;sample.CurveT=t;
                    sample.CurveOffset=sample.Position-(Vector3.Lerp(start.Position,end.Position,t)+4*t*(1-t)*bend);
                }
            }
        }
        static void RefineRailFit(IList<RailPoint> rail,int[] indices,int first,int last,
            ref Vector3 bend,ref float[] parameters,ref float error,ref int split)
        {
            Vector3 origin=rail[indices[first]].Position,chord=rail[indices[last]].Position-origin;
            var trial=(float[])parameters.Clone();
            Vector3 candidate=bend;
            for(int iteration=0;iteration<12;iteration++)
            {
                for(int i=1;i<trial.Length-1;i++)
                {
                    Vector3 target=rail[indices[first+i]].Position-origin;
                    float t=trial[i],lower=trial[i-1],upper=trial[i+1];
                    // Ordered closest-point refinement separates speed from geometry.
                    for(int step=0;step<5;step++)
                    {
                        Vector3 offset=chord*t+4*t*(1-t)*candidate-target;
                        Vector3 tangent=chord+4*(1-2*t)*candidate;
                        float slope=Vector3.Dot(offset,tangent);
                        if(slope>0)upper=t;else lower=t;
                        float hessian=tangent.sqrMagnitude-8*Vector3.Dot(offset,candidate);
                        float next=hessian>1e-10f?t-slope/hessian:(lower+upper)*.5f;
                        next=Mathf.Clamp(next,lower,upper);
                        Vector3 nextOffset=chord*next+4*next*(1-next)*candidate-target;
                        if(nextOffset.sqrMagnitude>offset.sqrMagnitude)next=(next+t)*.5f;
                        if(Math.Abs(next-t)<1e-7f)break;
                        t=next;
                    }
                    trial[i]=t;
                }
                Vector3 numerator=Vector3.zero;float denominator=0;
                for(int i=1;i<trial.Length-1;i++)
                {
                    float t=trial[i],w=4*t*(1-t);
                    numerator+=(rail[indices[first+i]].Position-origin-chord*t)*w;
                    denominator+=w*w;
                }
                if(denominator<=1e-10f)return;
                candidate=numerator/denominator;
                float trialError=0;int trialSplit=(first+last)/2;
                for(int i=1;i<trial.Length-1;i++)
                {
                    float t=trial[i];
                    float residual=(rail[indices[first+i]].Position-origin-chord*t-4*t*(1-t)*candidate).magnitude;
                    if(residual>trialError){trialError=residual;trialSplit=first+i;}
                    if(t<=trial[i-1]||t>=1)return;
                }
                if(trialError<error)
                {bend=candidate;parameters=(float[])trial.Clone();error=trialError;split=trialSplit;}
            }
        }
        static bool RecoverEllipticRailRun(IList<RailPoint> rail,int[] indices,int first,int last)
        {
            int count=last-first+1;
            if(count<7)return false;
            Vector3 origin=Vector3.zero;
            for(int i=first;i<=last;i++)origin+=rail[indices[i]].Position/count;
            Vector3 x=Vector3.zero,normal=Vector3.zero;
            for(int i=first;i<=last;i++)
            {
                Vector3 delta=rail[indices[i]].Position-origin;
                if(delta.sqrMagnitude>x.sqrMagnitude)x=delta;
            }
            float size=x.magnitude;
            if(size<.0001f||float.IsNaN(size)||float.IsInfinity(size))return false;
            x/=size;
            for(int i=first;i<=last;i++)
            {
                Vector3 cross=Vector3.Cross(x,rail[indices[i]].Position-origin);
                if(cross.sqrMagnitude>normal.sqrMagnitude)normal=cross;
            }
            if(normal.sqrMagnitude<size*size*.000001f)return false;
            normal.Normalize();Vector3 y=Vector3.Cross(normal,x).normalized;
            var coordinates=new Vector2[count];
            var matrix=new double[5,6];
            var row=new double[5];
            for(int i=0;i<count;i++)
            {
                var point=rail[indices[first+i]];
                if(i>0&&(point.EditorKey||point.CurveRecovered||point.Time<=rail[indices[first+i-1]].Time)&&i<count-1)return false;
                Vector3 delta=point.Position-origin;
                if(Math.Abs(Vector3.Dot(delta,normal))>Math.Max(.0001f,size*.001f))return false;
                double u=Vector3.Dot(delta,x)/size,v=Vector3.Dot(delta,y)/size;
                coordinates[i]=new Vector2((float)u,(float)v);
                row[0]=u*u;row[1]=u*v;row[2]=v*v;row[3]=u;row[4]=v;
                for(int a=0;a<5;a++)
                {
                    for(int b=0;b<5;b++)matrix[a,b]+=row[a]*row[b];
                    matrix[a,5]+=row[a];
                }
            }
            // Fit a planar conic in normalized coordinates; reject singular or non-elliptic fits.
            for(int a=0;a<5;a++)
            {
                int pivot=a;
                for(int b=a+1;b<5;b++)if(Math.Abs(matrix[b,a])>Math.Abs(matrix[pivot,a]))pivot=b;
                if(Math.Abs(matrix[pivot,a])<1e-10)return false;
                for(int b=a;b<6;b++){double temp=matrix[a,b];matrix[a,b]=matrix[pivot,b];matrix[pivot,b]=temp;}
                double divisor=matrix[a,a];
                for(int b=a;b<6;b++)matrix[a,b]/=divisor;
                for(int b=0;b<5;b++)
                {
                    if(b==a)continue;
                    double factor=matrix[b,a];
                    for(int c=a;c<6;c++)matrix[b,c]-=factor*matrix[a,c];
                }
            }
            double aa=matrix[0,5],bb=matrix[1,5],cc=matrix[2,5],dd=matrix[3,5],ee=matrix[4,5];
            double determinant=4*aa*cc-bb*bb;
            if(aa<=0||cc<=0||determinant<=1e-8)return false;
            double cx=(bb*ee-2*cc*dd)/determinant,cy=(bb*dd-2*aa*ee)/determinant;
            double level=1-(aa*cx*cx+bb*cx*cy+cc*cy*cy+dd*cx+ee*cy);
            double gap=Math.Sqrt((aa-cc)*(aa-cc)+bb*bb),small=(aa+cc-gap)*.5,large=(aa+cc+gap)*.5;
            if(level<=0||small<=0||large/small>400)return false;
            double angle=.5*Math.Atan2(bb,aa-cc),cos=Math.Cos(angle),sin=Math.Sin(angle);
            double rx=Math.Sqrt(level/large),ry=Math.Sqrt(level/small);
            var angles=new double[count];double direction=0;
            for(int i=0;i<count;i++)
            {
                double u=coordinates[i].x-cx,v=coordinates[i].y-cy;
                double radial=(aa*u*u+bb*u*v+cc*v*v)/level;
                if(double.IsNaN(radial)||Math.Abs(radial-1)>.006)return false;
                double theta=Math.Atan2((-u*sin+v*cos)/ry,(u*cos+v*sin)/rx);
                if(i==0){angles[0]=theta;continue;}
                double delta=theta-angles[i-1];
                while(delta>Math.PI)delta-=Math.PI*2;
                while(delta< -Math.PI)delta+=Math.PI*2;
                if(Math.Abs(delta)<.00001||Math.Abs(delta)>Math.PI*.6)return false;
                if(direction==0)direction=Math.Sign(delta);
                if(delta*direction<=0)return false;
                angles[i]=angles[i-1]+delta;
            }
            double sweep=Math.Abs(angles[count-1]-angles[0]);
            if(sweep<Math.PI*.22||sweep>Math.PI*2.02)return false;
            int segments=Math.Max(1,(int)Math.Ceiling(sweep/(Math.PI*.5)-.02));
            var handles=new List<int>{0};
            for(int segment=1;segment<segments;segment++)
            {
                double target=angles[0]+(angles[count-1]-angles[0])*segment/segments;
                int closest=handles.Last()+1;
                for(int i=closest+1;i<count-1;i++)
                    if(Math.Abs(angles[i]-target)<Math.Abs(angles[closest]-target))closest=i;
                if(closest>=count-1)return false;
                handles.Add(closest);
            }
            handles.Add(count-1);
            for(int part=1;part<handles.Count;part++)
            {
                int from=handles[part-1],to=handles[part];
                var start=rail[indices[first+from]];var end=rail[indices[first+to]];
                Vector3 numerator=Vector3.zero;float denominator=0;
                for(int i=from+1;i<to;i++)
                {
                    float t=(float)((angles[i]-angles[from])/(angles[to]-angles[from])),weight=4*t*(1-t);
                    numerator+=(rail[indices[first+i]].Position-Vector3.Lerp(start.Position,end.Position,t))*weight;
                    denominator+=weight*weight;
                }
                if(denominator<=0)continue;
                start.CurveSegment=true;start.CurveBend=numerator/denominator;
                for(int i=from+1;i<to;i++)
                {
                    var sample=rail[indices[first+i]];
                    float t=(float)((angles[i]-angles[from])/(angles[to]-angles[from]));
                    sample.CurveSample=true;sample.CurveSegment=false;sample.CurveT=t;
                    sample.CurveOffset=sample.Position-(Vector3.Lerp(start.Position,end.Position,t)+4*t*(1-t)*start.CurveBend);
                }
            }
            return true;
        }
    }
}
