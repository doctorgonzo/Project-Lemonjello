using System.Collections.Generic;
using UnityEngine;

namespace Coachbots.Viewer
{
    public enum ParticleKind
    {
        /// <summary>A streak drawn along its velocity: sparks, embers.</summary>
        Spark,
        /// <summary>A spinning line fragment: armor flakes, shrapnel.</summary>
        Shard,
        /// <summary>A soft growing disc: smoke, dust.</summary>
        Puff,
        /// <summary>A small glowing dot.</summary>
        Dot,
    }

    /// <summary>
    /// CPU particles drawn through the NeonCanvas, so they glow and bloom like everything else.
    /// Driven by simulation time: pausing the match freezes them, speeding it up speeds them up.
    /// Visual only; not part of the deterministic simulation.
    /// </summary>
    public sealed class NeonParticles
    {
        private struct P
        {
            public ParticleKind Kind;
            public Vector2 Pos, Vel;
            public float Age, Life;
            public float Size, Grow;
            public float Angle, Spin;
            public float Drag;
            public Color Start, End;
        }

        public int MaxParticles = 6000;
        private readonly List<P> _ps = new List<P>(2048);

        public int Count => _ps.Count;
        public void Clear() => _ps.Clear();

        public void Update(float dt)
        {
            if (dt <= 0f) return;
            for (int i = _ps.Count - 1; i >= 0; i--)
            {
                P p = _ps[i];
                p.Age += dt;
                if (p.Age >= p.Life) { _ps.RemoveAt(i); continue; }
                p.Vel *= Mathf.Exp(-p.Drag * dt);
                p.Pos += p.Vel * dt;
                p.Angle += p.Spin * dt;
                p.Size += p.Grow * dt;
                _ps[i] = p;
            }
        }

        public void Draw(NeonCanvas c)
        {
            foreach (P p in _ps)
            {
                float t = p.Age / p.Life;
                Color col = Color.Lerp(p.Start, p.End, t);
                col.a *= 1f - t * t;
                switch (p.Kind)
                {
                    case ParticleKind.Spark:
                    {
                        Vector2 tail = p.Vel * 0.035f;
                        if (tail.sqrMagnitude < 4f) tail = tail.normalized * 2f;
                        c.Line(p.Pos - tail, p.Pos, p.Size, col, 1.3f);
                        break;
                    }
                    case ParticleKind.Shard:
                    {
                        Vector2 d = NeonCanvas.Dir(p.Angle) * (p.Size * 0.5f);
                        c.Line(p.Pos - d, p.Pos + d, 1.6f, col, 0.9f);
                        break;
                    }
                    case ParticleKind.Puff:
                        c.FillCircle(p.Pos, p.Size, col, 10);
                        break;
                    case ParticleKind.Dot:
                        c.FillCircle(p.Pos, p.Size, col, 6);
                        break;
                }
            }
        }

        private void Add(P p)
        {
            if (_ps.Count >= MaxParticles) _ps.RemoveAt(0);
            _ps.Add(p);
        }

        private static Vector2 RandDir(float baseDeg, float spreadDeg) =>
            NeonCanvas.Dir(baseDeg + Random.Range(-spreadDeg, spreadDeg));

        // ------------------------------------------------------------ emitters

        /// <summary>Bright sparks spraying out of an impact, mostly back toward the shooter.</summary>
        public void HitSparks(Vector2 at, float backDeg, int count, float speed, Color color)
        {
            for (int i = 0; i < count; i++)
            {
                Add(new P
                {
                    Kind = ParticleKind.Spark, Pos = at, Vel = RandDir(backDeg, 70f) * speed * Random.Range(0.35f, 1f),
                    Life = Random.Range(0.18f, 0.5f), Size = Random.Range(1.2f, 2.4f), Drag = 4f,
                    Start = Color.white, End = color,
                });
            }
        }

        /// <summary>Armor flaking off: spinning fragments in the part's color fading to grey.</summary>
        public void ArmorFlakes(Vector2 at, float backDeg, int count, Color color)
        {
            for (int i = 0; i < count; i++)
            {
                Add(new P
                {
                    Kind = ParticleKind.Shard, Pos = at + Random.insideUnitCircle * 3f,
                    Vel = RandDir(backDeg, 85f) * Random.Range(40f, 150f),
                    Life = Random.Range(0.6f, 1.4f), Size = Random.Range(3f, 7f), Drag = 2.2f,
                    Angle = Random.Range(0f, 360f), Spin = Random.Range(-900f, 900f),
                    Start = color, End = NeonPalette.WithAlpha(NeonPalette.Dead, 0.6f),
                });
            }
        }

