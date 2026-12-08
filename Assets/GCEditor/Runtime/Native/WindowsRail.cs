using System;
using System.Collections.Generic;
using UnityEngine;

namespace GCEditor.Native
{
    // gcst.exe 0x700C40 width=-1 and 0x7041EB: advancing, vertex-colored line segments.
    sealed class WindowsRail : IDisposable
    {
        readonly Chart chart;
        readonly Vector3[] points;
        readonly bool trackIsSorted;
        readonly (int time, int bpm)[] tempos;
        readonly (int time, float ahead)[] keys;
        readonly int defaultAhead = 8;
        readonly Color32 past = Color.white, future = Color.white;
        readonly float duration, fadeTime;
        readonly Material material;
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<Color> colors = new List<Color>();
        readonly List<int> indices = new List<int>();
        readonly List<float> lineWidths = new List<float>();
        readonly List<Vector2> editorVisible = new List<Vector2>(),editorHidden = new List<Vector2>();
        readonly List<Vector3> section = new List<Vector3>();
        readonly List<float> weights = new List<float>();
        readonly List<Vector3> wideVertices = new List<Vector3>();
        readonly List<Color> wideColors = new List<Color>();
        readonly List<int> wideIndices = new List<int>();
        readonly List<Vector2> modGaps = new List<Vector2>();
        public Mesh Mesh { get; } = new Mesh { name = "Native ordinary rail" };

        public WindowsRail(Chart chart, Vector3[] points, GameObject root)
        {
            this.chart = chart;
            this.points = points;
            trackIsSorted = true;
            for (int i = 1; i < chart.Track.Length; i++)
            {
                if (chart.Track[i - 1].Milliseconds <= chart.Track[i].Milliseconds) continue;
                trackIsSorted = false;
                break;
            }
            tempos = StageColorBackground.ReadTempos(chart);
            duration = points.Length == 0 ? 0 : chart.Track[points.Length - 1].Milliseconds;
            fadeTime = duration;
            keys = Array.Empty<(int, float)>();
            var header = new StageReader(chart.Data);
            int start = header.Int(), end = header.Int(), next = header.Int();
            // Older synthetic fixtures omit the resource/style tail.
            if (end - start >= 25 && next - end >= 4)
            {
                var timing = new StageReader(chart.Data, start);
                duration = timing.Float() * 1000;
                timing.Float();
                fadeTime = timing.Float() * 1000;
                var style = new StageReader(chart.Data, end - 25);
                style.Float();
                defaultAhead = (int)style.Float();
                past = new Color32(style.Byte(), style.Byte(), style.Byte(), style.Byte());
                future = new Color32(style.Byte(), style.Byte(), style.Byte(), style.Byte());
                var reader = new StageReader(chart.Data, end);
                int count = reader.Count(8);
                if (end + 4L + count * 8L != next)
                    throw new System.IO.InvalidDataException("Invalid rail lookahead table.");
                keys = new (int, float)[count];
                for (int i = 0; i < count; i++) keys[i] = (reader.Int(), reader.Float());
            }
            material = new Material(Shader.Find("GrooveCoaster/Native Sprite"));
            material.SetTexture("_MainTex", Texture2D.whiteTexture);
            material.SetVector("_FrameUv", new Vector4(0, 0, 1, 1));
            Mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;Mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh = Mesh;
            var renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        internal void SampleStyle(float time, float beat, float pulse, out int start, out int end,
            out Color32 pastStart, out Color32 pastEnd, out Color32 futureStart, out Color32 futureEnd)
        {
            float ahead = defaultAhead;
            foreach (var key in keys)
            {
                if (key.time > (int)time) break;
                ahead = key.ahead;
            }
            float window = Single(beat * ahead);
            int center = (int)Single(Single(time / Math.Max(1, (int)beat)) * beat);
            start = (int)Math.Max(0, Single(center - Math.Max(beat, window)));
            end = (int)Math.Min(duration, Single(center + window));
            // Legacy submission names its colors in the opposite direction and
            // quantizes HSV; FUTURE uses the chart's RGB colors directly.
            Color32 first = StageColorBackground.ModulateHsv(past, 1, 1);
            Color32 second = StageColorBackground.ModulateHsv(future, 1, 1);
            float alpha = Single(Single(pulse * 153) + 102);
            pastEnd = second; pastEnd.a = (byte)(int)alpha;
            futureStart = first; futureStart.a = (byte)(int)alpha;
            futureEnd = first; futureEnd.a = (byte)(int)(alpha * .5f);
            pastStart = second;
            // Force the native SSE single-precision boundary before truncation.
            float delta = Single(((int)(alpha * .25f) - pastEnd.a) * .4f);
            pastStart.a = (byte)(int)(pastEnd.a + delta);
        }

        static float Single(float value) => BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(value));

