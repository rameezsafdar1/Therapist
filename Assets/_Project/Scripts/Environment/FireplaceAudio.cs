using UnityEngine;

namespace TherapistVR
{
    /// <summary>
    /// Soft fireplace crackle, spatialised at the fireplace. Uses <see cref="recording"/> if one is
    /// assigned; otherwise synthesises a seamless loop at startup (low roar + random crackles and pops),
    /// so the project doesn't depend on a licensed sound file.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class FireplaceAudio : MonoBehaviour
    {
        [SerializeField] AudioClip recording;
        [SerializeField, Range(0f, 1f)] float volume = 0.55f;

        [Header("Synthesis")]
        [SerializeField] float loopSeconds = 24f;
        [SerializeField] float cracklesPerSecond = 5f;
        [SerializeField] float popsPerSecond = 0.35f;
        [SerializeField] int seed = 7;

        const int SampleRate = 44100;
        static AudioClip synthesized;

        void Awake()
        {
            var source = GetComponent<AudioSource>();
            source.clip = recording != null ? recording : synthesized ??= Synthesize();
            source.loop = true;
            source.playOnAwake = true;
            source.volume = volume;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.minDistance = 1.5f;
            source.maxDistance = 15f;
            source.dopplerLevel = 0f;
        }

        void OnEnable()
        {
            var source = GetComponent<AudioSource>();
            if (source.clip != null && !source.isPlaying) source.Play();
        }

        AudioClip Synthesize()
        {
            int length = Mathf.RoundToInt(loopSeconds * SampleRate);
            int fade = SampleRate; // 1 s crossfade makes the loop seamless
            var data = new float[length + fade];
            var rng = new System.Random(seed);
            float Rand() => (float)rng.NextDouble();

            // Low "roar": leaky-integrated (brown) noise, slowly swelling.
            float brown = 0f, lowpass = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                brown = brown * 0.995f + (Rand() * 2f - 1f) * 0.05f;
                lowpass += (brown - lowpass) * 0.08f;
                float t = i / (float)SampleRate;
                float swell = 0.75f + 0.25f * Mathf.Sin(t * 0.7f) * Mathf.Sin(t * 0.23f + 1.3f);
                data[i] = lowpass * 0.9f * swell;
            }

            // Crackles (tiny sharp ticks) and pops (fewer, fuller).
            AddBursts(data, cracklesPerSecond, 0.002f, 0.012f, 0.08f, 0.35f, highPass: true, Rand);
            AddBursts(data, popsPerSecond, 0.015f, 0.045f, 0.25f, 0.55f, highPass: false, Rand);

            // Crossfade the tail into the head, then trim to the loop length.
            var loop = new float[length];
            for (int i = 0; i < length; i++)
            {
                float s = data[i];
                if (i < fade)
                {
                    float w = i / (float)fade;
                    s = data[i] * w + data[length + i] * (1f - w);
                }
                loop[i] = Mathf.Clamp(s, -1f, 1f);
            }

            var clip = AudioClip.Create("FireplaceCrackle", length, 1, SampleRate, false);
            clip.SetData(loop, 0);
            return clip;
        }

        static void AddBursts(float[] data, float perSecond, float minDecay, float maxDecay,
            float minAmp, float maxAmp, bool highPass, System.Func<float> rand)
        {
            int count = Mathf.RoundToInt(perSecond * data.Length / SampleRate);
            for (int n = 0; n < count; n++)
            {
                int start = (int)(rand() * data.Length);
                float decay = Mathf.Lerp(minDecay, maxDecay, rand()) * SampleRate;
                float amp = Mathf.Lerp(minAmp, maxAmp, rand() * rand()); // mostly quiet, a few louder
                int len = Mathf.Min((int)(decay * 5f), data.Length - start);
                float prev = 0f, filtered = 0f;
                for (int k = 0; k < len; k++)
                {
                    float noise = rand() * 2f - 1f;
                    if (highPass) { filtered = noise - prev; prev = noise; }    // snappy tick
                    else { filtered += (noise - filtered) * 0.3f; }            // rounder thump
                    data[start + k] += filtered * amp * Mathf.Exp(-k / decay);
                }
            }
        }
    }
}
