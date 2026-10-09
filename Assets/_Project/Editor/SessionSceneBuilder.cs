using System.Collections.Generic;
using System.IO;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace TherapistVR.Editor
{
    /// <summary>
    /// Generates Assets/_Project/Scenes/Session.unity from the VR template scene:
    /// keeps the XR rig, removes the template content, and builds the safe space,
    /// the outdoor exposure environment, the vehicle and the session systems.
    /// Re-running it overwrites the scene, so hand edits should go into this builder.
    /// </summary>
    public static partial class SessionSceneBuilder
    {
        const string TemplateScene = "Assets/Scenes/SampleScene.unity";
        const string ScenePath = "Assets/_Project/Scenes/Session.unity";
        const string MaterialDir = "Assets/_Project/Materials";
        const string TextureDir = "Assets/_Project/Textures";
        /// <summary>The fire and lamp are point lights; the template's Quest URP config disables them.</summary>
        static void EnableAdditionalLights()
        {
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                if (QualitySettings.GetRenderPipelineAssetAt(i) is not UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp) continue;
                var so = new SerializedObject(urp);
                so.FindProperty("m_AdditionalLightsRenderingMode").intValue = (int)UnityEngine.Rendering.Universal.LightRenderingMode.PerPixel;
                so.FindProperty("m_AdditionalLightsPerObjectLimit").intValue = 2;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        [MenuItem("TherapistVR/Build Session Scene")]
        static void BuildFromMenu()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) Build();
        }

        public static void Build()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            Directory.CreateDirectory(MaterialDir);
            Directory.CreateDirectory(TextureDir);
            AssetDatabase.DeleteAsset(ScenePath);
            AssetDatabase.CopyAsset(TemplateScene, ScenePath);
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            StripTemplate(scene);
            Lightmapping.lightingDataAsset = null;
            EnableAdditionalLights();

            var origin = Object.FindAnyObjectByType<XROrigin>();
            origin.name = "XR Origin";
            var locomotion = origin.transform.Find("Locomotion");
            if (locomotion != null) locomotion.gameObject.SetActive(false); // patient stays put

            var camera = origin.Camera;
            camera.nearClipPlane = 0.05f;
            var cameraData = camera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (cameraData != null) cameraData.renderPostProcessing = false;

            var safe = BuildSafeSpace(out var safeSpawn);
            var exposure = BuildExposure(out var exposureSpawn, out var vehicle);
            var fader = BuildFader(camera.transform);
            BuildSystems(safe, exposure, safeSpawn, exposureSpawn, origin, fader, vehicle);
            BuildControlPanel(origin);
            BuildHeadFade(origin, fader);

            // Editor view shows the safe space; SessionController drives this at runtime.
            exposure.SetActive(false);
            safe.GetComponent<EnvironmentSettings>().Apply(camera);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { MaterialDir }))
                EditorUtility.SetDirty(AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid)));
            AssetDatabase.SaveAssets(); // persist material tweaks made after SaveMaterial (tints, render queues)
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            Debug.Log($"[TherapistVR] Built {ScenePath}. Run TherapistVR > Bake Exposure Lighting next: a rebuild clears the bake.");
        }

        static void StripTemplate(UnityEngine.SceneManagement.Scene scene)
        {
            var remove = new HashSet<string> { "Interactables", "UI", "Environment", "Teleport Area Setup", "Lighting" };
            foreach (var root in scene.GetRootGameObjects())
                if (remove.Contains(root.name)) Object.DestroyImmediate(root);
        }

        // ------------------------------------------------------------------ Systems

        static ScreenFader BuildFader(Transform camera)
        {
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = "ScreenFader";
            Object.DestroyImmediate(sphere.GetComponent<Collider>());
            sphere.transform.SetParent(camera, false);
            sphere.transform.localScale = Vector3.one * 0.3f;
            var renderer = sphere.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sharedMaterial = SaveMaterial(new Material(Shader.Find("TherapistVR/Fade")) { name = "ScreenFade" });
            renderer.enabled = false; // ScreenFader drives this at runtime
            return sphere.AddComponent<ScreenFader>();
        }

        static void BuildSystems(GameObject safe, GameObject exposure, Transform safeSpawn, Transform exposureSpawn,
            XROrigin origin, ScreenFader fader, ExposureObject vehicle)
        {
            var go = new GameObject("Session");
            var timer = go.AddComponent<ExposureTimer>();
            var controller = go.AddComponent<SessionController>();
            go.AddComponent<PatientSafetyExit>();
            go.AddComponent<DebugKeyboardControls>();

            SetFields(controller, new Dictionary<string, object>
            {
                { "safeSpaceRoot", safe },
                { "exposureRoot", exposure },
                { "safeSpaceSpawn", safeSpawn },
                { "exposureSpawn", exposureSpawn },
                { "xrOrigin", origin },
                { "fader", fader },
                { "exposureObject", vehicle },
                { "timer", timer },
            });
        }

        // ------------------------------------------------------------------ Control panel

        static readonly Color PanelColor = new Color(0.09f, 0.11f, 0.13f, 0.94f);
        static readonly Color ButtonColor = new Color(0.22f, 0.27f, 0.32f, 1f);
        static readonly Color AccentColor = new Color(0.20f, 0.45f, 0.62f, 1f);
        static readonly Color EmergencyColor = new Color(0.78f, 0.16f, 0.16f, 1f);
        static readonly Color LabelColor = new Color(0.70f, 0.76f, 0.82f, 1f);

        /// <summary>World-space panel, 0.6 m wide, parented to the rig so it travels with the patient.</summary>
        static void BuildControlPanel(XROrigin origin)
        {
            var root = new GameObject("ControlPanel");
            root.transform.SetParent(origin.transform, false);

            var canvasGo = new GameObject("Panel", typeof(RectTransform));
            canvasGo.transform.SetParent(root.transform, false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = origin.Camera;
            canvasGo.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;
            canvasGo.AddComponent<TrackedDeviceGraphicRaycaster>();
            var rect = (RectTransform)canvasGo.transform;
            rect.sizeDelta = new Vector2(600f, 590f);
            rect.localScale = Vector3.one * 0.001f;

            var background = canvasGo.AddComponent<Image>();
            background.sprite = RoundedSprite();
            background.type = Image.Type.Sliced;
            background.color = PanelColor;

            var layout = canvasGo.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(24, 24, 20, 24);
            layout.spacing = 10f;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            Label(canvasGo.transform, "Therapist controls", 30, FontStyles.Bold, Color.white, 40f);
            var status = Label(canvasGo.transform, "", 18, FontStyles.Normal, LabelColor, 28f);

            Label(canvasGo.transform, "ENVIRONMENT", 15, FontStyles.Bold, LabelColor, 20f);
            var env = Row(canvasGo.transform, 56f);
            CommandButton(env, "Go to exposure", CommandType.GoToExposure, AccentColor);
            CommandButton(env, "Return to safe space", CommandType.ReturnToSafeSpace, AccentColor);

            Label(canvasGo.transform, "VEHICLE", 15, FontStyles.Bold, LabelColor, 20f);
            var visibility = Row(canvasGo.transform, 50f);
            CommandButton(visibility, "Show car", CommandType.ShowObject, ButtonColor);
            CommandButton(visibility, "Hide car", CommandType.HideObject, ButtonColor);
            var distances = Row(canvasGo.transform, 50f);
            foreach (var m in new[] { 5f, 10f, 20f, 30f, 50f, 100f })
                CommandButton(distances, $"{m:0} m", CommandType.SetDistance, ButtonColor, meters: m);

            Label(canvasGo.transform, "TIMER", 15, FontStyles.Bold, LabelColor, 20f);
            var timer = Row(canvasGo.transform, 50f);
            CommandButton(timer, "30 s", CommandType.StartTimer, ButtonColor, seconds: 30f);
            CommandButton(timer, "60 s", CommandType.StartTimer, ButtonColor, seconds: 60f);
            CommandButton(timer, "Stop", CommandType.StopTimer, ButtonColor);

            var emergency = Row(canvasGo.transform, 64f);
            CommandButton(emergency, "EMERGENCY RETURN", CommandType.EmergencyReturn, EmergencyColor, fontSize: 24);

            var panel = root.AddComponent<ControlPanel>();
            SetFields(panel, new Dictionary<string, object>
            {
                { "panel", canvasGo },
                { "status", status },
                { "startVisible", false },
            });
        }

        static TMP_Text Label(Transform parent, string text, float size, FontStyles style, Color color, float height)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.MidlineLeft;
            tmp.raycastTarget = false;
            go.AddComponent<LayoutElement>().preferredHeight = height;
            return tmp;
        }

        static Transform Row(Transform parent, float height)
        {
            var go = new GameObject("Row", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var layout = go.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 10f;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = true;
            go.AddComponent<LayoutElement>().preferredHeight = height;
            return go.transform;
        }

        static void CommandButton(Transform parent, string text, CommandType command, Color color,
            float meters = 0f, float seconds = 0f, float fontSize = 19f)
        {
            var go = new GameObject(text, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<Image>();
            image.sprite = RoundedSprite();
            image.type = Image.Type.Sliced;
            image.color = color;

            var button = go.AddComponent<Button>();
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
            colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
            colors.colorMultiplier = 1.2f;
            button.colors = colors;

            var label = new GameObject("Text", typeof(RectTransform));
            label.transform.SetParent(go.transform, false);
            var labelRect = (RectTransform)label.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
            var tmp = label.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = Color.white;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;

            var panelButton = go.AddComponent<PanelButton>();
            var so = new SerializedObject(panelButton);
            so.FindProperty("command").enumValueIndex = (int)command;
            so.FindProperty("meters").floatValue = meters;
            so.FindProperty("seconds").floatValue = seconds;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static Sprite RoundedSprite() => AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");

        // ------------------------------------------------------------------ Helpers

        static Transform Group(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        static GameObject Box(string name, Transform parent, Vector3 localPos, Vector3 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            return go;
        }

        static GameObject Place(string assetPath, Transform parent, Vector3 localPos, float yaw, float scale)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (asset == null)
            {
                Debug.LogWarning($"[TherapistVR] Missing asset {assetPath}");
                return null;
            }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.localScale = Vector3.one * scale;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
                r.shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }


        static Material Lit(string name, Color color, float smoothness)
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.enableInstancing = true;
            return SaveMaterial(mat);
        }

        static Material Unlit(string name, Color color)
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = name };
            mat.SetColor("_BaseColor", color);
            return SaveMaterial(mat);
        }

        static Material SoftSprite(string name, Color color, BlendMode src, BlendMode dst)
        {
            var mat = new Material(Shader.Find("TherapistVR/SoftSprite")) { name = name };
            mat.SetColor("_Color", color);
            mat.SetFloat("_SrcBlend", (float)src);
            mat.SetFloat("_DstBlend", (float)dst);
            mat.SetTexture("_MainTex", SoftCircleTexture());
            return SaveMaterial(mat);
        }

        /// <summary>Creates or overwrites a material asset, keeping its GUID stable across rebuilds.</summary>
        static Material SaveMaterial(Material mat)
        {
            string path = $"{MaterialDir}/{mat.name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                existing.shader = mat.shader;
                existing.CopyPropertiesFromMaterial(mat);
                existing.enableInstancing = mat.enableInstancing;
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        static Texture2D SoftCircleTexture()
        {
            string path = $"{TextureDir}/SoftCircle.png";
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f;
                float dy = (y + 0.5f) / size * 2f - 1f;
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                a = a * a * (3f - 2f * a);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static void SetFields(Object target, Dictionary<string, object> values)
        {
            var so = new SerializedObject(target);
            foreach (var kv in values)
            {
                var p = so.FindProperty(kv.Key);
                if (p == null)
                {
                    Debug.LogError($"[TherapistVR] {target.GetType().Name} has no field '{kv.Key}'");
                    continue;
                }
                switch (kv.Value)
                {
                    case null: p.objectReferenceValue = null; break;
                    case Object o: p.objectReferenceValue = o; break;
                    case Object[] objects:
                        p.arraySize = objects.Length;
                        for (int i = 0; i < objects.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = objects[i];
                        break;
                    case float f: p.floatValue = f; break;
                    case bool b: p.boolValue = b; break;
                    case Color c: p.colorValue = c; break;
                    case string s: p.stringValue = s; break;
                    default: Debug.LogError($"[TherapistVR] Unsupported value for {kv.Key}"); break;
                }
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