        public void Update(double seconds, Camera camera = null, float thickness = 1,
            double? editorFrom=null,double editorTo=0,bool isolated=false,bool editor=false)
        {
            float time = (float)(seconds * 1000);
            int bpm = tempos.Length > 0 ? tempos[0].bpm : 120;
            foreach (var tempo in tempos)
            {
                if (tempo.time > (int)time) break;
                bpm = tempo.bpm;
            }
            float beat = 60000f / Math.Max(1, bpm);
            SampleStyle(time, beat, StageColorBackground.BeatPulse(tempos, seconds),
                out int start, out int end, out Color32 a, out Color32 b,
                out Color32 c, out Color32 d);
            vertices.Clear(); colors.Clear(); indices.Clear();lineWidths.Clear();
            if(editor)
            {
                float trackEnd=chart.Track.Length==0?0:chart.Track[chart.TrackInterpolationEnd].Milliseconds;
                bool faded=time>=fadeTime;
                if(faded)
                {
                    a.a=(byte)(int)(a.a*Mathf.Clamp01((time-fadeTime)*.01f));
                    start=0;end=a.a==0?0:(int)duration;
                }
                BuildEditorRanges(trackEnd,start,end,modGaps,editorVisible,editorHidden);
                float limitStart=isolated&&editorFrom.HasValue?Mathf.Clamp((float)editorFrom.Value,0,trackEnd):0;
                float limitEnd=isolated&&editorFrom.HasValue?Mathf.Clamp((float)editorTo,limitStart,trackEnd):trackEnd;
                Color32 hiddenColor=new Color32(166,166,166,178);
                foreach(var range in editorHidden)
                    AppendVisible(Mathf.Max(range.x,limitStart),Mathf.Min(range.y,limitEnd),hiddenColor,hiddenColor,true,3.5f);
                Color32 hiddenBody=future;
                hiddenBody.a=(byte)(int)(hiddenBody.a*.35f);
                foreach(var range in editorHidden)
                    AppendVisible(Mathf.Max(range.x,limitStart),Mathf.Min(range.y,limitEnd),hiddenBody,hiddenBody,true,1.5f);
                foreach(var range in editorVisible)
                {
                    float from=Mathf.Max(range.x,limitStart),to=Mathf.Min(range.y,limitEnd);
                    if(to<=from)continue;
                    if(faded){AppendVisible(from,to,a,a,true);continue;}
                    float middle=Mathf.Clamp(time,from,to);
                    AppendVisible(from,middle,Color.Lerp(a,b,Mathf.InverseLerp(start,time,from)),
                        Color.Lerp(a,b,Mathf.InverseLerp(start,time,middle)),true);
                    AppendVisible(middle,to,Color.Lerp(c,d,Mathf.InverseLerp(time,end,middle)),
                        Color.Lerp(c,d,Mathf.InverseLerp(time,end,to)),true);
                }
            }
            else if (time < fadeTime)
            {
                Append(start, time, a, b);
                Append(time, end, c, d);
            }
            else
            {
                a.a = (byte)(int)(a.a * Mathf.Clamp01((time - fadeTime) * .01f));
                Append(0, duration, a, a);
            }
            Mesh.Clear();
            if (camera && (editor || !Mathf.Approximately(thickness, 1)))
            {
                BuildWide(camera, Mathf.Clamp(thickness, .5f, 6));
                Mesh.SetVertices(wideVertices);
                Mesh.SetColors(wideColors);
                Mesh.SetIndices(wideIndices, MeshTopology.Triangles, 0);
            }
            else
            {
                Mesh.SetVertices(vertices);
                Mesh.SetColors(colors);
                Mesh.SetIndices(indices, MeshTopology.Lines, 0);
            }
        }

