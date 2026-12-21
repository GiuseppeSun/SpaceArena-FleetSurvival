using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FleetSurvival.Combat
{
    internal sealed class FleetSound : IDisposable
    {
        private readonly GameObject root;
        private readonly AudioSource[] channels;
        private readonly AudioClip[] clips = new AudioClip[22];
        private readonly bool[] generated = new bool[22];
        private readonly int[] rank, key, since;
        private readonly float[] gain, pitchBase;
        private readonly G1Options opt;
        private readonly Camera view;
        private readonly AudioClip heavyGun, heavyPlasma;
        private int variation;
        private float Category(int id) => id switch
        {
            0 or 1 or 2 or 3 or 4 or 20 => opt.gunsVolume,
            5 or 17 or 18 => opt.shieldVolume,
            12 => opt.driveVolume,
            _ => opt.impactVolume
        };
        private int current = -1, song = -1;
        private bool held;
        internal int Peak, Active, Merged, Dropped, Stolen;
        internal int Limit => channels.Length;
        internal bool HasHeavyVoice
        {
            get
            {
                for (int i=4; i<Limit; i++) if (key[i]==8 && channels[i].isPlaying) return true;
                return false;
            }
        }

        internal FleetSound(Transform parent, Camera camera, G1Options options, FleetMedia data, int count)
        {
            opt = options;
            view = camera;
            root = new GameObject("Fleet mix");
            root.transform.SetParent(parent, false);
            if (!camera.GetComponent<AudioListener>() && !Object.FindFirstObjectByType<AudioListener>())
                camera.gameObject.AddComponent<AudioListener>();
            heavyGun = Resources.Load<AudioClip>("AlphaAudio/1XL");
            heavyPlasma = Resources.Load<AudioClip>("AlphaAudio/0XL");
            channels = new AudioSource[count];
            rank = new int[count]; key = new int[count]; since = new int[count]; gain = new float[count]; pitchBase=new float[count];
            for (int i = 0; i < count; i++)
            {
                var node = new GameObject("Voice " + i);
                node.transform.SetParent(root.transform, false);
                var a = channels[i] = node.AddComponent<AudioSource>();
                a.playOnAwake = false;
                a.spatialBlend = i < 4 ? 0 : 1;
                a.rolloffMode = AudioRolloffMode.Linear;
                a.minDistance = 35; a.maxDistance = 18000; a.dopplerLevel = 0;
                a.priority = i < 4 ? 4 : 128;
            }
            for (int i = 0; i < clips.Length; i++)
            {
                string name = i is >= 13 and <= 16 ? data.clips[i] : "AlphaAudio/" + i;
                if (!string.IsNullOrEmpty(name))
                {
                    clips[i] = Resources.Load<AudioClip>(name);
                    if (clips[i]) continue;
                    Debug.LogWarning("Missing audio " + name);
                }
                generated[i] = true;
                clips[i] = Synthesize(i, i < 13 ? data.tones[i] : 0);
            }
        }

        // Original oscillator patches. Four looping progressions share no game RNG.
        private static AudioClip Synthesize(int id, int hz)
        {
            var samples=Samples(id,hz);
            var clip=AudioClip.Create("FS "+id,samples.Length,1,22050,false);
            clip.SetData(samples,0);
            return clip;
        }

        internal static float[] Samples(int id,int hz)
        {
            const int rate = 22050;
            bool music = id >= 13 && id<=16;
            float seconds = music ? 8 : id switch { 19=>2.1f, 20=>1, 21=>1.9f, 17 or 18=>.57f, 1=>.51f, 0=>.38f, 8 => 1.65f, 7 => .9f, 12 => 1, 2 or 3 => .52f, _ => .24f };
            float[] samples = new float[(int)(rate * seconds)];
            var noise = new System.Random(87 + id);
            float low = 0;
            int[] notes = id switch
            {
                13 => new[] { 0,7,10,5 },
                14 => new[] { 0,3,-2,-5 },
                15 => new[] { 0,4,7,12 },
                _ => new[] { 0,-2,-5,-9 }
            };
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / rate, f = t / seconds;
                if (music)
                {
                    float bar = t % 2, beat = t % (id == 14 ? .25f : .5f);
                    float rootHz = 110 * Mathf.Pow(2, notes[(int)(t / 2)] / 12f);
                    float pad = Mathf.Sin(Mathf.PI * bar / 2) * (Wave(rootHz*bar)+.45f*Wave(rootHz*1.5f*bar));
                    float note = Wave(rootHz * (bar < 1 ? 2 : 3) * beat) * Mathf.Exp(-8*beat);
                    samples[i] = .34f * (pad + note + (id == 14 ? .6f*Wave(60*beat)*Mathf.Exp(-16*beat) : 0));
                    continue;
                }
                float white=(float)noise.NextDouble()*2-1;
                low+=(white-low)*(id>=7?.09f:.42f);
                float body = Wave(hz*t*(1.4f-.58f*f));
                float v = id switch
                {
                    0 => Wave(380*t+580*t*t)*Mathf.Min(1,f*7)+low*.44f,
                    1 => .57f*body+low+Wave(1480*t)*Mathf.Exp(-75*Mathf.Abs(t-.094f)),
                    2 => 1.55f*low+.34f*Wave(166*t+80*t*t),
                    3 => .7f*body+.48f*Wave(48*t)+white*Mathf.Exp(-34*t),
                    4 => .68f*Wave(hz*t*(2-.8f*f))+.24f*Wave(3*hz*t),
                    6 => .45f*body+low,
                    17 => .55f*Wave(510*t-400*t*t)+low,
                    18 => .56f*Wave(340*t+790*t*t)+.21f*Wave(1370*t),
                    19 => .66f*Wave(66*t-11*t*t)+low*1.6f+white*(Mathf.Exp(-40*t)+
                        .48f*Mathf.Pow(Mathf.Abs(Wave(7*t)),30)),
                    20 => .4f*Wave(780*t+.12f*Wave(9*t))+.23f*Wave(1562*t),
                    21 => .43f*Wave(42*t+24*t*t)+low*(.44f+Mathf.Pow(Mathf.Abs(Wave(4*t)),12)) ,
                    5 => .5f*body + .32f*Wave(1.51f*hz*t),
                    7 or 8 => .55f*body + low*2,
                    12 => .6f*Wave(hz*t)+.18f*Wave(2*hz*t),
                    _ => .65f*Wave(hz*t)+.3f*Wave(1.5f*hz*t)
                };
                samples[i] = Mathf.Clamp(v,-1,1) * (id==12 || id==20 ? 1 : id==21 ? Mathf.Sin(f*2.7f)*Mathf.Min(1,(1-f)*30) :
                    Mathf.Min(1,t*500) * Mathf.Exp(-5*f) * Mathf.Min(1,(1-f)*30));
            }
            return samples;
            static float Wave(float cycles) => Mathf.Sin(2*Mathf.PI*cycles);
        }

        internal void Signal(bool ok) => Play(ok ? 2 : 3, ok ? 10 : 11, Vector3.zero,.13f,1);
        internal void Alert() => Play(3,9,Vector3.zero,.17f,1);

        private void Play(int i, int id, Vector3 pos, float level, float pitch, bool heavy = false)
        {
            var a = channels[i];
            a.Stop();
            a.clip = heavy && id==1 && heavyGun ? heavyGun : heavy && id==0 && heavyPlasma ? heavyPlasma : clips[id];
            a.loop = i < 2 || id == 12 || id==20;
            a.pitch = pitchBase[i] = pitch;
            a.transform.position = pos;
            gain[i] = level;
            a.volume = i is 2 or 3 ? level * opt.uiVolume : 0;
            key[i] = id; since[i] = Time.frameCount;
            a.Play();
        }

        internal void Emit(int id, Vector3 pos, int score, int calibre = 0)
        {
            if (opt.battleVolume * Category(id) <= 0 || held) return;
            int best = -1, lowest = int.MaxValue;
            for (int i = 4; i < Limit; i++)
            {
                var a = channels[i];
                if (!a.isPlaying)
                {
                    if (lowest >= 0) { best = i; lowest = -1; }
                    continue;
                }
                if (key[i] == id && since[i] + 2 >= Time.frameCount && rank[i] >= score &&
                    (a.transform.position-pos).sqrMagnitude < 160000) { Merged++; return; }
                if (rank[i] < lowest) { best = i; lowest = rank[i]; }
            }
            if (best < 0 || lowest >= score) { Dropped++; return; }
            if (lowest >= 0) Stolen++;
            rank[best] = score;
            channels[best].priority = Mathf.Clamp(200-score/6,10,220);
            Play(best,id,pos,Mathf.Min(.115f, (.065f+.018f*calibre)*Mathf.Sqrt(28f/(Limit-4))),1.08f-.105f*calibre+.014f*((++variation*3)%7-3), calibre >= 3);

        }

        internal void Frame(bool pause, P3RunPhase phase, bool lost, Vector3? engine, float power, int size,Vector3? beam,float rate)
        {
            if(phase==P3RunPhase.Finished) { engine=null; beam=null; }
            int theme = phase switch
            {
                P3RunPhase.Battle => 14, P3RunPhase.VictoryChoice => 15,
                P3RunPhase.Finished => lost ? 16 : 15, _ => 13
            };
            if (song != theme)
            {
                song = theme; current = current == 0 ? 1 : 0;
                Play(current, song, Vector3.zero,.15f,1);
            }
            if (phase == P3RunPhase.Finished) channels[current].loop = false;
            for (int i = 0; i < 2; i++)
            {
                var a = channels[i];
                float target = i == current ? opt.musicVolume * (pause ? .055f : .15f) : 0;
                a.volume = Mathf.MoveTowards(a.volume,target,Time.unscaledDeltaTime*.22f);
                if (i != current && a.volume == 0) a.Stop();
            }
            for (int i = 2; i < 4; i++) channels[i].volume = gain[i]*opt.uiVolume;
            if (pause != held)
            {
                for (int i = 4; i < Limit; i++)
                    if (pause) channels[i].Pause(); else channels[i].UnPause();
                held = pause;
            }
            Active = 0;
            int motor = -1,laser=-1;
            float bus=0;
            for (int i = 0; i < Limit; i++)
            {
                var a = channels[i];
                if (i >= 4 && key[i] == 12 && a.clip)
                {
                    motor = i;
                    if (engine.HasValue)
                    {
                        a.transform.position = engine.Value;
                        pitchBase[i] = 1.2f - .09f * size + .48f * power;
                        gain[i] = .028f + power * .028f;
                    }
                    else { a.Stop(); a.clip = null; }
                }
                if(i>=4 && key[i]==20 && a.clip)
                {
                    laser=i;
                    if(beam.HasValue) a.transform.position=beam.Value;
                    else { a.Stop(); a.clip=null; }
                }
                if(i>=4 && a.isPlaying)
                {
                    a.pitch=pitchBase[i]*Mathf.Pow(rate,.23f);
                    bus+=gain[i]*Category(key[i]);
                }
                if (a.isPlaying) Active++;
            }
            float mix=opt.battleVolume*Mathf.Min(1,.54f/Mathf.Max(.001f,bus));
            for(int i=4;i<Limit;i++) channels[i].volume=gain[i]*mix*Category(key[i]);
            if(!pause && motor<0 && engine.HasValue) Emit(12,engine.Value,160);
            if(!pause && laser<0 && beam.HasValue) Emit(20,beam.Value,210);
            Peak = Mathf.Max(Peak,Active);
        }

        public void Dispose()
        {
            root.SetActive(false);
            Object.Destroy(root);
            for (int i = 0; i < clips.Length; i++) if (generated[i]) Object.Destroy(clips[i]);
        }
    }
}
