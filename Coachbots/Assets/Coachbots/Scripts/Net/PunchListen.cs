using System;
using System.Collections.Generic;
using System.IO;

namespace Coachbots.Net
{
    // Punch! listen in (phase 11, protocol 12): watchers hear both coaches' real voices, live. A coach's game records the
    // microphone only while the talk button is held (and only if they haven't opted out), squeezes it to 8 kHz mono 4-bit
    // IMA ADPCM (32 kbps: twelve listeners on two corners stay light on a home connection) and sends it in ~160 ms chunks.
    // The server relays each chunk to the watchers listening in and nobody else, never the other coach, and never keeps it.

    /// <summary>A piece of a coach's voice: 8 kHz IMA ADPCM, self-contained (its own predictor and step index).</summary>
    public sealed class PunchVoiceChunk
    {
        /// <summary>Which corner (relayed chunks only; the server fills it in).</summary>
        public int Fighter;
        /// <summary>Counts up within a transmission; 0 starts a new one (the listener's buffer starts afresh).</summary>
        public ushort Seq;
        /// <summary>The last chunk of a transmission (the talk button was let go).</summary>
        public bool End;
        public int Samples;
        public short Predictor;
        public byte StepIndex;
        public byte[] Data = Array.Empty<byte>();
    }

    public static class PunchVoiceCodec
    {
        public const int Rate = 8000;
        /// <summary>About 160 ms a chunk.</summary>
        public const int ChunkSamples = 1280;
        /// <summary>The most one chunk may carry (half a second).</summary>
        public const int MaxChunkSamples = Rate / 2;

        private static readonly int[] IndexTable = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };
        private static readonly int[] StepTable =
        {
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143,
            157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411,
            1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493,
            10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
        };

        /// <summary>Encodes samples (-1..1) to a chunk, carrying the encoder's state across chunks for continuity.</summary>
        public static PunchVoiceChunk Encode(float[] pcm, int offset, int count, ref int predictor, ref int index)
        {
            var c = new PunchVoiceChunk { Samples = count, Predictor = (short)predictor, StepIndex = (byte)index, Data = new byte[(count + 1) / 2] };
            for (int i = 0; i < count; i++)
            {
                int sample = (int)Math.Round(Math.Clamp(pcm[offset + i], -1f, 1f) * 32767f);
                int step = StepTable[index];
                int diff = sample - predictor;
                int nibble = 0;
                if (diff < 0) { nibble = 8; diff = -diff; }
                int delta = step >> 3;
                if (diff >= step) { nibble |= 4; diff -= step; delta += step; }
                step >>= 1;
                if (diff >= step) { nibble |= 2; diff -= step; delta += step; }
                step >>= 1;
                if (diff >= step) { nibble |= 1; delta += step; }
                predictor += (nibble & 8) != 0 ? -delta : delta;
                predictor = Math.Clamp(predictor, -32768, 32767);
                index = Math.Clamp(index + IndexTable[nibble], 0, 88);
                if ((i & 1) == 0) c.Data[i >> 1] = (byte)nibble;
                else c.Data[i >> 1] |= (byte)(nibble << 4);
            }
            return c;
        }

        /// <summary>The chunk's samples (-1..1).</summary>
        public static float[] Decode(PunchVoiceChunk c)
        {
            int n = Math.Clamp(c.Samples, 0, c.Data.Length * 2);
            var pcm = new float[n];
            int predictor = c.Predictor, index = Math.Clamp((int)c.StepIndex, 0, 88);
            for (int i = 0; i < n; i++)
            {
                int nibble = (i & 1) == 0 ? c.Data[i >> 1] & 15 : c.Data[i >> 1] >> 4;
                int step = StepTable[index];
                int delta = step >> 3;
                if ((nibble & 4) != 0) delta += step;
                if ((nibble & 2) != 0) delta += step >> 1;
                if ((nibble & 1) != 0) delta += step >> 2;
                predictor += (nibble & 8) != 0 ? -delta : delta;
                predictor = Math.Clamp(predictor, -32768, 32767);
                index = Math.Clamp(index + IndexTable[nibble], 0, 88);
                pcm[i] = predictor / 32768f;
            }
            return pcm;
        }

        /// <summary>Coach to server (no corner: the server knows whose it is).</summary>
        public static byte[] Voice(PunchVoiceChunk c) => Codec.Build(MsgType.PunchVoice, w => WriteBody(w, c));

        /// <summary>Server to listener, with the corner.</summary>
        public static byte[] VoiceOut(PunchVoiceChunk c) => Codec.Build(MsgType.PunchVoiceOut, w => { w.Write((byte)c.Fighter); WriteBody(w, c); });

        public static PunchVoiceChunk ReadVoice(BinaryReader r) => ReadBody(r, new PunchVoiceChunk());

        public static PunchVoiceChunk ReadVoiceOut(BinaryReader r) => ReadBody(r, new PunchVoiceChunk { Fighter = Math.Min(r.ReadByte(), (byte)1) });

        private static void WriteBody(BinaryWriter w, PunchVoiceChunk c)
        {
            w.Write(c.Seq); w.Write(c.End); w.Write(c.Samples); w.Write(c.Predictor); w.Write(c.StepIndex);
            w.Write(c.Data.Length); w.Write(c.Data);
        }

