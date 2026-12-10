using UnityEngine;

namespace WoollyDefense.View
{
    internal sealed class BattleParticles
    {
        internal enum Shape { Spark, Shard, Mote }

        readonly ParticleSystem[] systems = new ParticleSystem[3];
        readonly Material[] materials = new Material[3];
        readonly System.Random random = new System.Random(713);

        public BattleParticles(Transform parent, Material spriteMaterial, int order)
        {
            Create(Shape.Spark, "ShotWake", 80, 0.65f);
            Create(Shape.Shard, "PJ_FrostShard", 48, 1.15f);
            Create(Shape.Mote, "Glow", 64, 0f);

            void Create(Shape shape, string textureKey, int limit, float gravity)
            {
                var go = new GameObject("Particles " + shape);
                go.transform.SetParent(parent, false);
                var ps = go.AddComponent<ParticleSystem>();
                systems[(int)shape] = ps;
                ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = ps.main;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = limit;
                main.gravityModifier = gravity;
                main.startSize3D = true;
                var emission = ps.emission;
                emission.enabled = false;
                var sourceShape = ps.shape;
                sourceShape.enabled = false;
                var shrink = ps.sizeOverLifetime;
                shrink.enabled = true;
                shrink.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, 1f), new Keyframe(.42f, .96f), new Keyframe(1f, .2f)));
                var fade = ps.colorOverLifetime;
                fade.enabled = true;
                var gradient = new Gradient();
                gradient.SetKeys(
                    new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, .55f),
                            new GradientAlphaKey(0f, 1f) });
                fade.color = gradient;
                var sprite = SpriteLib.Fx(textureKey);
                var material = new Material(spriteMaterial) { mainTexture = sprite.texture };
                materials[(int)shape] = material;
                var renderer = go.GetComponent<ParticleSystemRenderer>();
                renderer.sharedMaterial = material;
                renderer.sortingOrder = order;
                renderer.renderMode = ParticleSystemRenderMode.Billboard;
            }
        }

        float Range(float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());

        public void Burst(Shape shape, Vector2 position, Vector2 direction, Color tint,
            int count, float spread, float speed, float size)
        {
            var ps = systems[(int)shape];
            float heading = Mathf.Atan2(direction.y, direction.x);
            count = Mathf.Min(count, ps.main.maxParticles - ps.particleCount);
            for (int i = 0; i < count; i++)
            {
                float angle = heading + Range(-spread, spread) * Mathf.Deg2Rad;
                var velocity = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (speed * Range(0.48f, 1.2f));
                float width = size * Range(0.65f, 1.15f);
                var particle = new ParticleSystem.EmitParams
                {
                    position = position,
                    velocity = velocity,
                    startLifetime = Range(0.22f, 0.46f),
                    startSize3D = new Vector3(width, shape == Shape.Spark ? width * 2.8f : width, 1f),
                    rotation = 90f - angle * Mathf.Rad2Deg,
                    startColor = Color.Lerp(tint, new Color32(255, 237, 202, 255), i % 3 * .13f)
                };
                ps.Emit(particle, 1);
            }
        }

        public void Advance(float dt)
        {
            if (dt <= 0f) return;
            foreach (var ps in systems)
                if (ps.particleCount > 0) ps.Simulate(dt, false, false, false);
        }

        public void Dispose()
        {
            foreach (var material in materials) Object.Destroy(material);
        }
    }
}
