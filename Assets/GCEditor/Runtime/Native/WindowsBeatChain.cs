using System;
using System.Collections.Generic;
using UnityEngine;

namespace GCEditor.Native
{
    // 0x6F4C56 binds program 3/body texture to each 0.55-unit path sample.
    sealed class WindowsBeatChain : IDisposable
    {
        internal sealed class VisualPool : IDisposable
        {
            readonly WindowsEffectTables tables;
            readonly WindowsEffectCatalog skin;
            readonly Transform parent;
            readonly Dictionary<int, Stack<WindowsProgramVisual>> free =
                new Dictionary<int, Stack<WindowsProgramVisual>>();
            readonly Dictionary<int, List<(double time, int change)>> plans =
                new Dictionary<int, List<(double, int)>>();
            public VisualPool(WindowsEffectTables tables, WindowsEffectCatalog skin, Transform parent)
            { this.tables = tables; this.skin = skin; this.parent = parent; }

            internal void Plan(int offset, double appear, List<WindowsSustainPath.Sample> samples)
            {
                if (!plans.TryGetValue(offset, out var edges))
                    plans.Add(offset, edges = new List<(double, int)>());
                foreach (var sample in samples)
                {
                    edges.Add((appear, 1));
                    edges.Add((Math.Max(appear, sample.Time) + 34, -1));
                }
            }

            internal void Prepare()
            {
                foreach (var plan in plans)
                {
                    plan.Value.Sort((a, b) => a.time != b.time ? a.time.CompareTo(b.time) :
                        b.change.CompareTo(a.change));
                    int count = 0, maximum = 0;
                    foreach (var edge in plan.Value) maximum = Math.Max(maximum, count += edge.change);
                    var stack = Stack(plan.Key);
                    while (stack.Count < maximum) stack.Push(Create(plan.Key));
                }
                plans.Clear();
            }

            Stack<WindowsProgramVisual> Stack(int offset)
            {
                if (!free.TryGetValue(offset, out var stack))
                    free.Add(offset, stack = new Stack<WindowsProgramVisual>());
                return stack;
            }

            WindowsProgramVisual Create(int offset)
            {
                var visual = new WindowsProgramVisual(tables, skin, 3, false, parent, offset, 9);
                visual.UseBlackTransparency();
                visual.UseNoteContrast();visual.UseDepthAlways();
                visual.Root.SetActive(false);
                return visual;
            }

            internal WindowsProgramVisual Rent(int offset)
            {
                var stack = Stack(offset);
                return stack.Count > 0 ? stack.Pop() : Create(offset);
            }

            internal void Return(int offset, WindowsProgramVisual visual)
            {
                visual.Root.SetActive(false);
                Stack(offset).Push(visual);
            }

            public void Dispose()
            {
                foreach (var stack in free.Values)
                    foreach (var visual in stack) visual.Dispose();
                free.Clear();
                plans.Clear();
            }
        }

        readonly List<WindowsSustainPath.Sample> samples = new List<WindowsSustainPath.Sample>();
        WindowsProgramVisual[] instances=Array.Empty<WindowsProgramVisual>();
        readonly WindowsEffectTables tables;
        readonly WindowsEffectCatalog skin;
        readonly Transform parent;
        readonly int textureOffset, duration;
        int liveCount;
        readonly VisualPool pool;
        readonly bool ownsPool;

        public WindowsBeatChain(Chart.TrackPoint[] track, Vector3[] positions, Chart.Event note,
            WindowsEffectTables tables, WindowsEffectCatalog skin, Transform parent, VisualPool pool = null)
        {
            this.tables = tables;
            this.skin = skin;
            this.parent = parent;
            textureOffset = note.BodyTexture - 1;
            duration = tables.ReadProgram(3, false).DurationFrames;
            this.pool = pool ?? new VisualPool(tables, skin, parent);
            ownsPool = pool == null;
            Refresh(track,positions,note);
            if (!ownsPool)
                pool.Plan(textureOffset, (new WindowsNoteMotion(note).AppearFrame - 1) * (1000.0 / 60), samples);
        }

        public void Refresh(Chart.TrackPoint[] track,Vector3[] positions,Chart.Event note)
        {
            WindowsSustainPath.Resample(track,positions,(float)(note.Seconds*1000),
                (float)(note.EndSeconds*1000),.55f,samples);
            for(int i=samples.Count;i<instances.Length;i++)
            {
                if(instances[i]==null)continue;
                pool.Return(textureOffset,instances[i]);liveCount--;
            }
            if(instances.Length!=samples.Count)Array.Resize(ref instances,samples.Count);
        }

        public void Update(Camera camera, double seconds, float phase, Color32 color, bool visible, float size = 1,
            double end=double.PositiveInfinity)
        {
            if (!visible && liveCount == 0) return;
            for (int i = 0; i < samples.Count; i++)
            {
                bool show = visible && samples[i].Time >= seconds * 1000&&samples[i].Time<=end*1000;
                var instance = instances[i];
                if (!show)
                {
                    if (instance == null) continue;
                    if (samples[i].Time < seconds * 1000)
                    {
                        pool.Return(textureOffset, instance);
                        instances[i] = null;
                        liveCount--;
                    }
                    else instance.Root.SetActive(false);
                    continue;
                }
                if (instance == null)
                {
                    instances[i] = instance = pool.Rent(textureOffset);
                    liveCount++;
                }
                instance.Root.SetActive(true);
                instance.Root.transform.SetPositionAndRotation(samples[i].Position, camera.transform.rotation);
                instance.Root.transform.localScale = new Vector3(.025f * size, .025f * size, 1);
                // 0x6FE343..0x6FE36D: phase frame + two frames per spatial sample.
                instance.Sample(Frame(duration, phase, i), color);
            }
        }

        internal static int Frame(int duration, float phase, int index) => (int)(duration * phase) + index * 2;

        public void Dispose()
        {
            for (int i = 0; i < instances.Length; i++)
            {
                if (instances[i] == null) continue;
                pool.Return(textureOffset, instances[i]);
                instances[i] = null;
            }
            liveCount = 0;
            if (ownsPool) pool.Dispose();
        }
    }
}
