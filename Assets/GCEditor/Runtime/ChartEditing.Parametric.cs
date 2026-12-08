using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace GCEditor
{
    // Authoring parameters only; the game receives ordinary 16-byte position/time records.
    public sealed class RailCurveSettings
    {
        public string Function="sine";
        public double Amplitude=10,Cycles=1,PhaseDegrees,SecondaryAmplitude=3,Harmonic=2,PlaneDegrees;
        public double Shape=2;
        public int Segments=128;
        public bool Uniform=true;
        public Vector3 PlaneUp=Vector3.up,Control1=new Vector3(0,10,0),Control2=new Vector3(0,-10,0);
    }
    public static partial class ChartEditing
    {
        public static readonly string[] CurveFunctions={"bezier","sine","cosine","wave","helix","catenary","power"};
        public static List<Vector3> SampleRailFunction(Vector3 start,Vector3 end,RailCurveSettings settings)
        {
            if(!CurveFunctions.Contains(settings.Function))throw new ArgumentException("未知曲线类型。");
            foreach(double number in new[]{settings.Amplitude,settings.Cycles,settings.PhaseDegrees,
                settings.SecondaryAmplitude,settings.Harmonic,settings.PlaneDegrees,settings.Shape})
                if(double.IsNaN(number)||double.IsInfinity(number))throw new ArgumentException("曲线参数必须为有限数值。");
            if(settings.Segments<8||settings.Segments>2048||Math.Abs(settings.Cycles)>64||
                settings.Harmonic<1||settings.Harmonic>16||settings.Shape<.1||settings.Shape>8||
                Math.Abs(settings.Amplitude)>100000||Math.Abs(settings.SecondaryAmplitude)>100000)
                throw new ArgumentException("曲线参数超出范围；采样8～2048段，周期-64～64，形状0.1～8。");
            Vector3 chord=end-start;
            if(chord.sqrMagnitude<1e-10f)throw new ArgumentException("此曲线需要两个不同端点；闭合路径请使用整圆。");
            Vector3 axis=chord.normalized,up=settings.PlaneUp-axis*Vector3.Dot(settings.PlaneUp,axis);
            if(up.sqrMagnitude<1e-10f)
            {var fallback=Math.Abs(axis.y)<.9f?Vector3.up:Vector3.right;up=fallback-axis*Vector3.Dot(fallback,axis);}
            up.Normalize();Vector3 side=Vector3.Cross(axis,up).normalized;
            float angle=(float)(settings.PlaneDegrees*Math.PI/180);
            up=up*Mathf.Cos(angle)+side*Mathf.Sin(angle);side=Vector3.Cross(axis,up).normalized;
            double phase=settings.PhaseDegrees*Math.PI/180;
            Func<double,Vector3> offset=t=>{
                double a=settings.Cycles*Math.PI*2*t+phase;
                switch(settings.Function)
                {
                    case "sine":return up*(float)(settings.Amplitude*Math.Sin(a));
                    case "cosine":return up*(float)(settings.Amplitude*Math.Cos(a));
                    case "wave":return up*(float)(settings.Amplitude*Math.Sin(a)+
                        settings.SecondaryAmplitude*Math.Sin(settings.Harmonic*a));
                    case "helix":return up*(float)(settings.Amplitude*Math.Cos(a))+
                        side*(float)(settings.SecondaryAmplitude*Math.Sin(a));
                    case "catenary":return up*(float)(settings.Amplitude*
                        (Math.Cosh(settings.Shape*(2*t-1))-1)/(Math.Cosh(settings.Shape)-1));
                    case "power":return up*(float)(settings.Amplitude*Math.Pow(t,settings.Shape));
                    default:return Vector3.zero;
                }
            };
            Vector3 first=offset(0),last=offset(1);
            var result=new List<Vector3>(settings.Segments+1);
            for(int i=0;i<=settings.Segments;i++)
            {
                float t=(float)i/settings.Segments,s=1-t;
                Vector3 point=settings.Function=="bezier"?
                    s*s*s*start+3*s*s*t*(start+chord/3+settings.Control1)+
                    3*s*t*t*(end-chord/3+settings.Control2)+t*t*t*end:
                    Vector3.Lerp(start,end,t)+offset(t)-Vector3.Lerp(first,last,t);
                if(float.IsNaN(point.sqrMagnitude)||float.IsInfinity(point.sqrMagnitude))
                    throw new ArgumentException("曲线位置超出有效范围。");
                result.Add(i==0?start:i==settings.Segments?end:point);
            }
            return result;
        }
        public static void ParametricRail(ChartDocument doc,int first,int last,RailCurveSettings settings)
        {
            if(!SpeedRange(doc.Rail,first,last))throw new ArgumentException("请选择时间递增的轨迹区段。");
            var a=doc.Rail[first];var b=doc.Rail[last];
            var positions=SampleRailFunction(a.Position,b.Position,settings);
            var distances=new double[positions.Count];
            for(int i=1;i<positions.Count;i++)distances[i]=distances[i-1]+Vector3.Distance(positions[i-1],positions[i]);
            double length=distances.Last(),from=a.Time,to=b.Time;
            if(length<1e-6)throw new ArgumentException("曲线没有有效长度。");
            var samples=new List<RailPoint>();double previous=double.NegativeInfinity;
            for(int i=0;i<positions.Count;i++)
            {
                double fraction=settings.Uniform?distances[i]/length:(double)i/settings.Segments;
                double time=i==0?from:i==settings.Segments?to:Math.Round(from+(to-from)*fraction);
                if(time<=previous)throw new ArgumentException("采样间隔不足一毫秒，请减少分段或延长时间。");
                var point=i==0?a:i==settings.Segments?b:new RailPoint();
                samples.Add(point);previous=time;
            }
            // Validation above completes before changing endpoints or replacing the interval.
            for(int i=0;i<samples.Count;i++)
            {
                double fraction=settings.Uniform?distances[i]/length:(double)i/settings.Segments;
                samples[i].Position=positions[i];samples[i].Time=i==0?from:i==settings.Segments?to:Math.Round(from+(to-from)*fraction);
                if(i<settings.Segments)
                {samples[i].CurveSegment=samples[i].CurveSample=samples[i].CurveRecovered=samples[i].SpeedSample=false;
                    samples[i].CurveOffset=Vector3.zero;samples[i].EditorKey=i==0;}
            }
            for(int i=last;i>=first;i--)doc.Rail.RemoveAt(i);
            doc.Rail.InsertRange(first,samples);
            RecoverRailRun(doc.Rail,Enumerable.Range(first,samples.Count).ToArray(),0,samples.Count-1);
        }
    }
}