        internal static void BuildEditorRanges(float trackEnd,float visibleStart,float visibleEnd,
            IReadOnlyList<Vector2> gaps,List<Vector2> visible,List<Vector2> hidden)
        {
            visible.Clear();hidden.Clear();
            if(trackEnd<=0)return;
            float start=Mathf.Clamp(visibleStart,0,trackEnd),end=Mathf.Clamp(visibleEnd,start,trackEnd);
            if(start>0)hidden.Add(new Vector2(0,start));
            if(end<trackEnd)hidden.Add(new Vector2(end,trackEnd));
            foreach(var gap in gaps)
            {
                float from=Mathf.Clamp(gap.x,0,trackEnd),to=Mathf.Clamp(gap.y,0,trackEnd);
                if(to>from)hidden.Add(new Vector2(from,to));
            }
            hidden.Sort((a,b)=>a.x.CompareTo(b.x));
            int count=0;
            for(int i=0;i<hidden.Count;i++)
            {
                var range=hidden[i];
                if(count>0&&range.x<=hidden[count-1].y)
                    hidden[count-1]=new Vector2(hidden[count-1].x,Mathf.Max(hidden[count-1].y,range.y));
                else hidden[count++]=range;
            }
            if(count<hidden.Count)hidden.RemoveRange(count,hidden.Count-count);
            float cursor=0;
            foreach(var range in hidden)
            {
                if(range.x>cursor)visible.Add(new Vector2(cursor,range.x));
                cursor=range.y;
            }
            if(cursor<trackEnd)visible.Add(new Vector2(cursor,trackEnd));
        }

        void BuildWide(Camera camera, float pixels)
        {
            wideVertices.Clear(); wideColors.Clear(); wideIndices.Clear();
            for (int i = 0; i + 1 < indices.Count; i += 2)
            {
                int first = indices[i], last = indices[i + 1];
                Vector3 a = vertices[first], b = vertices[last];
                Vector3 sa = camera.WorldToScreenPoint(a), sb = camera.WorldToScreenPoint(b);
                float near = camera.nearClipPlane * 1.01f;
                if (sa.z < near && sb.z < near) continue;
                Color ca = colors[first], cb = colors[last];
                if (sa.z < near)
                {
                    float t = (near - sa.z) / (sb.z - sa.z);
                    a = Vector3.Lerp(a, b, t); ca = Color.Lerp(ca, cb, t);
                    sa = camera.WorldToScreenPoint(a);
                }
                if (sb.z < near)
                {
                    float t = (near - sb.z) / (sa.z - sb.z);
                    b = Vector3.Lerp(b, a, t); cb = Color.Lerp(cb, ca, t);
                    sb = camera.WorldToScreenPoint(b);
                }
                Rect viewport=camera.pixelRect;
                float margin=pixels*Mathf.Max(lineWidths[first],lineWidths[last])+2;
                if(Mathf.Max(sa.x,sb.x)<viewport.xMin-margin||Mathf.Min(sa.x,sb.x)>viewport.xMax+margin||
                    Mathf.Max(sa.y,sb.y)<viewport.yMin-margin||Mathf.Min(sa.y,sb.y)>viewport.yMax+margin)continue;
                Vector2 segment = (Vector2)(sb - sa);
                if (segment.sqrMagnitude < .000001f) continue;
                Vector2 side = new Vector2(-segment.y, segment.x).normalized * (pixels * lineWidths[first] * .5f);
                Vector3 aPlus = camera.ScreenToWorldPoint(sa + new Vector3(side.x, side.y, 0));
                Vector3 aMinus = camera.ScreenToWorldPoint(sa - new Vector3(side.x, side.y, 0));
                Vector3 bPlus = camera.ScreenToWorldPoint(sb + new Vector3(side.x, side.y, 0));
                Vector3 bMinus = camera.ScreenToWorldPoint(sb - new Vector3(side.x, side.y, 0));
                int start = wideVertices.Count;
                wideVertices.Add(aPlus); wideVertices.Add(aMinus);
                wideVertices.Add(bPlus); wideVertices.Add(bMinus);
                wideColors.Add(ca); wideColors.Add(ca); wideColors.Add(cb); wideColors.Add(cb);
                wideIndices.Add(start); wideIndices.Add(start + 1); wideIndices.Add(start + 2);
                wideIndices.Add(start + 2); wideIndices.Add(start + 1); wideIndices.Add(start + 3);
            }
        }

