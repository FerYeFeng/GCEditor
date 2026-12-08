using System;
using System.Linq;
using UnityEngine;
using GCEditor.Native;

namespace GCEditor
{
    // One-generation camera sampling and projection, shared with the game's authored format.
    sealed class NativeCamera
    {
        struct Key
        {
            public int Time;
            public byte Mode, Blend;
            public Vector3 Orbit, Offset, Target, Eye;
            public float Roll, Perspective;
        }
        readonly Key[] keys;
        readonly Func<double,Vector3> position;
        public NativeCamera(Chart chart,Func<double,Vector3> position)
            :this(chart.Data,ChartDocument.I(chart.Data,16),position) {}
        public NativeCamera(byte[] cameraTable,Func<double,Vector3> position)
            :this(cameraTable,0,position) {}
        NativeCamera(byte[] bytes,int offset,Func<double,Vector3> position)
        {
            this.position=position;
            var r=new StageReader(bytes,offset);
            keys=new Key[r.Count(59)];
            for(int i=0;i<keys.Length;i++)
            {
                keys[i]=new Key { Time=r.Int(),Mode=r.Byte(),Blend=r.Byte(),Orbit=r.Vector(),
                    Offset=r.Vector(),Perspective=r.Byte()!=0?1:0,Target=r.Vector(),Eye=r.Vector(),Roll=r.Float() };
            }
        }
        static Vector3 Unity(Vector3 p)=>new Vector3(p.x,p.y,-p.z);
        void Pose(Key k,double seconds,out Vector3 eye,out Vector3 target)
        {
            Vector3 anchor=position(seconds);
            Vector3 orbit=Unity(Quaternion.AngleAxis(k.Orbit.y,Vector3.up)*
                Quaternion.AngleAxis(-k.Orbit.z,Vector3.right)*(Vector3.forward*k.Orbit.x));
            target=anchor+Unity(k.Offset); eye=target+orbit;
            switch(k.Mode)
            {
                case 1:target=position(k.Time/1000.0)+Unity(k.Offset);eye=target+orbit;break;
                case 3:eye=position(k.Time/1000.0)+Unity(k.Offset)+orbit;break;
                case 4:target=Unity(k.Target);eye=Unity(k.Eye);break;
                case 5:eye=Unity(k.Eye);break;
                case 6:target=Unity(k.Target);eye=anchor+orbit;break;
            }
        }
        static Vector3 Up(Vector3 eye,Vector3 target,float roll)
        {
            Vector3 forward=(target-eye).normalized, reference=Vector3.up;
            if(Mathf.Abs(forward.x)+Mathf.Abs(Mathf.Abs(forward.y)-1)+Mathf.Abs(forward.z)<.001f)reference=Vector3.back;
            Vector3 right=-Vector3.Cross(forward,reference).normalized;
            return Quaternion.AngleAxis(-roll,forward)*Vector3.Cross(forward,right).normalized;
        }
        static Vector3 BlendUp(Vector3 a,Vector3 b,Vector3 forward,Vector3 upA,Vector3 upB,float blend)
        {
            if(Vector3.Dot(upA,upB)>=-.95f||Vector3.Dot(a,b)<=0)return Vector3.Lerp(upA,upB,blend).normalized;
            Vector3 transported=Quaternion.FromToRotation(a,b)*upA;
            float twist=Vector3.SignedAngle(transported,upB,b);
            return Quaternion.AngleAxis(twist*blend,forward)*(Quaternion.FromToRotation(a,forward)*upA);
        }
        public void Sample(double seconds,out Vector3 eye,out Vector3 target,out Vector3 up,out float perspective)
            =>SampleMs(seconds*1000,true,out eye,out target,out up,out perspective);
        void SampleMs(double ms,bool interpolate,out Vector3 eye,out Vector3 target,out Vector3 up,out float perspective)
        {
            if(keys.Length==0)
            { target=position(ms/1000);eye=target+new Vector3(0,0,-50);up=Vector3.up;perspective=1;return; }
            int index=0;
            while(index+1<keys.Length&&keys[index+1].Time<=ms)index++;
            Key k=keys[index];float roll=k.Roll;
            perspective=k.Perspective;
            if(interpolate&&ms>k.Time&&k.Blend!=0&&index+1<keys.Length)
            {
                Key next=keys[index+1];
                if(next.Time>k.Time)
                {
                    float t=Mathf.Clamp01((float)((ms-k.Time)/(next.Time-k.Time)));
                    if(k.Blend==1)
                    {
                        SampleMs(k.Time,true,out eye,out target,out _,out float a);
                        SampleMs(next.Time,true,out Vector3 eyeB,out Vector3 targetB,out _,out float b);
                        Vector3 upA=Up(eye,target,0),upB=Up(eyeB,targetB,0);
                        Vector3 forwardA=(target-eye).normalized,forwardB=(targetB-eyeB).normalized;
                        eye=Vector3.Lerp(eye,eyeB,t);target=Vector3.Lerp(target,targetB,t);
                        Vector3 forward=(target-eye).normalized;
                        up=Quaternion.AngleAxis(-Mathf.Lerp(k.Roll,next.Roll,t),forward)*
                            BlendUp(forwardA,forwardB,forward,upA,upB,t);
                        perspective=Mathf.Lerp(a,b,t);return;
                    }
                    if(k.Blend==2)
                    {
                        k.Orbit=Vector3.Lerp(k.Orbit,next.Orbit,t);k.Offset=Vector3.Lerp(k.Offset,next.Offset,t);
                        k.Eye=Vector3.Lerp(k.Eye,next.Eye,t);k.Target=Vector3.Lerp(k.Target,next.Target,t);
                    }
                    roll=Mathf.Lerp(roll,next.Roll,t);
                }
            }
            if(k.Mode==2&&index>1)
            { SampleMs(k.Time-1,false,out eye,out target,out up,out perspective);return; }
            Pose(k,ms/1000,out eye,out target);up=Up(eye,target,roll);
        }
        public void Apply(Camera camera,double seconds,float aspect)
        {
            Sample(seconds,out Vector3 eye,out Vector3 target,out Vector3 up,out float perspective);
            Vector3 forward=target-eye;
            if(!Finite(eye)||!Finite(target)||forward.sqrMagnitude<.001f)
            { target=position(seconds);eye=target+Vector3.back*50;forward=target-eye;up=Vector3.up; }
            up=Vector3.ProjectOnPlane(up,forward);
            if(!Finite(up)||up.sqrMagnitude<.000001f)up=Vector3.ProjectOnPlane(Vector3.up,forward);
            if(up.sqrMagnitude<.000001f)up=Vector3.ProjectOnPlane(Vector3.forward,forward);
            camera.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(forward,up));
            ApplyProjection(camera,forward.magnitude,perspective,aspect);
        }
        internal static void ApplyProjection(Camera camera,float distance,float perspective,float aspect)
        {
            camera.aspect=aspect;camera.nearClipPlane=1;camera.farClipPlane=3000;
            camera.fieldOfView=75;camera.orthographic=perspective<=0;
            float expansion=Mathf.Max(1,(9f/16)/Mathf.Max(.001f,aspect));
            float size=Mathf.Max(.001f,distance*Mathf.Tan(37.5f*Mathf.Deg2Rad))*expansion;
            camera.orthographicSize=size;
            var ortho=Matrix4x4.Ortho(-size*aspect,size*aspect,-size,size,1,3000);
            int angle=(int)(75*(65536f/360)+.5f);
            float fov=angle/2*2*(360f/65536);
            fov=2*Mathf.Atan(Mathf.Tan(fov*Mathf.Deg2Rad*.5f)*expansion)*Mathf.Rad2Deg;
            var projected=Matrix4x4.Perspective(fov,aspect,1,3000);
            float weight=Mathf.Clamp01(perspective);weight=weight*weight*weight;
            for(int i=0;i<16;i++)ortho[i]=Mathf.Lerp(ortho[i],projected[i],weight);
            camera.projectionMatrix=ortho;
        }
        static bool Finite(Vector3 p)=>!float.IsNaN(p.x)&&!float.IsInfinity(p.x)&&
            !float.IsNaN(p.y)&&!float.IsInfinity(p.y)&&!float.IsNaN(p.z)&&!float.IsInfinity(p.z);
    }
}
