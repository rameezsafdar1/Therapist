using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace TherapistVR
{
    /// <summary>
    /// Sky, ambient light and fog for one environment. Applied by <see cref="SessionController"/>
    /// when the environment becomes active, since RenderSettings are global per scene.
    /// </summary>
    public class EnvironmentSettings : MonoBehaviour
    {
        [SerializeField] Material skybox;
        [SerializeField] Color background = Color.black;
        [SerializeField] Light sun;
        [Tooltip("Reflections for surfaces outside any reflection probe, made from this environment's sky. " +
                 "Without it they reflect whatever sky was active when the scene's lighting was baked.")]
        [SerializeField] Cubemap reflection;

        [Header("Ambient")]
        [Tooltip("Light the environment from its skybox instead of the three colours below.")]
        [SerializeField] bool ambientFromSkybox;
        [SerializeField] Color ambientSky = new Color(0.5f, 0.5f, 0.5f);
        [SerializeField] Color ambientEquator = new Color(0.4f, 0.4f, 0.4f);
        [SerializeField] Color ambientGround = new Color(0.2f, 0.2f, 0.2f);

        [Header("Fog")]
        [SerializeField] bool fog;
        [SerializeField] Color fogColor = Color.gray;
        [SerializeField] float fogStart = 80f;
        [SerializeField] float fogEnd = 350f;

        [Header("Performance")]
        [Tooltip("Groups of fixed geometry merged into a few draw calls the first time the environment is shown. " +
                 "Unity only static-batches objects that are active when the scene loads, and this environment may start hidden.")]
        [SerializeField] GameObject[] staticGeometry = new GameObject[0];

        bool combined;

        public void Apply(Camera camera)
        {
            CombineStaticGeometry();
            RenderSettings.skybox = skybox;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = ambientFromSkybox ? AmbientMode.Skybox : AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = ambientSky;
            RenderSettings.ambientEquatorColor = ambientEquator;
            RenderSettings.ambientGroundColor = ambientGround;
            if (reflection != null)
            {
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = reflection;
            }
            // The scene's baked ambient comes from whichever sky was active at bake time; recompute it
            // for this environment's sky.
            DynamicGI.UpdateEnvironment();

            RenderSettings.fog = fog;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogStartDistance = fogStart;
            RenderSettings.fogEndDistance = fogEnd;

            if (camera != null)
            {
                camera.clearFlags = skybox != null ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                camera.backgroundColor = background;
            }
        }

        void CombineStaticGeometry()
        {
            if (combined || !Application.isPlaying || !gameObject.activeInHierarchy) return;
            combined = true;
            var parts = staticGeometry.Where(g => g != null)
                .SelectMany(g => g.GetComponentsInChildren<MeshRenderer>())
                .Where(r => !r.isPartOfStaticBatch) // already batched at build time
                .Select(r => r.gameObject).ToArray();
            if (parts.Length > 0) StaticBatchingUtility.Combine(parts, gameObject);
        }
    }
}