        void Append(float start, float end, Color32 from, Color32 to)
        {
            if (modGaps.Count == 0) { AppendVisible(start, end, from, to); return; }
            float cursor = start;
            int low = 0, high = modGaps.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (modGaps[middle].y < start) low = middle + 1;
                else high = middle;
            }
            for (int i = low; i < modGaps.Count && modGaps[i].x < end; i++)
            {
                var gap = modGaps[i];
                if (cursor < gap.x)
                    AppendVisible(cursor, Mathf.Min(end, gap.x),
                        Color.Lerp(from, to, Mathf.InverseLerp(start, end, cursor)),
                        Color.Lerp(from, to, Mathf.InverseLerp(start, end, Mathf.Min(end, gap.x))));
                cursor = Mathf.Max(cursor, gap.y);
                if (cursor >= end) return;
            }
            if (cursor < end)
                AppendVisible(cursor, end, Color.Lerp(from, to, Mathf.InverseLerp(start, end, cursor)), to);
        }

        void AppendVisible(float start, float end, Color32 from, Color32 to,bool continuous=false,float width=1)
        {
            BuildRange(chart.Track, points, start, end, section, weights, trackIsSorted,continuous?int.MaxValue:8192);
            int first = vertices.Count;
            for (int i = 0; i < section.Count; i++)
            {
                vertices.Add(section[i]);
                lineWidths.Add(width);
                // The native line submission interpolates float RGBA before packing on the GPU.
                colors.Add(Color.LerpUnclamped(from, to, weights[i]));
                if (i == 0) continue;
                indices.Add(first + i - 1); indices.Add(first + i);
            }
        }

        internal static void Build(Chart.TrackPoint[] track, Vector3[] points, float start, float end,
            List<Vector3> vertices, List<float> weights, bool trackIsSorted = false)
            =>BuildRange(track,points,start,end,vertices,weights,trackIsSorted,8192);

        static void BuildRange(Chart.TrackPoint[] track,Vector3[] points,float start,float end,
            List<Vector3> vertices,List<float> weights,bool trackIsSorted,int limit)
        {
            vertices.Clear(); weights.Clear();
            if (track.Length < 2 || end <= start || end <= track[0].Milliseconds) return;
            int terminalTime = track[track.Length - 1].Milliseconds;
            if (start > terminalTime && terminalTime == track[track.Length - 2].Milliseconds) return;
            int startTime = Math.Max(0, (int)start);
            int first = 0;
            if (trackIsSorted)
            {
                int last = track.Length - 2;
                while (first < last)
                {
                    int middle = first + (last - first + 1) / 2;
                    if (track[middle].Milliseconds <= startTime) first = middle;
                    else last = middle - 1;
                }
            }
            else
            {
                while (first < track.Length - 2 && track[first + 1].Milliseconds <= startTime)
                    first++;
            }
            int i = first;
            while (i < track.Length - 1 && end > track[i].Milliseconds && vertices.Count < limit)
            {
                float time = track[i].Milliseconds;
                Vector3 point = points[i];
                float weight = (time - start) / (end - start);
                if (start > time)
                {
                    float span = track[i + 1].Milliseconds - time;
                    point += (points[i + 1] - point) * ((start - time) / span);
                    weight = 0;
                }
                vertices.Add(point); weights.Add(weight);
                i++;
            }
            if (vertices.Count == limit) return;
            float finalTime = track[i].Milliseconds;
            float finalWeight = start > finalTime ? 0 : finalTime > end ? 1 :
                (finalTime - start) / (end - start);
            Vector3 final = points[i];
            if (finalTime > end)
            {
                float previousTime = track[i - 1].Milliseconds;
                final = points[i - 1] + (final - points[i - 1]) *
                    ((end - previousTime) / (finalTime - previousTime));
            }
            vertices.Add(final); weights.Add(finalWeight);
        }

        public void Dispose()
        {
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(Mesh);
                UnityEngine.Object.Destroy(material);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(Mesh);
                UnityEngine.Object.DestroyImmediate(material);
            }
        }
    }
}
