using System.IO;
using UnityEditor;
using UnityEngine;

namespace TherapistVR.Editor
{
    /// <summary>Renders an eye-height preview of the scene to a PNG, for checking layout without a headset.</summary>
    public static class ScenePreview
    {
        public static void Capture(Vector3 position, Vector3 euler, string path, int width = 1024, int height = 640, float fov = 80f)
        {
            // Particles don't simulate in edit mode; advance them so the fire is visible.
            foreach (var ps in Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None))
                ps.Simulate(1.5f, true, true);

            var go = new GameObject("PreviewCam") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 1000f;
            cam.clearFlags = RenderSettings.skybox != null ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.04f, 0.04f);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(euler));

            var rt = new RenderTexture(width, height, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;

            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            rt.Release();
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(go);
        }
    }
}
