using UnityEngine;

namespace TherapistVR
{
    /// <summary>Gentle, non-strobing flicker for the fireplace light.</summary>
    [RequireComponent(typeof(Light))]
    public class FireFlicker : MonoBehaviour
    {
        [SerializeField] float baseIntensity = 3f;
        [SerializeField] float intensityVariation = 0.5f;
        [SerializeField] float speed = 2.5f;
        [SerializeField] float positionJitter = 0.03f;

        Light fireLight;
        Vector3 basePosition;
        float seed;

        void Awake()
        {
            fireLight = GetComponent<Light>();
            basePosition = transform.localPosition;
            seed = Random.value * 100f;
        }

        void Update()
        {
            float t = Time.time * speed + seed;
            float noise = Mathf.PerlinNoise(t, 0f) * 0.7f + Mathf.PerlinNoise(t * 2.3f, 5f) * 0.3f;
            fireLight.intensity = baseIntensity + (noise - 0.5f) * 2f * intensityVariation;
            transform.localPosition = basePosition + new Vector3(
                (Mathf.PerlinNoise(t, 10f) - 0.5f) * positionJitter,
                (Mathf.PerlinNoise(t, 20f) - 0.5f) * positionJitter,
                0f);
        }
    }
}
