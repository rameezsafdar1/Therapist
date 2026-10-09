using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TherapistVR.Editor
{
    /// <summary>
    /// Lighting bakes for the Session scene, and the exposure environment's static/lightmap setup.
    /// A scene holds one set of baked lighting, so every bake keeps the exposure environment in it.
    /// The safe space is only included on request: its lights are set to Baked but are deliberately
    /// left unbaked for now, which makes Unity render them in realtime (the look the client approved).
    /// </summary>
    public static partial class SessionSceneBuilder
    {
        const string LightingSettingsPath = "Assets/_Project/Scenes/SessionLighting.lighting";
        const float ExposureLightmapScale = 0.5f; // 6 texels/m: enough for curb and fence contact shadows

        [MenuItem("TherapistVR/Bake Exposure Lighting")]
        static void BakeExposureLighting() => BakeSceneLighting(includeSafeSpace: false);

        [MenuItem("TherapistVR/Update Sky Reflections")]
        static void UpdateSkyReflections()
        {
            var scene = SceneManager.GetActiveScene();
            var envs = scene.GetRootGameObjects()
                .Where(g => g.name == "SafeSpace" || g.name == "Exposure")
                .Select(g => g.GetComponent<EnvironmentSettings>()).Where(e => e != null).ToList();
            foreach (var env in envs) AssignSkyReflection(env, env.name);
            var active = envs.FirstOrDefault(e => e.gameObject.activeSelf);
            if (active != null) active.Apply(null);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[TherapistVR] Sky reflections updated. Save the scene to keep them.");
        }

        /// <summary>
        /// Marks the exposure's fixed geometry static so it is batched into a few draw calls, and
        /// lightmaps the road, lot, curbs, fence and guardrail for baked bounce light. Trees (wind) and
        /// the car (moves) stay dynamic. Adds a reflection probe over the car's lane. Safe to re-run.
        /// </summary>
        static void PrepareExposureLighting(GameObject exposure)
        {
            const StaticEditorFlags batched = StaticEditorFlags.BatchingStatic | StaticEditorFlags.ReflectionProbeStatic;
            const StaticEditorFlags lightmapped = batched | StaticEditorFlags.ContributeGI;
            foreach (var group in new[] { "Ground", "Road", "ParkingArea", "Fence" })
            {
                var parent = exposure.transform.Find(group);
                if (parent == null) continue;
                foreach (var r in parent.GetComponentsInChildren<MeshRenderer>(true))
                {
                    // The 1.2 km ground and the thin paint lines would use lightmap space for no visible gain.
                    bool bake = group != "Ground" && r.name != "Paint";
                    GameObjectUtility.SetStaticEditorFlags(r.gameObject, bake ? lightmapped : batched);
                    r.scaleInLightmap = ExposureLightmapScale;
                    // Only broad surfaces get lightmaps. Long thin parts (curbs, fence rails, guardrail) are a
                    // texel or two wide at this density and baked dark; they still cast contact shadows into
                    // the bake but take their own ambient from the sky.
                    bool surface = r.name == "Road" || r.name == "Lot" || r.name == "Segment";
                    r.receiveGI = surface ? ReceiveGI.Lightmaps : ReceiveGI.LightProbes;
                }
            }

            var sun = exposure.transform.Find("Sun");
            if (sun != null && sun.TryGetComponent(out Light light)) light.lightmapBakeType = LightmapBakeType.Mixed;
            if (exposure.TryGetComponent(out EnvironmentSettings env))
                SetFields(env, new System.Collections.Generic.Dictionary<string, object>
                {
                    { "ambientFromSkybox", true },
                    // Merged when the exposure is first shown; the car and the wind-swayed trees stay separate.
                    { "staticGeometry", new[] { "Ground", "Road", "ParkingArea", "Fence" }
                        .Select(n => exposure.transform.Find(n)).Where(t => t != null).Select(t => (Object)t.gameObject).ToArray() },
                });

            // The car's paint and glass reflect the hilltop instead of only the sky.
            var old = exposure.transform.Find("RoadReflections");
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var probe = new GameObject("RoadReflections").AddComponent<ReflectionProbe>();
            probe.transform.SetParent(exposure.transform, false);
            probe.transform.localPosition = new Vector3(NearLaneX, 1.2f, 15f); // where the car usually stands
            probe.center = new Vector3(-3f, 4f, 35f);                         // box covers the lane out to 100 m and the lot
            probe.size = new Vector3(36f, 20f, 160f);
            probe.mode = ReflectionProbeMode.Baked;
            probe.resolution = 128;
            probe.hdr = false;
            probe.boxProjection = false;
        }

        /// <summary>
        /// Bakes the exposure environment, plus the safe space if asked. The baked ambient and default
        /// reflection come from the active sky: the safe space's when it is included (its look matters
        /// most), otherwise the exposure's. Active states are restored and the scene saved afterwards.
        /// </summary>
        static void BakeSceneLighting(bool includeSafeSpace)
        {
            var scene = SceneManager.GetActiveScene();
            var roots = scene.GetRootGameObjects();
            var safe = roots.FirstOrDefault(g => g.name == "SafeSpace");
            var exposure = roots.FirstOrDefault(g => g.name == "Exposure");
            if (safe == null || exposure == null)
            {
                Debug.LogError("[TherapistVR] Open the Session scene first.");
                return;
            }

            PrepareExposureLighting(exposure);
            AssignSkyReflection(safe.GetComponent<EnvironmentSettings>(), "SafeSpace");
            AssignSkyReflection(exposure.GetComponent<EnvironmentSettings>(), "Exposure");
            bool safeWasActive = safe.activeSelf, exposureWasActive = exposure.activeSelf;
            void Restore()
            {
                safe.SetActive(safeWasActive);
                exposure.SetActive(exposureWasActive);
                (safeWasActive ? safe : exposure).GetComponent<EnvironmentSettings>().Apply(null);
            }

            // Lights and renderers on inactive objects are left out of the bake.
            safe.SetActive(includeSafeSpace);
            exposure.SetActive(true);
            (includeSafeSpace ? safe : exposure).GetComponent<EnvironmentSettings>().Apply(null);
            Lightmapping.lightingSettings = SessionLightingSettings();

            void Completed()
            {
                Lightmapping.bakeCompleted -= Completed;
                Restore();
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                Debug.Log($"[TherapistVR] Lighting bake finished ({(includeSafeSpace ? "safe space + exposure" : "exposure")}); scene saved.");
            }
            Lightmapping.bakeCompleted += Completed;
            if (!Lightmapping.BakeAsync())
            {
                Lightmapping.bakeCompleted -= Completed;
                Restore();
                Debug.LogError("[TherapistVR] Lighting bake could not start.");
                return;
            }
            Debug.Log("[TherapistVR] Lighting bake started (see the progress bar in the bottom-right of the editor)");
        }

        /// <summary>
        /// Gives an environment its own reflection cubemap, made from its skybox the way Unity bakes
        /// reflection probes. Otherwise surfaces outside any probe reflect the scene's baked default
        /// reflection, i.e. whichever sky was active at bake time (the safe space's floor turned blue-ish
        /// after the exposure bake).
        /// </summary>
        static void AssignSkyReflection(EnvironmentSettings env, string name)
        {
            if (env == null) return;
            var sky = new SerializedObject(env).FindProperty("skybox").objectReferenceValue as Material;
            if (sky == null) return;

            string path = $"{TextureDir}/Sky/{name}_SkyReflection.exr";
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            var previousSky = RenderSettings.skybox;
            RenderSettings.skybox = sky;
            var probe = new GameObject("__SkyReflectionCapture") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<ReflectionProbe>();
            probe.transform.position = new Vector3(0f, 10000f, 0f);
            probe.mode = ReflectionProbeMode.Custom;
            probe.cullingMask = 0; // the sky alone
            probe.resolution = 128;
            probe.hdr = true;
            bool baked = Lightmapping.BakeReflectionProbe(probe, path);
            Object.DestroyImmediate(probe.gameObject);
            RenderSettings.skybox = previousSky;
            if (!baked)
            {
                Debug.LogWarning($"[TherapistVR] Could not bake the {name} sky reflection");
                return;
            }
            SetFields(env, new System.Collections.Generic.Dictionary<string, object> { { "reflection", AssetDatabase.LoadAssetAtPath<Cubemap>(path) } });
        }

        /// <summary>The scene's lightmapping settings, updated in place so the scene's reference stays valid.</summary>
        static LightingSettings SessionLightingSettings()
        {
            var settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(LightingSettingsPath);
            if (settings == null)
            {
                settings = new LightingSettings { name = "SessionLighting" };
                AssetDatabase.CreateAsset(settings, LightingSettingsPath);
            }
            settings.bakedGI = true;
            settings.realtimeGI = false;
            settings.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
            settings.lightmapResolution = 12f;
            settings.lightmapPadding = 4;
            settings.lightmapMaxSize = 1024;
            settings.directionalityMode = LightmapsMode.NonDirectional;
            settings.ao = true;
            settings.aoMaxDistance = 0.6f;
            settings.aoExponentIndirect = 1f;
            settings.aoExponentDirect = 0f;
            settings.directSampleCount = 32;
            settings.indirectSampleCount = 256;
            settings.environmentSampleCount = 128;
            settings.maxBounces = 2;
            settings.lightmapCompression = LightmapCompression.NormalQuality;
            settings.mixedBakeMode = MixedLightingMode.IndirectOnly; // the exposure sun keeps realtime direct light and shadows
            EditorUtility.SetDirty(settings);
            return settings;
        }
    }
}
