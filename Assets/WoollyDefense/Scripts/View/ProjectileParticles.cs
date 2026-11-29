using System;
using System.Collections.Generic;
using UnityEngine;

namespace WoollyDefense.View
{
    // Live shots use battle positions. One system per texture draws all instances together.
    internal sealed class ProjectileParticles
    {
        sealed class Batch
        {
            public ParticleSystem System;
            public Material Material;
            public Vector2 Size;
            public ParticleSystem.Particle[] Buffer = new ParticleSystem.Particle[16];
            public int Count, Previous;
        }

        struct Pulse
        {
            public Batch Batch;
            public Vector2 Position, Velocity, From, To;
            public Color Color;
            public float Angle, Age, Duration;
        }

        readonly Transform parent;
        readonly Material template;
        readonly int order;
        readonly Dictionary<string, Batch> batches = new Dictionary<string, Batch>();
        readonly List<Pulse> pulses = new List<Pulse>();

        public ProjectileParticles(Transform parent, Material template, int order)
        {
            this.parent = parent;
            this.template = template;
            this.order = order;
        }

        Batch Get(string key)
        {
            if (batches.TryGetValue(key, out var batch)) return batch;
            var sprite = key == "White" ? SpriteLib.White : SpriteLib.Fx(key) ?? SpriteLib.Fx("Glow");
            var go = new GameObject("Projectile particles " + key);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSize3D = true;
            var emission = ps.emission;
            emission.enabled = false;
            ps.Pause(false);
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.maxParticleSize = 1f;
            renderer.sortingOrder = order + (key == "ShotWake" ? -1 : key == "White" ? 3 : 0);
            var mat = new Material(template) { mainTexture = sprite.texture };
            renderer.sharedMaterial = mat;
            batch = new Batch { System = ps, Material = mat, Size = sprite.rect.size / sprite.pixelsPerUnit };
            batches.Add(key, batch);
            return batch;
        }

        static void Add(Batch batch, Vector2 pos, Vector2 size, float angle, Color color)
        {
            if (batch.Count == batch.Buffer.Length)
            {
                Array.Resize(ref batch.Buffer, batch.Count * 2);
                var main = batch.System.main;
                main.maxParticles = Mathf.Max(main.maxParticles, batch.Buffer.Length);
            }
            batch.Buffer[batch.Count++] = new ParticleSystem.Particle
            {
                position = pos, startSize3D = new Vector3(size.x, size.y, 1f),
                rotation = -angle, startColor = color, startLifetime = 1f, remainingLifetime = 1f
            };
        }

        public void Draw(string key, Vector2 pos, Vector2 scale, float angle, Color color)
        {
            var batch = Get(key);
            Add(batch, pos, batch.Size * scale, angle, color);
        }

        public void Play(string key, Vector2 pos, float duration, float from, float to, Vector2 velocity,
            Color? tint = null, float angle = 0f, float delay = 0f)
        {
            var batch = Get(key);
            pulses.Add(new Pulse { Batch = batch, Position = pos, Velocity = velocity,
                From = batch.Size * from, To = batch.Size * to, Duration = duration,
                Color = tint ?? Color.white, Angle = angle, Age = -delay });
        }

        public void Beam(Vector2 a, Vector2 b, Color color, float duration, float width)
        {
            var delta = b - a;
            float length = delta.magnitude;
            if (length < 0.05f) return;
            pulses.Add(new Pulse { Batch = Get("White"), Position = (a + b) * 0.5f,
                From = new Vector2(length, width), To = new Vector2(length, width * 0.15f),
                Angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, Color = color, Duration = duration });
        }

        public void Flush(float dt)
        {
            for (int i = pulses.Count - 1; i >= 0; i--)
            {
                var pulse = pulses[i];
                if (pulse.Age >= pulse.Duration)
                {
                    pulses.RemoveAt(i);
                    continue;
                }
                if (pulse.Age >= 0f)
                {
                    float t = pulse.Age / pulse.Duration;
                    var color = pulse.Color;
                    color.a *= Mathf.Clamp01((1f - t) * 2.5f);
                    Add(pulse.Batch, pulse.Position + pulse.Velocity * pulse.Age,
                        Vector2.Lerp(pulse.From, pulse.To, t * (2f - t)), pulse.Angle, color);
                }
                pulse.Age += dt;
                pulses[i] = pulse;
            }
            foreach (var batch in batches.Values)
            {
                if (batch.Count != 0 || batch.Previous != 0)
                    batch.System.SetParticles(batch.Buffer, batch.Count);
                batch.Previous = batch.Count;
                batch.Count = 0;
            }
        }

        public void Dispose()
        {
            foreach (var batch in batches.Values) UnityEngine.Object.Destroy(batch.Material);
        }
    }
}
