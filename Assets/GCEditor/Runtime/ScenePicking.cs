using System;
using System.Collections.Generic;
using UnityEngine;

namespace GCEditor
{
    static class ScenePicking
    {
        internal sealed class MeshGeometry
        {
            internal Vector3[] Vertices;
            internal int[] Triangles;
            internal (Vector3 a,Vector3 b)[] Segments;
        }
        internal static MeshGeometry MeshData(Vector3[] vertices,int[] triangles,Vector4[] wire,int[] lines)
        {
            var faces=new List<int>();
            var segments=new List<(Vector3 a,Vector3 b)>();
            var seen=new HashSet<(Vector3,Vector3)>();
            void AddLine(Vector3 a,Vector3 b)
            {
                if(a.Equals(b)||seen.Contains((b,a))||!seen.Add((a,b)))return;
                segments.Add((a,b));
            }
            for(int i=0;i+2<triangles.Length;i+=3)
            {
                int a=triangles[i],b=triangles[i+1],c=triangles[i+2];
                if(wire.Length==vertices.Length&&Math.Abs(wire[a].w)>=1.5f&&
                    Math.Abs(wire[b].w)>=1.5f&&Math.Abs(wire[c].w)>=1.5f)
                    AddLine(vertices[a],new Vector3(wire[a].x,wire[a].y,wire[a].z));
                else {faces.Add(a);faces.Add(b);faces.Add(c);}
            }
            for(int i=0;i+1<lines.Length;i+=2)AddLine(vertices[lines[i]],vertices[lines[i+1]]);
            return new MeshGeometry{Vertices=vertices,Triangles=faces.ToArray(),Segments=segments.ToArray()};
        }
        internal static bool ScreenSegment(Vector2 mouse,Vector3 a,Vector3 b,float radius,bool perspective,out float along)
        {
            Vector2 delta=(Vector2)(b-a);
            float screen=delta.sqrMagnitude<.000001f?0:Mathf.Clamp01(Vector2.Dot(mouse-(Vector2)a,delta)/delta.sqrMagnitude);
            along=perspective?screen*a.z/Math.Max(.000001f,(1-screen)*b.z+screen*a.z):screen;
            return a.z>0&&b.z>0&&(mouse-((Vector2)a+delta*screen)).sqrMagnitude<=radius*radius;
        }
        internal static int HierarchyStep(int row,int count,int direction)
            =>count==0?-1:row<0?(direction<0?count-1:0):Mathf.Clamp(row+direction,0,count-1);
        internal static bool LocalGizmoAxes(int tool,bool local)=>tool==2||local;
        internal static Vector3 GizmoAxis(int index,bool local,Matrix4x4 parent,Quaternion rotation)
        {
            Vector3 axis=index==0?Vector3.right:index==1?Vector3.up:Vector3.forward;
            if(!local)return index==2?Vector3.back:axis;
            // Exclude the object's scale so zero and negative scales cannot reverse or hide a handle.
            return parent.MultiplyVector(rotation*axis).normalized;
        }
        internal static void RevealAncestors(IList<int> parents,int index,HashSet<int> collapsed)
        {
            var visited=new HashSet<int>();
            while(index>=0&&index<parents.Count&&visited.Add(index))
            {
                index=parents[index];
                if(index>=0&&index<parents.Count)collapsed.Remove(index);
            }
        }
        internal static float RevealScroll(float current,float top,float rowHeight,float viewportHeight,float contentHeight)
        {
            if(top<current)current=top;
            else if(top+rowHeight>current+viewportHeight)current=top+rowHeight-viewportHeight;
            return Mathf.Clamp(current,0,Mathf.Max(0,contentHeight-viewportHeight));
        }
        internal static float FrameDistance(Vector3 size,float aspect)
        {
            double halfAngle=Math.Min(Math.PI/6,Math.Atan(Math.Tan(Math.PI/6)*Math.Max(.01f,aspect)));
            return Math.Max(5,(float)(size.magnitude*.5/Math.Sin(halfAngle)*1.15));
        }
        internal static bool Triangle(Vector3 origin,Vector3 direction,Vector3 a,Vector3 b,Vector3 c,out float distance)
        {
            distance=0;
            Vector3 e1=b-a,e2=c-a,h=Vector3.Cross(direction,e2);
            float determinant=Vector3.Dot(e1,h);
            if(Math.Abs(determinant)<1e-8f)return false;
            float inverse=1/determinant;
            Vector3 s=origin-a;
            float u=inverse*Vector3.Dot(s,h);
            if(u<0||u>1)return false;
            Vector3 q=Vector3.Cross(s,e1);
            float v=inverse*Vector3.Dot(direction,q);
            if(v<0||u+v>1)return false;
            distance=inverse*Vector3.Dot(e2,q);
            return distance>=0;
        }
    }
}
