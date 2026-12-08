using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace GCEditor
{
    [Serializable]
    public sealed class SkyFrame
    {
        public string Id=Guid.NewGuid().ToString("N"),Panorama="";
        public int Time,Layout,Bands=64;
        public bool Enabled,Interpolate=true,Spectrum;
        public float Rotation,Exposure=1,Gain=8,Height=.35f,Radius=.45f,Width=.85f;
        public float Red=1,Green=1,Blue=1,Alpha=1;
        public float SpectrumRed=.2f,SpectrumGreen=.9f,SpectrumBlue=.8f,SpectrumAlpha=.7f;
        public float HighRed=1,HighGreen=.4f,HighBlue=.6f;
        public SkyFrame Clone()
        {
            var next=Copy();next.Id=Guid.NewGuid().ToString("N");return next;
        }
        public SkyFrame Copy()=>(SkyFrame)MemberwiseClone();
    }

    [Serializable]
    public sealed class SkyEnvironment
    {
        public List<SkyFrame> Frames=new List<SkyFrame>();
        public SkyFrame Sample(double milliseconds)
        {
            SkyFrame first=null,next=null;
            foreach(var frame in Frames)
            {
                if(frame.Time<=milliseconds)
                {if(first==null||frame.Time>=first.Time)first=frame;}
                else if(next==null||frame.Time<next.Time)next=frame;
            }
            if(first==null)return new SkyFrame();
            var result=first.Copy();
            if(next==null||!first.Interpolate)return result;
            float t=(float)Math.Max(0,Math.Min(1,(milliseconds-first.Time)/Math.Max(1,next.Time-first.Time)));
            Func<float,float,float> blend=(a,b)=>a+(b-a)*t;
            float angle=(next.Rotation-first.Rotation)%360;
            if(angle>180)angle-=360;if(angle<-180)angle+=360;
            result.Rotation=first.Rotation+angle*t;
            result.Exposure=blend(first.Exposure,next.Exposure);
            result.Gain=blend(first.Gain,next.Gain);result.Height=blend(first.Height,next.Height);
            result.Radius=blend(first.Radius,next.Radius);result.Width=blend(first.Width,next.Width);
            result.Red=blend(first.Red,next.Red);result.Green=blend(first.Green,next.Green);
            result.Blue=blend(first.Blue,next.Blue);result.Alpha=blend(first.Alpha,next.Alpha);
            result.SpectrumRed=blend(first.SpectrumRed,next.SpectrumRed);
            result.SpectrumGreen=blend(first.SpectrumGreen,next.SpectrumGreen);
            result.SpectrumBlue=blend(first.SpectrumBlue,next.SpectrumBlue);
            result.SpectrumAlpha=blend(first.SpectrumAlpha,next.SpectrumAlpha);
            result.HighRed=blend(first.HighRed,next.HighRed);result.HighGreen=blend(first.HighGreen,next.HighGreen);
            result.HighBlue=blend(first.HighBlue,next.HighBlue);
            return result;
        }
        public string Snapshot()=>JsonConvert.SerializeObject(this);
    }
}