        /// <summary>A hot flash and expanding debris for a heavy hit.</summary>
        public void Burst(Vector2 at, float radius, int count, Color color)
        {
            Add(new P { Kind = ParticleKind.Puff, Pos = at, Life = 0.18f, Size = radius * 0.3f, Grow = radius * 4f, Start = Color.white, End = color });
            for (int i = 0; i < count; i++)
            {
                Add(new P
                {
                    Kind = ParticleKind.Spark, Pos = at, Vel = Random.insideUnitCircle.normalized * Random.Range(80f, 320f) * (radius / 20f),
                    Life = Random.Range(0.25f, 0.7f), Size = Random.Range(1.4f, 2.8f), Drag = 3f,
                    Start = NeonPalette.Spark, End = color,
                });
            }
        }

        /// <summary>Shrapnel and smoke when a part is destroyed.</summary>
        public void PartBlowout(Vector2 at, Color color)
        {
            Burst(at, 26f, 28, NeonPalette.Red);
            ArmorFlakes(at, Random.Range(0f, 360f), 14, color);
            ArmorFlakes(at, Random.Range(0f, 360f), 10, NeonPalette.Red);
            for (int i = 0; i < 8; i++) Smoke(at + Random.insideUnitCircle * 8f, 1.6f);
        }

        /// <summary>A chunk of cover breaking apart: fragments in the cover color, a short flash and a little dust.</summary>
        public void CoverDebris(Vector2 at, float size, Color color)
        {
            Burst(at, size * 0.6f, 12, color);
            for (int i = 0; i < 16; i++)
            {
                Add(new P
                {
                    Kind = ParticleKind.Shard, Pos = at + new Vector2(Random.Range(-0.4f, 0.4f), Random.Range(-0.4f, 0.4f)) * size,
                    Vel = Random.insideUnitCircle * 140f,
                    Life = Random.Range(0.7f, 1.5f), Size = Random.Range(4f, 9f), Drag = 2.2f,
                    Angle = Random.Range(0f, 360f), Spin = Random.Range(-700f, 700f),
                    Start = color, End = NeonPalette.WithAlpha(NeonPalette.Dead, 0.5f),
                });
            }
            for (int i = 0; i < 4; i++) Smoke(at + Random.insideUnitCircle * size * 0.3f, 1.2f);
        }

        /// <summary>The big one: a robot is out.</summary>
        public void RobotExplosion(Vector2 at, Color team)
        {
            Add(new P { Kind = ParticleKind.Puff, Pos = at, Life = 0.35f, Size = 10f, Grow = 420f, Start = Color.white, End = team });
            Burst(at, 60f, 90, team);
            for (int k = 0; k < 4; k++) ArmorFlakes(at, k * 90f, 16, k % 2 == 0 ? team : NeonPalette.Spark);
            for (int i = 0; i < 26; i++) Smoke(at + Random.insideUnitCircle * 30f, 3f);
            for (int i = 0; i < 40; i++)
            {
                Add(new P
                {
                    Kind = ParticleKind.Dot, Pos = at, Vel = Random.insideUnitCircle * 260f,
                    Life = Random.Range(0.8f, 2.2f), Size = Random.Range(1.2f, 2.6f), Drag = 1.6f,
                    Start = NeonPalette.Spark, End = NeonPalette.Red,
                });
            }
        }

        public void Smoke(Vector2 at, float lifeScale = 1f)
        {
            Add(new P
            {
                Kind = ParticleKind.Puff, Pos = at, Vel = new Vector2(Random.Range(-10f, 10f), Random.Range(12f, 30f)),
                Life = Random.Range(0.8f, 1.6f) * lifeScale, Size = Random.Range(2f, 4f), Grow = Random.Range(6f, 12f), Drag = 0.6f,
                Start = new Color(0.45f, 0.48f, 0.58f, 0.22f), End = new Color(0.2f, 0.22f, 0.3f, 0f),
            });
        }

