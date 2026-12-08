using System;
using UnityEngine;

namespace GCEditor.Native
{
    // gcst.exe 0x6EDD81/0x6EFD73 initialize displacement and oscillation;
    // 0x6F11D0 returns the fixed anchor, guide origin and moving body.
    sealed class WindowsNoteMotion
    {
        readonly Chart.Event note;
        readonly float folded, frequency;
        public Vector3 Displacement { get; }
        public float AppearMilliseconds { get; }
        public int AppearFrame { get; }
        readonly Vector3 authoredDirection;
        readonly Vector3 guideDisplacement;
        readonly bool independentMovement;
        readonly double movementYaw,movementPitch;
        readonly bool alongSlide,freePlane;
        readonly Vector3 planeRight,planeUp;

        public WindowsNoteMotion(Chart.Event note):this(note,null) {}
        public WindowsNoteMotion(Chart.Event note,Note source)
        {
            this.note = note;
            float yaw = note.DirectionYaw * Mathf.Deg2Rad;
            float pitch = note.DirectionPitch * Mathf.Deg2Rad;
            authoredDirection = new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch),
                Mathf.Sin(pitch), -Mathf.Cos(yaw) * Mathf.Cos(pitch));
            guideDisplacement=authoredDirection*note.MotionDistance;
            independentMovement=source!=null&&(source.HasMovementDirection||source.MovementFreePlane);
            movementYaw=source?.MovementYaw??0;movementPitch=source?.MovementPitch??0;
            alongSlide=source?.MovementAlongSlideAngle??false;freePlane=source?.MovementFreePlane??false;
            planeRight=source?.MovementPlaneRight??Vector3.right;planeUp=source?.MovementPlaneUp??Vector3.up;
            if(independentMovement)
            {
                Displacement=ChartEditing.NoteMovementVector(source)*note.MotionDistance;
            }
            else Displacement=guideDisplacement;
            folded = note.MotionAmplitude > 1 ? 2 - note.MotionAmplitude : note.MotionAmplitude;
            frequency = Mathf.Asin(folded) + note.ParameterC * Mathf.PI;
            AppearMilliseconds = Mathf.Max(0, note.Milliseconds - note.AppearBeats * note.BeatMilliseconds);
            if (note.FutureNote) AppearMilliseconds = Math.Max(0, note.AuthoredAppearMilliseconds);
            AppearFrame = (int)(AppearMilliseconds * .06000000238418579f);
        }

        public void SampleDirectionGuide(Vector3 position, out Vector3 anchor, out Vector3 origin)
        {
            SampleAuthored(position, 1, guideDisplacement,out anchor, out origin, out _);
            // A stationary flick hold still has a direction for its arrows and input.
            if (note.Type == 10 && note.MotionDistance == 0)
                anchor = origin + authoredDirection;
        }
        internal bool MatchesMovement(Note source)
            =>independentMovement==(source.HasMovementDirection||source.MovementFreePlane)&&alongSlide==source.MovementAlongSlideAngle&&
                freePlane==source.MovementFreePlane&&planeRight==source.MovementPlaneRight&&planeUp==source.MovementPlaneUp&&
                (!independentMovement||movementYaw==source.MovementYaw&&movementPitch==source.MovementPitch);

        public bool HasAppeared(double time) => note.FutureNote ?
            time * 1000 >= AppearMilliseconds :
            (int)((float)(time * 1000) / (1000f / 60f)) >= AppearFrame;

        internal static bool InEditorWindow(Chart.Event note,int from,int to)
            =>note.Milliseconds<=to&&(note.Sustained?note.EndSeconds*1000:note.Milliseconds)>=from;

        internal bool AnchorInEditor(double time,bool authoring)
            // Hidden note types need an editing marker at their judgement point.
            // Their unused native motion fields must not displace that marker.
            =>note.HiddenType||time>=note.Seconds;

        internal bool VisibleInEditor(double time,bool predisplay)
            =>predisplay||time>=note.Seconds||HasAppeared(time);

        internal float EditorOpacity(double time)
            =>time>=(note.Sustained?note.EndSeconds:note.Seconds)?.3f:1;

        public float FadeIn(double time, float currentBeatMilliseconds)
        {
            float elapsed = (float)(time * 1000) - AppearMilliseconds;
            return Mathf.Clamp01(elapsed * (2f / currentBeatMilliseconds));
        }

        public float Progress(double time, float currentBeatMilliseconds)
        {
            if (note.DirectionFlagsA == 0 || note.Type == 10) return 1;
            MovementFrames(currentBeatMilliseconds,out int start,out int end);
            const float frameMilliseconds = 1000f / 60f;
            int span = end - start;
            if ((note.Type == 2 || note.Type == 11) && time * 1000 > note.Milliseconds && span > 0)
                return (span - ((float)(time * 1000) - note.Milliseconds) / frameMilliseconds) / span;
            // Authored bounds are native frames; render positions use the full audio clock.
            float frame = (float)(time * 60);
            if (frame <= start) return 0;
            return frame >= end ? 1 : (float)(frame - start) / span;
        }
        internal void MovementFrames(float currentBeatMilliseconds,out int start,out int end)
        {
            const float frameMilliseconds=1000f/60f;
            float inverse=1/frameMilliseconds;
            start=Math.Max(0,(int)(AppearFrame+note.MotionStartBeats*currentBeatMilliseconds*inverse));
            end=Math.Max(0,(int)(note.Milliseconds/frameMilliseconds-note.MotionEndBeats*currentBeatMilliseconds*inverse));
        }

        public void Sample(Vector3 position, float progress,
            out Vector3 anchor, out Vector3 origin, out Vector3 body)
        {
            if(note.DirectionFlagsA==0)
            {anchor=origin=body=position;return;}
            SampleAuthored(position,progress,Displacement,out anchor,out origin,out body);
        }

        void SampleAuthored(Vector3 position,float progress,Vector3 displacement,
            out Vector3 anchor,out Vector3 origin,out Vector3 body)
        {
            anchor = position + displacement;
            if (note.ParameterC > 0 && note.Type != 10)
            {
                anchor -= displacement * (1 - folded);
                // 0x714030 truncates degrees to eighth-degree table entries.
                float degrees = frequency * progress * 57.295780181884766f;
                int index = (int)(degrees * 8) % 2880;
                if (index < 0) index += 2880;
                float factor = Mathf.Abs(Mathf.Sin(index * (Mathf.PI / 1440)));
                origin = body = anchor - displacement * factor;
            }
            else
            {
                origin = position;
                body = anchor - displacement * progress;
            }
        }
        public Vector3 SampleForView(Vector3 trackPosition,float progress,bool anchored)
        {
            // Direction guide distance must not displace a stationary note body.
            if(anchored)return trackPosition;
            Sample(trackPosition,progress,out _,out _,out var body);
            return body;
        }
        internal Vector3 EditorPosition(Vector3 trackPosition,double time,float beat)
            =>AnchorInEditor(time,false)?trackPosition:
                SampleForView(trackPosition,Progress(time,beat),false);
    }
}
