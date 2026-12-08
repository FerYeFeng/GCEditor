using System;
using GCEditor.SceneUI;
using UnityEngine;

namespace GCEditor
{
    internal static class MovementPlaneGeometry
    {
        internal static Vector3 Rotate(Vector3 value,Vector3 axis,float degrees)
        {
            axis=axis.normalized;
            if(axis.sqrMagnitude<.000001f)return value;
            double radians=degrees*Math.PI/180;
            float c=(float)Math.Cos(radians),s=(float)Math.Sin(radians);
            return value*c+Vector3.Cross(axis,value)*s+axis*Vector3.Dot(axis,value)*(1-c);
        }
        internal static void RailBasis(Vector3 radial,Vector3 preferredNormal,out Vector3 right,out Vector3 up)
        {
            right=radial.normalized;
            var normal=preferredNormal-right*Vector3.Dot(right,preferredNormal);
            if(normal.sqrMagnitude<.000001f)
                normal=Vector3.Cross(right,Math.Abs(right.y)<.9f?Vector3.up:Vector3.right);
            up=Vector3.Cross(normal.normalized,right).normalized;
        }
        internal static bool RayCircle(Ray ray,Vector3 center,Vector3 normal,float radius,out Vector3 point)
        {
            point=center;
            float denominator=Vector3.Dot(normal,ray.direction);
            if(Math.Abs(denominator)<.00001f||radius<=0)return false;
            float t=Vector3.Dot(normal,center-ray.origin)/denominator;
            if(t<0)return false;
            var radial=ray.origin+ray.direction*t-center;
            if(radial.sqrMagnitude<.000001f)return false;
            point=center+radial.normalized*radius;
            return true;
        }
    }

    public sealed partial class GCEditorScene
    {
        readonly Vector2[] movementPlanePolygon=new Vector2[66];
        Vector3 RailPlaneNormal=>doc.RailMovementPlane?
            Vector3.Cross(doc.RailMovementPlaneRight,doc.RailMovementPlaneUp).normalized:Vector3.forward;

        void DrawMovementPlaneSettings(bool rail)
        {
            using(new UiDraw.DisabledScope(chartScene?.Camera==null))
                if(GUILayout.Button("按当前视角设置平面"))
                    Change(()=>{
                        if(rail)
                        {
                            doc.RailMovementPlane=true;
                            doc.RailMovementPlaneRight=chartScene.Camera.transform.right;
                            doc.RailMovementPlaneUp=chartScene.Camera.transform.up;
                        }
                        else SetNoteFreeMovementPlane(ChosenNotes(),true);
                    },preserveTransport:true);
        }
        void DrawNoteMovementPlane(Rect canvas)
        {
            if(Event.current.type!=EventType.Repaint||!visibleGizmos||ViewportMode!=0||selected.Count==0)return;
            var notes=ChosenNotes();
            if(notes.Count==0||!notes[0].MovementFreePlane)return;
            var note=notes[0];
            GUI.BeginClip(canvas);
            DrawPlaneDisc(canvas,chartScene.NotePosition(note),note.MovementPlaneRight,
                note.MovementPlaneUp,3.5f*chartScene.NoteScale);
            GUI.EndClip();
        }
        void DrawPlaneDisc(Rect canvas,Vector3 center,Vector3 right,Vector3 up,float radius)
        {
            if(Event.current.type!=EventType.Repaint||radius<=0)return;
            const int segments=64;
            // Clip before projection so crossing the camera does not fill the entire viewport.
            var camera=chartScene.Camera;
            Vector3 forward=camera.transform.forward,eye=camera.transform.position;
            float near=camera.nearClipPlane+.001f;
            var polygon=movementPlanePolygon;
            int count=0;
            Vector3 previous=center+(right*Mathf.Cos((segments-1)*Mathf.PI*2/segments)+
                up*Mathf.Sin((segments-1)*Mathf.PI*2/segments))*radius;
            float previousDepth=Vector3.Dot(previous-eye,forward);
            for(int i=0;i<segments;i++)
            {
                float angle=i*Mathf.PI*2/segments;
                Vector3 point=center+(right*Mathf.Cos(angle)+up*Mathf.Sin(angle))*radius;
                float depth=Vector3.Dot(point-eye,forward);
                if((depth>=near)!=(previousDepth>=near))
                {
                    var edge=previous+(point-previous)*((near-previousDepth)/(depth-previousDepth));
                    polygon[count++]=(Vector2)chartScene.Project(edge,canvas)-canvas.position;
                }
                if(depth>=near)polygon[count++]=(Vector2)chartScene.Project(point,canvas)-canvas.position;
                previous=point;previousDepth=depth;
            }
            OverlayDraw.DrawSolidPolygon(polygon,count,new Color(.25f,.75f,.95f,.25f),canvas);
        }
    }
}
