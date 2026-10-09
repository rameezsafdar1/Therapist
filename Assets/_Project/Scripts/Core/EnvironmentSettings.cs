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

        [Header("Ambient")]
        [SerializeField] Color ambientSky = new Color(0.5f, 0.5f, 0.5f);
        [SerializeField] Color ambientEquator = new Color(0.4f, 0.4f, 0.4f);
        [SerializeField] Color ambientGround = new Color(0.2f, 0.2f, 0.2f);

        [Header("Fog")]
        [SerializeField] bool fog;
        [SerializeField] Color fogColor = Color.gray;
        [SerializeField] float fogStart = 80f;
        [SerializeField] float fogEnd = 350f;

        public void Apply(Camera camera)
        {
            RenderSettings.skybox = skybox;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = ambientSky;
            RenderSettings.ambientEquatorColor = ambientEquator;
            RenderSettings.ambientGroundColor = ambientGround;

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
    }
}