        /// <summary>Embers and smoke rising from a critical part.</summary>
        public void CriticalSmolder(Vector2 at)
        {
            if (Random.value < 0.5f) Smoke(at);
            if (Random.value < 0.35f)
            {
                Add(new P
                {
                    Kind = ParticleKind.Dot, Pos = at + Random.insideUnitCircle * 4f, Vel = new Vector2(Random.Range(-20f, 20f), Random.Range(20f, 60f)),
                    Life = Random.Range(0.3f, 0.8f), Size = Random.Range(0.8f, 1.6f), Drag = 1f,
                    Start = NeonPalette.Amber, End = NeonPalette.Red,
                });
            }
        }

        /// <summary>Faint dust kicked up behind moving treads.</summary>
        public void TreadDust(Vector2 at, Vector2 robotVel, Color team)
        {
            Add(new P
            {
                Kind = ParticleKind.Dot, Pos = at + Random.insideUnitCircle * 2f, Vel = -robotVel * 0.15f + Random.insideUnitCircle * 8f,
                Life = Random.Range(0.4f, 0.9f), Size = Random.Range(0.7f, 1.4f), Drag = 2f,
                Start = NeonPalette.WithAlpha(team, 0.35f), End = NeonPalette.WithAlpha(NeonPalette.Dead, 0f),
            });
        }

        /// <summary>A flash of muzzle smoke and sparks.</summary>
        public void Muzzle(Vector2 at, float deg, bool big, Color team)
        {
            int n = big ? 10 : 2;
            for (int i = 0; i < n; i++)
            {
                Add(new P
                {
                    Kind = ParticleKind.Spark, Pos = at, Vel = RandDir(deg, big ? 22f : 12f) * Random.Range(120f, big ? 420f : 260f),
                    Life = Random.Range(0.06f, big ? 0.2f : 0.1f), Size = big ? 2.2f : 1.2f, Drag = 6f,
                    Start = Color.white, End = team,
                });
            }
            if (big) for (int i = 0; i < 4; i++) Smoke(at + NeonCanvas.Dir(deg) * Random.Range(4f, 14f), 0.8f);
        }

        /// <summary>Glowing embers shed by a main-gun shell in flight.</summary>
        public void ShellEmber(Vector2 at, Vector2 shellVel, Color team)
        {
            Add(new P
            {
                Kind = ParticleKind.Dot, Pos = at, Vel = shellVel * 0.04f + Random.insideUnitCircle * 10f,
                Life = Random.Range(0.15f, 0.4f), Size = Random.Range(0.9f, 1.7f), Drag = 3f,
                Start = Color.Lerp(team, Color.white, 0.5f), End = NeonPalette.WithAlpha(team, 0f),
            });
        }

        /// <summary>Glancing-blow sparks skipping off at an angle.</summary>
        public void Ricochet(Vector2 at, float outDeg)
        {
            for (int i = 0; i < 8; i++)
            {
                Add(new P
                {
                    Kind = ParticleKind.Spark, Pos = at, Vel = RandDir(outDeg, 18f) * Random.Range(200f, 420f),
                    Life = Random.Range(0.12f, 0.3f), Size = 1.6f, Drag = 3f,
                    Start = Color.white, End = NeonPalette.Bright,
                });
            }
        }

        /// <summary>Green motes swirling into a robot that collected energy.</summary>
        public void EnergyBurst(Vector2 at)
        {
            for (int i = 0; i < 24; i++)
            {
                Add(new P
                {
                    Kind = ParticleKind.Dot, Pos = at, Vel = Random.insideUnitCircle.normalized * Random.Range(40f, 140f),
                    Life = Random.Range(0.4f, 0.9f), Size = Random.Range(1f, 2.2f), Drag = 2.5f,
                    Start = Color.white, End = NeonPalette.Energy,
                });
            }
        }

        /// <summary>Little sparks from a repair in progress.</summary>
        public void RepairSpark(Vector2 at)
        {
            Add(new P
            {
                Kind = ParticleKind.Spark, Pos = at + Random.insideUnitCircle * 6f, Vel = Random.insideUnitCircle.normalized * Random.Range(30f, 90f),
                Life = Random.Range(0.1f, 0.25f), Size = 1f, Drag = 4f,
                Start = Color.white, End = NeonPalette.Amber,
            });
        }
    }
}
