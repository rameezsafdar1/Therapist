using System.Collections;
using UnityEngine;

namespace TherapistVR
{
    /// <summary>
    /// Fades the headset view to/from black using a small inside-out sphere parented to the
    /// camera, drawn last with depth testing off (see Fade.shader). Works in single-pass stereo.
    /// </summary>
    [RequireComponent(typeof(MeshRenderer))]
    public class ScreenFader : MonoBehaviour
    {
        [SerializeField] Color color = Color.black;

        static readonly int ColorId = Shader.PropertyToID("_Color");

        MeshRenderer meshRenderer;
        MaterialPropertyBlock block;
        Coroutine running;
        int fadeId;
        float alpha;
        float proximity;

        public float Alpha => alpha;

        /// <summary>
        /// Independent fade used by <see cref="HeadProximityFade"/>; the view is as dark as the
        /// darker of this and the transition fade, so the two never fight.
        /// </summary>
        public void SetProximity(float value)
        {
            value = Mathf.Clamp01(value);
            if (Mathf.Approximately(value, proximity)) return;
            proximity = value;
            Apply();
        }

        void Awake()
        {
            meshRenderer = GetComponent<MeshRenderer>();
            block = new MaterialPropertyBlock();
            Apply();
        }

        public void SetAlpha(float value)
        {
            if (running != null)
            {
                StopCoroutine(running);
                running = null;
            }
            alpha = Mathf.Clamp01(value);
            Apply();
        }

        /// <summary>
        /// Starts a fade and returns a yield-able handle that completes when this fade finishes or a
        /// newer fade replaces it. (Yielding on the fade's own Coroutine would wait forever once it is
        /// stopped, freezing whatever was waiting, e.g. a session transition.)
        /// </summary>
        public CustomYieldInstruction FadeTo(float target, float seconds)
        {
            if (running != null) StopCoroutine(running);
            int id = ++fadeId;
            running = StartCoroutine(Fade(Mathf.Clamp01(target), seconds));
            return new WaitWhile(() => fadeId == id && running != null);
        }

        IEnumerator Fade(float target, float seconds)
        {
            float start = alpha;
            for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
            {
                alpha = Mathf.Lerp(start, target, t / seconds);
                Apply();
                yield return null;
            }
            alpha = target;
            Apply();
            running = null;
        }

        void Apply()
        {
            if (meshRenderer == null) return;
            float shown = Mathf.Max(alpha, proximity);
            meshRenderer.enabled = shown > 0.001f;
            block.SetColor(ColorId, new Color(color.r, color.g, color.b, shown));
            meshRenderer.SetPropertyBlock(block);
        }
    }
}