        private static PunchVoiceChunk ReadBody(BinaryReader r, PunchVoiceChunk c)
        {
            c.Seq = r.ReadUInt16(); c.End = r.ReadBoolean(); c.Samples = r.ReadInt32(); c.Predictor = r.ReadInt16(); c.StepIndex = r.ReadByte();
            int n = r.ReadInt32();
            if (c.Samples < 0 || c.Samples > MaxChunkSamples || n < 0 || n != (c.Samples + 1) / 2) throw new InvalidDataException("bad voice chunk");
            c.Data = r.ReadBytes(n);
            if (c.Data.Length != n) throw new EndOfStreamException();
            return c;
        }
    }

    /// <summary>
    /// The coach's side: microphone samples in at whatever rate the device gives, 8 kHz chunks out. Averages down to the
    /// rate (a crude low-pass, plenty for a voice in a corner) and cuts a chunk every ~160 ms.
    /// </summary>
    public sealed class PunchVoiceEncoder
    {
        private readonly List<float> _pending = new List<float>(PunchVoiceCodec.ChunkSamples * 2);
        private float _acc;
        private int _accN, _predictor, _index;
        private long _phase;
        private ushort _seq;

        /// <summary>A new transmission (the talk button went down).</summary>
        public void Begin()
        {
            _pending.Clear(); _acc = 0f; _accN = 0; _phase = 0; _predictor = 0; _index = 0; _seq = 0;
        }

        public void Feed(float[] samples, int offset, int count, int rate)
        {
            if (rate <= 0) return;
            for (int i = 0; i < count; i++)
            {
                _acc += samples[offset + i]; _accN++;
                _phase += PunchVoiceCodec.Rate;
                if (_phase < rate) continue;
                _phase -= rate;
                _pending.Add(_acc / _accN);
                _acc = 0f; _accN = 0;
            }
        }

        /// <summary>The next full chunk, or (with <paramref name="end"/>) whatever is left as the last one; null if none.</summary>
        public PunchVoiceChunk Take(bool end = false)
        {
            if (_pending.Count < PunchVoiceCodec.ChunkSamples && !end) return null;
            int n = Math.Min(_pending.Count, PunchVoiceCodec.ChunkSamples);
            float[] buf = _pending.GetRange(0, n).ToArray();
            _pending.RemoveRange(0, n);
            PunchVoiceChunk c = PunchVoiceCodec.Encode(buf, 0, n, ref _predictor, ref _index);
            c.Seq = _seq++;
            c.End = end && _pending.Count == 0;
            return c;
        }

        public int Pending => _pending.Count;
    }

    /// <summary>
    /// The listener's side: a small jitter buffer per corner. Playback waits for ~200 ms to build up, then plays
    /// steadily; it starves to silence (and refills) rather than stutter, and drops the oldest if it runs over a second
    /// behind. Thread-safe: chunks go in on the game thread, the audio thread pulls.
    /// </summary>
    public sealed class PunchVoiceJitter
    {
        public const int Prefill = PunchVoiceCodec.Rate / 5, MaxBuffered = PunchVoiceCodec.Rate;
        private readonly Queue<float>[] _q = { new Queue<float>(), new Queue<float>() };
        private readonly bool[] _playing = new bool[2], _ending = new bool[2];
        private readonly object _lock = new object();
        /// <summary>Samples thrown away because a corner ran more than a second behind.</summary>
        public int Dropped { get; private set; }

        public void Add(PunchVoiceChunk c)
        {
            float[] pcm = PunchVoiceCodec.Decode(c);
            int f = Math.Clamp(c.Fighter, 0, 1);
            lock (_lock)
            {
                Queue<float> q = _q[f];
                foreach (float v in pcm) q.Enqueue(v);
                while (q.Count > MaxBuffered) { q.Dequeue(); Dropped++; }
                _ending[f] = c.End;
                if (q.Count >= Prefill || c.End) _playing[f] = true;
            }
        }

        public void Clear()
        {
            lock (_lock) for (int f = 0; f < 2; f++) { _q[f].Clear(); _playing[f] = false; _ending[f] = false; }
        }

        /// <summary>Samples buffered for a corner.</summary>
        public int Buffered(int fighter) { lock (_lock) return _q[Math.Clamp(fighter, 0, 1)].Count; }

        /// <summary>Fills <paramref name="dst"/> with both corners mixed (silence where there's none).</summary>
        public void Mix(float[] dst, int offset, int count, float gain = 1f)
        {
            Array.Clear(dst, offset, count);
            lock (_lock)
                for (int f = 0; f < 2; f++)
                {
                    if (!_playing[f]) continue;
                    Queue<float> q = _q[f];
                    for (int i = 0; i < count; i++)
                    {
                        if (q.Count == 0) { _playing[f] = false; break; } // starved: wait for the next prefill
                        dst[offset + i] += q.Dequeue() * gain;
                    }
                }
            for (int i = 0; i < count; i++) dst[offset + i] = Math.Clamp(dst[offset + i], -1f, 1f);
        }
    }

    /// <summary>The server's check that a coach sends no faster than real time (a token bucket of samples).</summary>
    public sealed class PunchVoiceLimiter
    {
        /// <summary>Burst allowance: network bunching can bring a second's worth at once.</summary>
        public const double Burst = PunchVoiceCodec.Rate * 1.0;
        private double _tokens = Burst, _last = double.NaN;

        /// <summary>True if <paramref name="samples"/> fit at <paramref name="nowSeconds"/>; false means drop the chunk.</summary>
        public bool Take(int samples, double nowSeconds)
        {
            if (!double.IsNaN(_last)) _tokens = Math.Min(Burst, _tokens + (nowSeconds - _last) * PunchVoiceCodec.Rate);
            _last = nowSeconds;
            if (samples > _tokens) return false;
            _tokens -= samples;
            return true;
        }
    }
}
