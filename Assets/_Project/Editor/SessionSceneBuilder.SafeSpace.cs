using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace TherapistVR.Editor
{
    /// <summary>
    /// Safe space: the Modern Loft Interior demo room, re-arranged around a fireplace feature
    /// wall and lit for a warm evening with baked lighting (see <see cref="BakeLighting"/>).
    /// Loft coordinates are kept as-is (the room spans roughly x 6.6–14, z 2.6–13.4).
    /// </summary>
    public static partial class SessionSceneBuilder
    {
        const string LoftFolder = "Assets/Modern Loft Interior";
        const string LoftScene = LoftFolder + "/Scene/Demo.unity";
        const string SunsetHdri = TextureDir + "/Sky/lakes_2k.hdr";

        // Demo-scene objects we don't want: demo camera/terrain/water, outdoor loungers,
        // the TV corner (replaced by the fireplace wall), and lighting we replace with our own.
        static readonly HashSet<string> LoftExcluded = new HashSet<string>
        {
            "Camera", "Terrain", "WaterProDaytime", "Directional Light", "Reflection Probe", "Reflection Probe (1)",
            "TV", "TV Remote", "Dvd", "Cabinet 2", "Vase 5", "Spheres", "Switch",
        };

        // Fireplace feature wall on the lounge's east wall (inner face at x = 11.9), facing the L-sofa,
        // with the south glass doors beside it. Full height up to the ceiling (y = 4.7).
        const float WallFaceX = 11.9f;
        const float FireplaceZ = 10.35f;
        const float FeatureWallDepth = 0.35f;
        const float FeatureWallFront = WallFaceX - FeatureWallDepth;
        const float FeatureWallWidth = 2.6f;
        const float FeatureWallHeight = 4.7f;
        const float FireplaceScale = 1.6f;
        const float FireplaceCentreY = 0.65f;
        const float TvScale = 1.6f;      // ~1.6 m wide screen
        const float TvCentreY = 2.05f;   // leaves a gap above the fireplace

        static GameObject BuildSafeSpace(out Transform spawn)
        {
            EnsureLightmapUVs(LoftFolder);
            StandardToUrpConverter.ConvertFolder(LoftFolder);

            var root = new GameObject("SafeSpace");
            ImportLoft(root.transform);
            WarmBakedLights(root.transform); // before adding our own fire lights

            var feature = Group("FireplaceWall", root.transform);
            var concrete = LitTextured("Concrete_Feature", LoftFolder + "/Textures/wall material 3.png",
                LoftFolder + "/Textures/wall material 3 N.png", new Vector2(1.3f, 2.35f), 0.15f);
            var wall = Box("FeatureWall", feature, new Vector3(WallFaceX - FeatureWallDepth / 2f, FeatureWallHeight / 2f, FireplaceZ),
                new Vector3(FeatureWallDepth, FeatureWallHeight, FeatureWallWidth), concrete);
            MarkLightmapStatic(wall);

            // Mount the pack's fireplace on the feature wall, larger, facing into the lounge (-X).
            var fireplace = root.transform.Find("Fireplace");
            fireplace.SetPositionAndRotation(new Vector3(FeatureWallFront - 0.05f, FireplaceCentreY, FireplaceZ), Quaternion.Euler(0f, 90f, 0f));
            fireplace.localScale = Vector3.one * FireplaceScale;
            AnimateFlames(fireplace.GetComponent<MeshRenderer>());
            BuildFireAudio(feature, new Vector3(FeatureWallFront - 0.1f, FireplaceCentreY, FireplaceZ));
            // Lights sit low and forward of the glass so it doesn't show them as a bright hotspot.
            BuildFireLights(feature, new Vector3(FeatureWallFront - 0.9f, 0.35f, FireplaceZ));
            var glass = AssetDatabase.LoadAssetAtPath<Material>(LoftFolder + "/Models/Materials/fireplace glass.mat");
            if (glass != null)
            {
                glass.SetFloat("_Smoothness", 0.55f);
                EditorUtility.SetDirty(glass);
            }

            // Big wall-mounted TV above the fireplace (the pack's TV, enlarged).
            AddLoftPropCentered(feature, "TV", new Vector3(FeatureWallFront, TvCentreY, FireplaceZ), 270f, TvScale);

            // Frame the fire.
            MoveTo(root, "Plant 1", new Vector3(11.4f, 0f, 8.6f));
            MoveTo(root, "Vase 3", new Vector3(11.5f, 0f, 12.95f));

            // Extra decor.
            AddLoftProp(root.transform, "Picture 1", new Vector3(6.69f, 1.81f, 10.0f), 90f); // lounge west wall

            BuildDeck(root.transform);

            AddSunsetSun(root.transform);

            var probe = new GameObject("ReflectionProbe").AddComponent<ReflectionProbe>();
            probe.transform.SetParent(root.transform, false);
            probe.transform.position = new Vector3(9.3f, 2.6f, 8.0f);
            probe.mode = ReflectionProbeMode.Baked;
            probe.size = new Vector3(5.4f, 5.3f, 10.8f);
            probe.boxProjection = true;
            probe.resolution = 128;

            AddEnvironmentColliders(root.transform);
            spawn = BuildSeats(root.transform);

            var env = root.AddComponent<EnvironmentSettings>();
            SetFields(env, new Dictionary<string, object>
            {
                { "skybox", SunsetSkybox() },
                { "background", new Color(0.05f, 0.04f, 0.04f) },
                { "ambientSky", new Color(0.30f, 0.26f, 0.24f) },
                { "ambientEquator", new Color(0.24f, 0.19f, 0.15f) },
                { "ambientGround", new Color(0.10f, 0.08f, 0.06f) },
                { "fog", false },
            });
            return root;
        }

        /// <summary>
        /// Horizon-style sit points: glowing markers the patient points at and selects to fade to
        /// that spot. Returns the default seat (the sofa facing the fire).
        /// </summary>
        static Transform BuildSeats(Transform root)
        {
            var seats = Group("Seats", root);
            var sofa = Seat(seats, "Fireplace sofa", new Vector3(8.15f, 0f, 10.4f), 90f, markerHeight: 0.5f);
            Seat(seats, "Window", new Vector3(9.4f, 0f, 12.1f), 0f, markerHeight: 0.03f);
            var mezzanine = Seat(seats, "Mezzanine", new Vector3(8.1f, 2.9f, 5.95f), 35f, markerHeight: 0.03f);
            // Its ring is on the mezzanine floor (invisible from below), so float the chair icon just past
            // the railing where the lounge can see and point at it.
            mezzanine.Find("Marker/Icon").position = new Vector3(8.1f, 3.55f, 6.7f);
            return sofa;
        }

        // ------------------------------------------------------------------ Colliders & head fade

        const string EnvironmentLayer = "Environment";

        // The room's opaque shell: things the head shouldn't pass through and pointer rays shouldn't pierce.
        // Glass (railings, glass doors, windows) deliberately has no colliders so patients can point through
        // it like they can see through it; the drop past the mezzanine railing is caught by the floor check
        // in HeadProximityFade instead.
        static readonly string[] ShellObjects =
        {
            "Wall 1", "Wall 2", "Wall 3", "Wall 4", "Wall 5", "Floor", "Floor structure", "Ceiling", "Stairs",
            "Door", "Door (1)", "Entrance door", "FireplaceWall", "Deck/DeckFloor",
        };

        static void AddEnvironmentColliders(Transform root)
        {
            int layer = EnsureLayer(EnvironmentLayer);
            foreach (var name in ShellObjects)
            {
                var t = root.Find(name);
                if (t == null)
                {
                    Debug.LogWarning($"[TherapistVR] Shell object '{name}' not found for colliders");
                    continue;
                }
                foreach (var mf in t.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null) continue;
                    if (mf.GetComponent<Collider>() == null) mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                    mf.gameObject.layer = layer;
                }
            }
        }

        static void BuildHeadFade(Unity.XR.CoreUtils.XROrigin origin, ScreenFader fader)
        {
            var fade = GameObject.Find("Session").AddComponent<HeadProximityFade>();
            var so = new SerializedObject(fade);
            so.FindProperty("fader").objectReferenceValue = fader;
            so.FindProperty("head").objectReferenceValue = origin.Camera.transform;
            so.FindProperty("obstacles").intValue = 1 << LayerMask.NameToLayer(EnvironmentLayer);
            so.FindProperty("activeWith").objectReferenceValue = GameObject.Find("SafeSpace");
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>Returns the index of a user layer, creating it in the first free slot if needed.</summary>
        static int EnsureLayer(string name)
        {
            int existing = LayerMask.NameToLayer(name);
            if (existing >= 0) return existing;

            var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tagManager.FindProperty("layers");
            for (int i = 8; i < layers.arraySize; i++)
            {
                var slot = layers.GetArrayElementAtIndex(i);
                if (!string.IsNullOrEmpty(slot.stringValue)) continue;
                slot.stringValue = name;
                tagManager.ApplyModifiedPropertiesWithoutUndo();
                return i;
            }
            Debug.LogError($"[TherapistVR] No free layer slot for '{name}'");
            return 0;
        }

        /// <summary>
        /// Wooden deck outside the south glass doors (the demo's deck chairs already sit there), so the
        /// foreground outside is real geometry and the HDRI photo only has to provide the distance.
        /// </summary>
        static void BuildDeck(Transform root)
        {
            var deck = Group("Deck", root);
            var wood = LitTextured("Deck_Wood", LoftFolder + "/Textures/floor.png", LoftFolder + "/Textures/floor N.png",
                new Vector2(3f, 2f), 0.2f);
            MarkLightmapStatic(Box("DeckFloor", deck, new Vector3(9.3f, -0.1f, 15.6f), new Vector3(6.2f, 0.2f, 4.4f), wood));
            // The fence pivot is at its centre (1.14 m tall).
            AddLoftProp(deck, "Fence", new Vector3(7.95f, 0.57f, 17.75f), 0f);
            AddLoftProp(deck, "Fence", new Vector3(10.6f, 0.57f, 17.75f), 0f);

            // The demo's deck chairs stood on sloped terrain; lift them (and their cushions) onto the deck.
            var loft = root.gameObject;
            Nudge(loft, "Deckchair", 0.1f);
            Nudge(loft, "Pillow 3 (5)", 0.1f);
            Nudge(loft, "Deckchair (1)", 0.2f);
            Nudge(loft, "Pillow 2 (2)", 0.2f);
        }

        static void Nudge(GameObject root, string name, float up)
        {
            var t = root.transform.Find(name);
            if (t != null) t.position += Vector3.up * up;
        }

        static Transform Seat(Transform parent, string seatName, Vector3 position, float yaw, float markerHeight)
        {
            var go = new GameObject($"Seat - {seatName}");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));

            var marker = Group("Marker", go.transform);
            marker.localPosition = new Vector3(0f, markerHeight, 0f);

            // Soft glowing ring on the floor / cushion.
            var ring = MarkerQuad("Ring", marker, SeatMaterial("Seat_Ring", RingTexture()), 0.6f);
            ring.localRotation = Quaternion.Euler(90f, 0f, 0f);
            ring.gameObject.AddComponent<SphereCollider>().radius = 0.55f;

            // Small chair icon floating above it; SeatPoint turns it to face the viewer.
            var icon = MarkerQuad("Icon", marker, SeatMaterial("Seat_Icon", ChairIconTexture()), 0.22f);
            icon.localPosition = new Vector3(0f, 0.55f, 0f);
            icon.gameObject.AddComponent<SphereCollider>().radius = 0.9f;

            go.AddComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRSimpleInteractable>();
            var seat = go.AddComponent<SeatPoint>();
            SetFields(seat, new Dictionary<string, object>
            {
                { "seatName", seatName },
                { "marker", marker },
                { "icon", icon },
            });
            return go.transform;
        }

        static Transform MarkerQuad(string name, Transform parent, Material mat, float size)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = name;
            Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.transform.SetParent(parent, false);
            quad.transform.localScale = Vector3.one * size;
            var renderer = quad.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return quad.transform;
        }

        static Material SeatMaterial(string name, Texture2D texture)
        {
            var mat = SoftSprite(name, Color.white, BlendMode.SrcAlpha, BlendMode.One);
            mat.SetTexture("_MainTex", texture);
            return mat;
        }

        static Texture2D RingTexture() => GenerateTexture("SeatRing", 128, (x, y) =>
        {
            float r = Mathf.Sqrt(x * x + y * y);                                  // 0 centre .. 1 edge
            float ring = Mathf.Clamp01(1f - Mathf.Abs(r - 0.78f) / 0.12f);        // bright band
            float glow = Mathf.Clamp01(1f - r) * 0.25f;                           // faint fill
            return Mathf.Max(ring * ring * (3f - 2f * ring), glow);
        });

        /// <summary>A simple armchair silhouette (seat, back, armrests, legs) with soft edges.</summary>
        static Texture2D ChairIconTexture() => GenerateTexture("SeatIcon", 128, (x, y) =>
        {
            float Box(float cx, float cy, float hw, float hh) =>
                Mathf.Clamp01((Mathf.Min(hw - Mathf.Abs(x - cx), hh - Mathf.Abs(y - cy))) * 40f + 0.5f);
            float a = Box(0f, 0.45f, 0.42f, 0.32f);            // backrest
            a = Mathf.Max(a, Box(0f, -0.12f, 0.62f, 0.12f));    // seat
            a = Mathf.Max(a, Box(-0.62f, 0.02f, 0.1f, 0.3f));   // left arm
            a = Mathf.Max(a, Box(0.62f, 0.02f, 0.1f, 0.3f));    // right arm
            a = Mathf.Max(a, Box(-0.5f, -0.42f, 0.07f, 0.2f));  // left leg
            a = Mathf.Max(a, Box(0.5f, -0.42f, 0.07f, 0.2f));   // right leg
            return a;
        });

        /// <summary>Writes a white texture whose alpha is <paramref name="alpha"/>(x, y) over [-1, 1]², once.</summary>
        static Texture2D GenerateTexture(string name, int size, System.Func<float, float, float> alpha)
        {
            string path = $"{TextureDir}/{name}.png";
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int py = 0; py < size; py++)
            for (int px = 0; px < size; px++)
            {
                float x = (px + 0.5f) / size * 2f - 1f;
                float y = (py + 0.5f) / size * 2f - 1f;
                tex.SetPixel(px, py, new Color(1f, 1f, 1f, alpha(x, y)));
            }
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>Moves the loft demo scene's objects (minus exclusions) into the session scene.</summary>
        static void ImportLoft(Transform parent)
        {
            var session = parent.gameObject.scene;
            var demo = EditorSceneManager.OpenScene(LoftScene, OpenSceneMode.Additive);
            foreach (var go in demo.GetRootGameObjects())
            {
                if (LoftExcluded.Contains(go.name)) continue;
                EditorSceneManager.MoveGameObjectToScene(go, session);
                go.transform.SetParent(parent, true);
            }
            // Close without saving: the demo scene asset on disk is untouched.
            EditorSceneManager.CloseScene(demo, true);
        }

        static void MoveTo(GameObject root, string name, Vector3 position)
        {
            var t = root.transform.Find(name);
            if (t == null)
            {
                Debug.LogWarning($"[TherapistVR] Loft object '{name}' not found");
                return;
            }
            t.position = position;
        }

        /// <summary>Adds another instance of a loft prefab, lightmap-static like the rest of the room.</summary>
        static void AddLoftProp(Transform parent, string prefab, Vector3 position, float yaw)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"{LoftFolder}/Prefabs/{prefab}.prefab");
            if (asset == null)
            {
                Debug.LogWarning($"[TherapistVR] Loft prefab '{prefab}' not found");
                return;
            }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            foreach (var t in go.GetComponentsInChildren<Transform>())
                MarkLightmapStatic(t.gameObject);
        }

        /// <summary>
        /// Like <see cref="AddLoftProp"/>, but scaled and positioned by its visual centre, for props
        /// whose pivot isn't where you'd expect. X is the back of the prop (touching the wall behind it).
        /// </summary>
        static void AddLoftPropCentered(Transform parent, string prefab, Vector3 wallCentre, float yaw, float scale)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"{LoftFolder}/Prefabs/{prefab}.prefab");
            if (asset == null)
            {
                Debug.LogWarning($"[TherapistVR] Loft prefab '{prefab}' not found");
                return;
            }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, yaw, 0f));
            go.transform.localScale = Vector3.one * scale;

            var renderers = go.GetComponentsInChildren<Renderer>();
            var bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            // Put the bounds' back face (max X, the wall side) on the wall and centre it in Y/Z.
            var offset = new Vector3(wallCentre.x - bounds.max.x, wallCentre.y - bounds.center.y, wallCentre.z - bounds.center.z);
            go.transform.position += offset;

            foreach (var t in go.GetComponentsInChildren<Transform>())
                MarkLightmapStatic(t.gameObject);
        }

        /// <summary>The demo's realtime spotlights become warm, dimmer baked lights (free on Quest).</summary>
        static void WarmBakedLights(Transform root)
        {
            foreach (var light in root.GetComponentsInChildren<Light>(true))
            {
                light.lightmapBakeType = LightmapBakeType.Baked;
                light.color = new Color(1f, 0.80f, 0.60f);
                light.intensity *= 0.55f;
                light.shadows = LightShadows.Soft;
            }
        }

        /// <summary>Low evening sun coming in through the glass doors at the south end.</summary>
        static void AddSunsetSun(Transform root)
        {
            var sun = new GameObject("SunsetSun").AddComponent<Light>();
            sun.transform.SetParent(root, false);
            sun.transform.rotation = Quaternion.Euler(12f, 160f, 0f);
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.62f, 0.38f);
            sun.intensity = 1.1f;
            sun.shadows = LightShadows.Soft;
            sun.lightmapBakeType = LightmapBakeType.Baked;
        }

        static void BuildFireLights(Transform parent, Vector3 position)
        {
            // Baked glow so the room is lit warmly by the fire...
            var glow = new GameObject("FireGlow_Baked").AddComponent<Light>();
            glow.transform.SetParent(parent, false);
            glow.transform.position = position;
            glow.type = LightType.Point;
            glow.lightmapBakeType = LightmapBakeType.Baked;
            glow.color = new Color(1f, 0.55f, 0.25f);
            glow.range = 6f;
            glow.intensity = 2.2f;
            glow.shadows = LightShadows.Soft;

            // ...plus a small realtime light that flickers on top of it.
            var flicker = new GameObject("FireFlicker").AddComponent<Light>();
            flicker.transform.SetParent(parent, false);
            flicker.transform.position = position;
            flicker.type = LightType.Point;
            flicker.lightmapBakeType = LightmapBakeType.Realtime;
            flicker.color = new Color(1f, 0.58f, 0.28f);
            flicker.range = 4f;
            flicker.intensity = 0.8f;
            flicker.shadows = LightShadows.None;
            var fireFlicker = flicker.gameObject.AddComponent<FireFlicker>();
            SetFields(fireFlicker, new Dictionary<string, object>
            {
                { "baseIntensity", 0.8f },
                { "intensityVariation", 0.35f },
            });
        }

        /// <summary>
        /// Swaps the fireplace's static flame photo (submesh 0) for our animated-flames material,
        /// using a copy so the vendor material stays untouched.
        /// </summary>
        static void AnimateFlames(MeshRenderer fireplace)
        {
            var mats = fireplace.sharedMaterials;
            var photo = mats[0].GetTexture("_BaseMap");
            var flames = new Material(Shader.Find("TherapistVR/AnimatedFlames")) { name = "Fireplace_AnimatedFlames" };
            flames.SetTexture("_BaseMap", photo);
            flames.SetVector("_FlameRect", new Vector4(0.18f, 0.66f, 0.83f, 0.84f)); // flame area of fireplace.png
            mats[0] = SaveMaterial(flames);
            fireplace.sharedMaterials = mats;
        }

        static void BuildFireAudio(Transform parent, Vector3 position)
        {
            var go = new GameObject("FireplaceAudio");
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            go.AddComponent<AudioSource>();
            go.AddComponent<FireplaceAudio>();
        }

        /// <summary>Poly Haven "Lakes" sunset HDRI (CC0) as the view through the loft's windows.</summary>
        static Material SunsetSkybox()
        {
            var hdri = AssetDatabase.LoadAssetAtPath<Texture>(SunsetHdri);
            if (hdri == null)
            {
                Debug.LogWarning($"[TherapistVR] {SunsetHdri} not found; the safe space will have no sky outside the windows.");
                return null;
            }
            if (AssetImporter.GetAtPath(SunsetHdri) is TextureImporter importer)
            {
                var android = importer.GetPlatformTextureSettings("Android");
                if (!android.overridden)
                {
                    android.overridden = true;
                    android.maxTextureSize = 2048;
                    android.format = TextureImporterFormat.RGB9E5; // compact HDR format supported on Quest
                    importer.SetPlatformTextureSettings(android);
                    importer.mipmapEnabled = false;
                    importer.wrapModeU = TextureWrapMode.Repeat;
                    importer.wrapModeV = TextureWrapMode.Clamp;
                    importer.SaveAndReimport();
                }
            }
            var mat = new Material(Shader.Find("Skybox/Panoramic")) { name = "Sky_Sunset" };
            mat.SetTexture("_MainTex", hdri);
            mat.SetFloat("_Exposure", 0.8f);
            mat.SetFloat("_Rotation", 180f);
            return SaveMaterial(mat);
        }

        static Material LitTextured(string name, string albedo, string normal, Vector2 tiling, float smoothness)
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(albedo));
            mat.SetTextureScale("_BaseMap", tiling);
            var normalMap = string.IsNullOrEmpty(normal) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(normal);
            if (normalMap != null)
            {
                mat.SetTexture("_BumpMap", normalMap);
                mat.EnableKeyword("_NORMALMAP");
            }
            mat.SetFloat("_Smoothness", smoothness);
            mat.enableInstancing = true;
            return SaveMaterial(mat);
        }

        static void MarkLightmapStatic(GameObject go) =>
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ContributeGI | StaticEditorFlags.ReflectionProbeStatic);

        /// <summary>Baked lighting needs a second UV set; the loft models ship without one.</summary>
        static void EnsureLightmapUVs(string folder)
        {
            var paths = AssetDatabase.FindAssets("t:Model", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath);
            foreach (var path in paths)
            {
                if (AssetImporter.GetAtPath(path) is ModelImporter importer && !importer.generateSecondaryUV)
                {
                    importer.generateSecondaryUV = true;
                    importer.SaveAndReimport();
                }
            }
        }

        // ------------------------------------------------------------------ Lighting bake

        [MenuItem("TherapistVR/Bake Safe Space Lighting")]
        public static void BakeLighting()
        {
            var settings = new LightingSettings
            {
                name = "SessionLighting",
                bakedGI = true,
                realtimeGI = false,
                lightmapper = LightingSettings.Lightmapper.ProgressiveGPU,
                lightmapResolution = 12f,
                lightmapPadding = 4,
                lightmapMaxSize = 1024,
                directionalityMode = LightmapsMode.NonDirectional,
                ao = true,
                aoMaxDistance = 0.6f,
                aoExponentIndirect = 1f,
                aoExponentDirect = 0f,
                directSampleCount = 32,
                indirectSampleCount = 256,
                environmentSampleCount = 128,
                maxBounces = 2,
                lightmapCompression = LightmapCompression.NormalQuality,
                mixedBakeMode = MixedLightingMode.IndirectOnly,
            };
            string path = "Assets/_Project/Scenes/SessionLighting.lighting";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(settings, path);
            Lightmapping.lightingSettings = settings;
            Lightmapping.BakeAsync();
            Debug.Log("[TherapistVR] Lighting bake started (see the progress bar in the bottom-right of the editor)");
        }
    }
}
