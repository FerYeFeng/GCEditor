using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace GCEditor.Native
{
    // Chart header +20, gcst.exe 0x6EC180/0x6EC3D0 and inline draw at 0x703AD7.
    sealed class WindowsStageParticles : IDisposable
    {
        internal struct CameraPose
        {
            public Vector3 Eye, Target, Up;
        }

        internal struct Key
        {
            public int Time, Kind, Mode, Program, Spacing;
            public Color Color;
            public Vector3 Velocity;
            public float Interval, Life;
        }

        internal sealed class Particle
        {
            public float Remaining = -1, Life;
            public int Program = -1;
            public Vector3 Initial, Position, Step;
            public Color Color;
            public WindowsProgramVisual Visual;
            public int VisualProgram = -1;
        }

        internal const float FrameMilliseconds = 1000f / 60f;
        readonly Key[] keys;
        readonly (int time, int bpm)[] tempos;
        readonly Func<double, Vector3> track;
        readonly Func<double, CameraPose> cameraPose;
        readonly WindowsEffectTables tables;
        readonly WindowsEffectCatalog catalog;
        readonly GameObject root = new GameObject("Original background particles");
        internal GameObject Root=>root;
        internal readonly Particle[] Particles = new Particle[64];
        uint randomState = 1;
        long tick;
        int selected = -1;
        float beat = 500;
        readonly Dictionary<int, Stack<WindowsProgramVisual>> spareVisuals =
            new Dictionary<int, Stack<WindowsProgramVisual>>();

        internal int CreatedVisuals { get; private set; }
        internal string Warning {get;private set;}

        internal int KeyCount => keys.Length;
        internal int Selected => selected;

        internal void Prepare(double endSeconds)
        {
            if (tables == null || catalog == null || keys.Length == 0) return;
            var peaks = new Dictionary<int, int>();
            // The planner runs the same emitter ticks without creating render objects.
            using (var planner = new WindowsStageParticles(keys, tempos,
                _ => Vector3.zero, _ => default))
            {
                long last = Math.Max(0, (long)Math.Floor(endSeconds * 60)) + 1;
                while (planner.tick < last)
                {
                    planner.AdvanceTick();
                    if (planner.selected < 0) continue;
                    int live = 0, program = keys[planner.selected].Program;
                    foreach (var particle in planner.Particles)
                        if (particle.Remaining >= 0 && particle.Program >= 0) live++;
                    if (live > 0 && (!peaks.TryGetValue(program, out int peak) || live > peak))
                        peaks[program] = live;
                }
            }
            foreach (var peak in peaks)
            {
                if(!tables.CanPreviewProgram(peak.Key,true))
                {Warning="粒子程序 "+peak.Key+" 暂不支持预览，数据保留。";continue;}
                var pool = Pool(peak.Key);
                while (pool.Count < peak.Value) pool.Push(CreateVisual(peak.Key));
            }
        }

        Stack<WindowsProgramVisual> Pool(int program)
        {
            if (!spareVisuals.TryGetValue(program, out var pool))
                spareVisuals.Add(program, pool = new Stack<WindowsProgramVisual>());
            return pool;
        }

        WindowsProgramVisual CreateVisual(int program)
        {
            var visual = new WindowsProgramVisual(tables, catalog, program, true, root.transform, 0, 0);
            visual.Root.SetActive(false);
            CreatedVisuals++;
            return visual;
        }

        void ReturnVisual(Particle particle)
        {
            if (particle.Visual == null) return;
            particle.Visual.Root.SetActive(false);
            Pool(particle.VisualProgram).Push(particle.Visual);
            particle.Visual = null;
            particle.VisualProgram = -1;
        }

        public WindowsStageParticles(Chart chart, Func<double, Vector3> track,
            Func<double, CameraPose> cameraPose, WindowsEffectTables tables,
            WindowsEffectCatalog catalog)
            : this(ReadKeys(chart), StageColorBackground.ReadTempos(chart), track, cameraPose, tables, catalog)
        {
        }

        internal WindowsStageParticles(Key[] keys, (int time, int bpm)[] tempos,
            Func<double, Vector3> track, Func<double, CameraPose> cameraPose,
            WindowsEffectTables tables = null, WindowsEffectCatalog catalog = null)
        {
            this.keys = keys;
            this.tempos = tempos;
            this.track = track;
            this.cameraPose = cameraPose;
            this.tables = tables;
            this.catalog = catalog;
            for (int i = 0; i < Particles.Length; i++) Particles[i] = new Particle();
        }

        internal static Key[] ReadKeys(Chart chart)
        {
            var header = new StageReader(chart.Data, 20);
            int start = header.Int(), end = header.Int();
            if (start == end) return Array.Empty<Key>();
            var reader = new StageReader(chart.Data, start);
            int count = reader.Count(44);
            if (start + 4L + count * 44L != end)
                throw new InvalidDataException("Invalid background particle timeline.");
            var result = new Key[count];
            for (int i = 0; i < count; i++)
            {
                var key = new Key { Time = reader.Int(), Kind = reader.Int(),
                    Mode = reader.Int(), Program = reader.Int() };
                key.Color = new Color32(reader.Byte(), reader.Byte(), reader.Byte(), reader.Byte());
                Vector3 velocity = reader.Vector();
                key.Velocity = new Vector3(velocity.x, velocity.y, -velocity.z);
                key.Interval = reader.Float();
                key.Life = reader.Float();
                // 0x6F2A48 converts the authored spacing into portrait pixels.
                key.Spacing = (int)(reader.Int() * 1.8f);
                if (i > 0 && key.Time < result[i - 1].Time)
                    throw new InvalidDataException("Unordered background particle keys.");
                result[i] = key;
            }
            return result;
        }

        internal static Vector3 Unproject(Vector2 pixel, CameraPose pose)
        {
            Vector3 forward = (pose.Target - pose.Eye).normalized;
            Vector3 right = Vector3.Cross(pose.Up, forward).normalized;
            Vector3 up = Vector3.Cross(forward, right);
            float extent = Vector3.Distance(pose.Eye, pose.Target) * Mathf.Tan(37.5f * Mathf.Deg2Rad);
            return pose.Target + right * ((pixel.x - 360) / 360 * .5625f * extent) +
                up * ((640 - pixel.y) / 640 * extent);
        }

        int Random()
        {
            randomState = unchecked(randomState * 0x343fd + 0x269ec3);
            return (int)((randomState >> 16) & 0x7fff);
        }

        internal static float Opacity(float remaining, float life, float beatMilliseconds)
        {
            if (beatMilliseconds <= 0) return 1;
            if (remaining < beatMilliseconds) return Mathf.Clamp01(remaining / beatMilliseconds);
            return remaining + beatMilliseconds >= life
                ? Mathf.Clamp01((life - remaining) / beatMilliseconds) : 1;
        }

        static float Single(float value) => BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(value));

        internal static int AnimationFrame(float life, float remaining)
            => (int)Single(Single(life - remaining) / FrameMilliseconds);

        internal void Step(float current, float delta, float beatMilliseconds)
        {
            beat = beatMilliseconds;
            foreach (var particle in Particles)
            {
                if (particle.Remaining < 0) continue;
                particle.Remaining -= delta;
                if (particle.Remaining < 0)
                {
                    particle.Program = -1;
                    ReturnVisual(particle);
                }
                else particle.Position += particle.Step;
            }
            if (keys.Length == 0 || current < keys[0].Time) return;
            selected = 0;
            while (selected + 1 < keys.Length && keys[selected + 1].Time <= (int)current) selected++;
            Key key = keys[selected];
            float interval = Single(key.Interval * beatMilliseconds);
            if (interval <= 0 || delta <= 0) return;
            float inverse = Single(1 / interval);
            float elapsed = Single(current - key.Time);
            if (Mathf.Floor(Single(elapsed * inverse)) ==
                Mathf.Floor(Single(Single(elapsed - delta) * inverse))) return;
            if (key.Mode < 1 || key.Mode > 3) return;
            float life = Single(key.Life * beatMilliseconds);
            if (life <= 0) return;
            float future = Single(current + Single(life * .5f));
            float previous = Mathf.Max(0, Single(future - delta));
            float distance = Vector3.Distance(track((int)previous / 1000.0),
                track((int)Single(previous + delta) / 1000.0));
            Vector3 step = key.Velocity * distance;
            Vector3 start = step * Single(Single(life * .5f) / delta);
            CameraPose pose = cameraPose((int)future / 1000.0);
            void Spawn(Vector2 pixel)
            {
                foreach (var particle in Particles)
                {
                    if (particle.Remaining >= 0) continue;
                    particle.Remaining = particle.Life = life;
                    particle.Program = key.Program;
                    particle.Initial = Unproject(pixel, pose);
                    particle.Position = particle.Initial - start;
                    particle.Step = step;
                    particle.Color = key.Color;
                    break;
                }
            }
            bool HasRoom()
            {
                foreach (var particle in Particles) if (particle.Remaining < 0) return true;
                return false;
            }
            if (key.Mode == 1)
            {
                if (HasRoom()) Spawn(new Vector2(Random() % 720, Random() % 1280));
            }
            else if (key.Mode == 2 && key.Spacing > 0)
            {
                int xMargin = key.Spacing - 360 % key.Spacing;
                int yMargin = key.Spacing - 640 % key.Spacing;
                for (int y = -yMargin; y <= 1280 + yMargin && HasRoom(); y += key.Spacing)
                    for (int x = -xMargin; x <= 720 + xMargin && HasRoom(); x += key.Spacing)
                        Spawn(new Vector2(x, y));
            }
            else if (key.Mode == 3)
            {
                for (int angle = 0; angle < 360 && HasRoom(); angle += 60)
                    Spawn(new Vector2(360 + Mathf.Cos(angle * Mathf.Deg2Rad) * key.Spacing,
                        640 + Mathf.Sin(angle * Mathf.Deg2Rad) * key.Spacing));
            }
        }

        void AdvanceTick()
        {
            tick++;
            float current = (float)(tick * (1000.0 / 60));
            float currentBeat = 500;
            foreach (var tempo in tempos)
            {
                if (tempo.time > current) break;
                if (tempo.bpm > 0) currentBeat = 60000f / tempo.bpm;
            }
            Step(current, FrameMilliseconds, currentBeat);
        }

        public void Update(Camera camera, double seconds)
        {
            if (keys.Length == 0) return;
            long target = Math.Max(0, (long)Math.Floor(seconds * 60));
            if (target < tick) Reset();
            // Keep native simulation ticks independent of render rate and catch up after seeks.
            while (tick < target)
                AdvanceTick();
            if (selected < 0 || tables == null || catalog == null) return;
            int program = keys[selected].Program;
            if(!tables.CanPreviewProgram(program,true))
            {
                Warning="粒子程序 "+program+" 暂不支持预览，数据保留。";
                foreach(var particle in Particles)ReturnVisual(particle);return;
            }
            float fraction = (float)Math.Max(0, seconds * 60 - tick);
            foreach (var particle in Particles)
            {
                if (particle.Remaining < 0 || particle.Program < 0)
                {
                    ReturnVisual(particle);
                    continue;
                }
                if (particle.Visual == null || particle.VisualProgram != program)
                {
                    ReturnVisual(particle);
                    var pool = Pool(program);
                    particle.Visual = pool.Count > 0 ? pool.Pop() : CreateVisual(program);
                    particle.VisualProgram = program;
                }
                var visual = particle.Visual;
                float remaining = particle.Remaining - fraction * FrameMilliseconds;
                visual.Root.SetActive(remaining >= 0);
                if (remaining < 0) continue;
                visual.Root.transform.SetPositionAndRotation(particle.Position + particle.Step * fraction,
                    camera.transform.rotation);
                float size = program == 36 ? .05f : .025f;
                visual.Root.transform.localScale = new Vector3(size, size, 1);
                Color color = particle.Color;
                color.a *= Opacity(remaining, particle.Life, beat);
                visual.Sample(AnimationFrame(particle.Life, remaining), color, particle.Step);
            }
        }

        void Reset()
        {
            tick = 0;
            selected = -1;
            randomState = 1;
            foreach (var particle in Particles)
            {
                particle.Remaining = -1;
                particle.Program = -1;
                ReturnVisual(particle);
            }
        }

        public void Dispose()
        {
            root.SetActive(false);
            foreach (var particle in Particles) particle.Visual?.Dispose();
            foreach (var pool in spareVisuals.Values)
                foreach (var visual in pool) visual.Dispose();
            spareVisuals.Clear();
            UnityEngine.Object.DestroyImmediate(root);
        }
    }
}
