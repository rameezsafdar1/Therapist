using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace TherapistVR.Editor
{
    /// <summary>
    /// Exposure environment: a hilltop overlook at golden hour, modelled on the client's reference.
    /// The patient stands at the edge of a small asphalt parking area beside a two-lane road that runs
    /// straight ahead (+Z) for ~120 m — the car is placed along it at exact distances — then bends away.
    /// To the right, past a wooden fence, the hilltop ends and the HDRI's valley shows below.
    /// Lighting is realtime (sun + shadows), so it never interferes with the safe space's baked lighting.
    /// Everything is built in local coordinates under a root placed at <see cref="ExposureOffset"/>.
    /// </summary>
    public static partial class SessionSceneBuilder
    {
        static readonly Vector3 ExposureOffset = new Vector3(500f, 0f, 0f);

        const string HillsHdri = TextureDir + "/Sky/hilly_terrain_01_4k.hdr";
        const string GroundTextures = TextureDir + "/Ground/";
        // Generic Passenger Car Pack: all ten cars live in one FBX, laid out in a showroom circle.
        const string CarPack = "Assets/3D/generic-passenger-car-pack/";
        const string CarModel = CarPack + "source/fab.fbx";
        const string CarName = "Wagon";              // body object "<CarName> Body"; textures "<CarName>_Metallic" etc.
        const string CarPaint = "WagonBlue";         // albedo texture for the body
        const string CarWheels = "Wheel_A";          // wheel texture set for this car
        const float CarFrontYaw = 0f;                // yaw that makes the car face +Z once its showroom yaw is removed
        const string TreePrefabs = "Assets/Tree_Packs/URP_Tree_Pack/Prefabs/URP_Tree_";

        // Layout (local metres).
        const float RoadHalfWidth = 3.5f;
        const float RoadStraightEnd = 120f;
        const float HilltopEdgeX = 12f;       // ground stops here; the HDRI valley is beyond
        const float PatientX = -5.5f;         // on the parking area, 2 m from the road edge
        const float NearLaneX = -1.75f;       // lane nearest the patient; the car sits here

        // Golden-hour sun as it appears in the HDRI: behind-right of the patient, low.
        const float SunAzimuth = 135f;
        const float SunElevation = 9f;

        static GameObject BuildExposure(out Transform spawn, out ExposureObject vehicle)
        {
            EnableMainLightShadows();

            var root = new GameObject("Exposure");
            root.transform.position = ExposureOffset;

            var grass = LitTextured("Ground_Grass", GroundTextures + "leafy_grass_diff_2k.jpg", GroundTextures + "leafy_grass_nor_gl_2k.jpg", new Vector2(240f, 240f), 0.05f);
            grass.SetColor("_BaseColor", new Color(0.72f, 0.95f, 0.6f)); // push the photo towards the lush green of the HDRI hilltop
            TintTreeLeaves(new Color(0.72f, 0.85f, 0.68f));
            var roadAsphalt = LitTextured("Road_Asphalt", GroundTextures + "asphalt_02_diff_2k.jpg", GroundTextures + "asphalt_02_nor_gl_2k.jpg", new Vector2(1.75f, 37f), 0.2f);
            var lotAsphalt = LitTextured("Parking_Asphalt", GroundTextures + "asphalt_02_diff_2k.jpg", GroundTextures + "asphalt_02_nor_gl_2k.jpg", new Vector2(3.2f, 12f), 0.2f);
            var bendAsphalt = LitTextured("Bend_Asphalt", GroundTextures + "asphalt_02_diff_2k.jpg", GroundTextures + "asphalt_02_nor_gl_2k.jpg", new Vector2(1.75f, 1.6f), 0.2f);
            var concrete = LitTextured("Curb_Concrete", GroundTextures + "concrete_floor_02_diff_1k.jpg", GroundTextures + "concrete_floor_02_nor_gl_1k.jpg", new Vector2(10f, 0.2f), 0.1f);
            var wood = LitTextured("Fence_Wood", GroundTextures + "weathered_brown_planks_diff_1k.jpg", GroundTextures + "weathered_brown_planks_nor_gl_1k.jpg", new Vector2(1f, 0.25f), 0.1f);
            var white = Lit("Paint_White", new Color(0.85f, 0.85f, 0.82f), 0.3f);
            var yellow = Lit("Paint_Yellow", new Color(0.85f, 0.65f, 0.15f), 0.3f);
            var steel = Lit("Guardrail_Steel", new Color(0.62f, 0.63f, 0.64f), 0.55f);
            steel.SetFloat("_Metallic", 0.8f);

            // Ground: hilltop (ends at the valley edge on the right), fogged out to the horizon elsewhere.
            var ground = Group("Ground", root.transform);
            float groundLeft = -600f, groundRight = HilltopEdgeX;
            Surface("Hilltop", ground, (groundLeft + groundRight) / 2f, 150f, groundRight - groundLeft, 1200f, grass, top: -0.02f);

            // Road: straight section, then a bend to the left (away from the valley).
            var road = Group("Road", root.transform);
            Surface("Road", road, 0f, (RoadStraightEnd - 30f) / 2f, RoadHalfWidth * 2f, RoadStraightEnd + 30f, roadAsphalt);
            Line(road, white, -RoadHalfWidth + 0.2f, -30f, RoadStraightEnd, 0.15f);             // edge lines
            Line(road, white, RoadHalfWidth - 0.2f, -30f, RoadStraightEnd, 0.15f);
            Line(road, yellow, -0.12f, -30f, RoadStraightEnd, 0.1f);                            // double yellow
            Line(road, yellow, 0.12f, -30f, RoadStraightEnd, 0.1f);
            BuildBend(road, bendAsphalt, steel, white, yellow);

            // Overlook parking area on the patient's side, with bays along its far edge.
            var lot = Group("ParkingArea", root.transform);
            float lotLeft = -16f, lotStart = -8f, lotEnd = 34f;
            Surface("Lot", lot, (lotLeft - RoadHalfWidth) / 2f, (lotStart + lotEnd) / 2f, -RoadHalfWidth - lotLeft, lotEnd - lotStart, lotAsphalt);
            for (float z = lotStart + 2f; z <= lotEnd - 2f; z += 2.7f)
                Paint(lot, white, new Vector3(lotLeft + 2.9f, 0f, z), new Vector3(5f, 0.012f, 0.12f));      // bay dividers
            Paint(lot, white, new Vector3(lotLeft + 5.4f, 0f, (lotStart + lotEnd) / 2f), new Vector3(0.12f, 0.012f, lotEnd - lotStart - 3f));
            Curb(lot, concrete, new Vector3(lotLeft - 0.12f, 0f, (lotStart + lotEnd) / 2f), new Vector3(0.25f, 0.15f, lotEnd - lotStart));
            Curb(lot, concrete, new Vector3((lotLeft - RoadHalfWidth) / 2f, 0f, lotEnd + 0.12f), new Vector3(-RoadHalfWidth - lotLeft, 0.15f, 0.25f));
            Curb(lot, concrete, new Vector3((lotLeft - RoadHalfWidth) / 2f, 0f, lotStart - 0.12f), new Vector3(-RoadHalfWidth - lotLeft, 0.15f, 0.25f));
            Curb(road, concrete, new Vector3(RoadHalfWidth + 0.12f, 0f, (RoadStraightEnd - 30f) / 2f), new Vector3(0.25f, 0.15f, RoadStraightEnd + 30f));

            // Weathered post-and-rail fence along the hilltop edge, overlooking the valley.
            BuildFence(Group("Fence", root.transform), wood, x: HilltopEdgeX - 2f, fromZ: -40f, toZ: RoadStraightEnd + 10f);

            BuildTrees(Group("Trees", root.transform));

            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.transform.SetParent(root.transform, false);
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.86f, 0.68f);
            sun.intensity = 1.35f;
            sun.shadows = LightShadows.Hard;
            sun.shadowStrength = 0.85f;
            sun.lightmapBakeType = LightmapBakeType.Realtime;
            Vector3 toSun = Quaternion.Euler(-SunElevation, SunAzimuth, 0f) * Vector3.forward;
            sun.transform.rotation = Quaternion.LookRotation(-toSun);

            spawn = Group("PatientSpawn", root.transform);
            spawn.localPosition = new Vector3(PatientX, 0f, 0f);

            vehicle = BuildVehicle(root.transform, spawn);

            var env = root.AddComponent<EnvironmentSettings>();
            SetFields(env, new Dictionary<string, object>
            {
                { "skybox", HillsSkybox() },
                { "sun", sun },
                { "ambientSky", new Color(0.52f, 0.62f, 0.78f) },
                { "ambientEquator", new Color(0.62f, 0.60f, 0.54f) },
                { "ambientGround", new Color(0.24f, 0.28f, 0.17f) },
                { "fog", true },
                { "fogColor", new Color(0.74f, 0.78f, 0.82f) },
                { "fogStart", 70f },
                { "fogEnd", 480f },
            });
            return root;
        }

        // ------------------------------------------------------------------ Road bend & guardrail

        /// <summary>Curves the road to the left after the straight, with a guardrail on the outside.</summary>
        static void BuildBend(Transform parent, Material asphalt, Material steel, Material white, Material yellow)
        {
            const float radius = BendRadius, degrees = BendDegrees, step = 5f;
            var centre = new Vector3(-radius, 0f, RoadStraightEnd);
            var bend = Group("Bend", parent);
            for (float a = 0f; a < degrees; a += step)
            {
                float mid = (a + step / 2f) * Mathf.Deg2Rad;
                // offset = road-local X (positive = right of the driving direction = outside of this left bend).
                Vector3 PointAt(float offset) => centre + new Vector3((radius + offset) * Mathf.Cos(mid), 0f, (radius + offset) * Mathf.Sin(mid));
                var rot = Quaternion.Euler(0f, -(a + step / 2f), 0f);
                float len = radius * step * Mathf.Deg2Rad + 0.3f;

                var seg = Surface("Segment", bend, 0f, 0f, RoadHalfWidth * 2f, len, asphalt);
                seg.transform.localPosition = new Vector3(PointAt(0f).x, seg.transform.localPosition.y, PointAt(0f).z);
                seg.transform.localRotation = rot;
                foreach (var (offset, mat, width) in new[] { (-RoadHalfWidth + 0.2f, white, 0.15f), (RoadHalfWidth - 0.2f, white, 0.15f), (-0.12f, yellow, 0.1f), (0.12f, yellow, 0.1f) })
                {
                    var p = PointAt(offset);
                    var line = Paint(bend, mat, new Vector3(p.x, 0f, p.z), new Vector3(width, 0.012f, len * (radius + offset) / radius));
                    line.transform.localRotation = rot;
                }

                // Guardrail on the outside of the bend (right side of the road).
                var rail = PointAt(RoadHalfWidth + 0.8f);
                var beam = Box("GuardrailBeam", bend, new Vector3(rail.x, 0.6f, rail.z), new Vector3(0.08f, 0.32f, len * (radius + RoadHalfWidth + 0.8f) / radius), steel);
                beam.transform.localRotation = rot;
                SetCastShadows(beam);
                var post = Box("GuardrailPost", bend, new Vector3(rail.x, 0.35f, rail.z), new Vector3(0.12f, 0.7f, 0.12f), steel);
                post.transform.localRotation = rot;
                SetCastShadows(post);
            }
        }

        // ------------------------------------------------------------------ Fence & trees

        static void BuildFence(Transform parent, Material wood, float x, float fromZ, float toZ)
        {
            const float spacing = 2.4f;
            for (float z = fromZ; z <= toZ; z += spacing)
                SetCastShadows(Box("Post", parent, new Vector3(x, 0.5f, z), new Vector3(0.14f, 1.0f, 0.14f), wood));
            float length = toZ - fromZ;
            SetCastShadows(Box("RailTop", parent, new Vector3(x, 0.85f, fromZ + length / 2f), new Vector3(0.07f, 0.14f, length), wood));
            SetCastShadows(Box("RailMid", parent, new Vector3(x, 0.45f, fromZ + length / 2f), new Vector3(0.07f, 0.14f, length), wood));
        }

        /// <summary>
        /// A framing tree beside the patient (as in the reference), a loose line along the fence that
        /// leaves the valley view open, and groves behind the parking area. The straight lane stays clear.
        /// </summary>
        static void BuildTrees(Transform parent)
        {
            var rng = new System.Random(11);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            int[] leafy = { 1, 3 };

            Tree(parent, 1, new Vector3(-18f, 0f, 5f), 40f, 1.7f);                     // framing tree, just behind the lot's curb
            Tree(parent, 3, new Vector3(HilltopEdgeX - 0.5f, 0f, -14f), 200f, 1.4f);   // behind-right, by the fence

            for (float z = 18f; z < RoadStraightEnd + 40f; z += R(16f, 28f))           // sparse along the fence
                Tree(parent, leafy[rng.Next(2)], new Vector3(HilltopEdgeX - R(0.5f, 1.5f), 0f, z), R(0, 360), R(1.1f, 1.6f));

            for (int i = 0; i < 45; i++)                                               // groves behind the lot
            {
                float x = R(-120f, -20f), z = R(-40f, 220f);
                Tree(parent, leafy[rng.Next(2)], new Vector3(x, 0f, z), R(0, 360), R(1.2f, 2.0f));
            }
            for (int i = 0; i < 14; i++)                                               // beyond the bend
            {
                var p = new Vector3(R(-80f, 0f), 0f, R(RoadStraightEnd + 25f, 230f));
                if (!NearBend(p, clearance: 9f)) Tree(parent, leafy[rng.Next(2)], p, R(0, 360), R(1.3f, 2.0f));
            }
        }

        // Must match BuildBend.
        const float BendRadius = 55f, BendDegrees = 70f;

        static bool NearBend(Vector3 p, float clearance)
        {
            var centre = new Vector3(-BendRadius, 0f, RoadStraightEnd);
            var d = new Vector2(p.x - centre.x, p.z - centre.z);
            float angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            return angle >= -5f && angle <= BendDegrees + 5f && Mathf.Abs(d.magnitude - BendRadius) < RoadHalfWidth + clearance;
        }

        /// <summary>
        /// The pack's leaves read yellow-green in golden-hour light; darken them slightly. Also keep
        /// distant canopies full: alpha-cutout leaves thin out in lower mipmaps unless the importer
        /// preserves alpha coverage at the material's cutoff.
        /// </summary>
        static void TintTreeLeaves(Color tint)
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets/Tree_Packs" }))
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (mat == null || !mat.name.Contains("Leaf") || !mat.HasProperty("_BaseColor")) continue;
                mat.SetColor("_BaseColor", tint);
                EditorUtility.SetDirty(mat);

                float cutoff = mat.HasProperty("_Cutoff") ? mat.GetFloat("_Cutoff") : 0.5f;
                var tex = mat.GetTexture("_BaseMap");
                if (tex == null || AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(tex)) is not TextureImporter importer) continue;
                if (importer.mipMapsPreserveCoverage && Mathf.Approximately(importer.alphaTestReferenceValue, cutoff)) continue;
                importer.mipmapEnabled = true;
                importer.mipMapsPreserveCoverage = true;
                importer.alphaTestReferenceValue = cutoff;
                importer.SaveAndReimport();
            }
        }

        static void Tree(Transform parent, int kind, Vector3 position, float yaw, float scale)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"{TreePrefabs}{kind}.prefab");
            if (asset == null)
            {
                Debug.LogWarning($"[TherapistVR] Tree prefab {kind} not found");
                return;
            }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.transform.localPosition = position;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.localScale = Vector3.one * scale;

            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                    if (mats[i] != null) mats[i] = WindMaterial(mats[i]);
                r.sharedMaterials = mats;
            }
        }

        static readonly Dictionary<Material, Material> windMaterials = new Dictionary<Material, Material>();

        /// <summary>
        /// A FoliageWind copy of a tree material (same texture, tint and cutout). Leaves get flutter
        /// and translucency; trunks only sway, so the whole tree bends together.
        /// </summary>
        static Material WindMaterial(Material source)
        {
            if (windMaterials.TryGetValue(source, out var cached) && cached != null) return cached;

            bool leaf = source.HasProperty("_AlphaClip") && source.GetFloat("_AlphaClip") > 0.5f;
            string folder = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(source))));
            var mat = new Material(Shader.Find("TherapistVR/FoliageWind")) { name = $"{folder}_{source.name}_Wind" };
            mat.SetTexture("_BaseMap", source.GetTexture("_BaseMap"));
            mat.SetTextureScale("_BaseMap", source.GetTextureScale("_BaseMap"));
            mat.SetColor("_BaseColor", source.GetColor("_BaseColor"));
            mat.SetFloat("_Cutoff", source.HasProperty("_Cutoff") ? source.GetFloat("_Cutoff") : 0.5f);
            mat.SetFloat("_AlphaClip", leaf ? 1f : 0f);
            if (leaf) mat.EnableKeyword("_ALPHATEST_ON"); else mat.DisableKeyword("_ALPHATEST_ON");
            mat.SetFloat("_Cull", source.HasProperty("_Cull") ? source.GetFloat("_Cull") : 2f);
            mat.SetFloat("_Flutter", leaf ? 0.015f : 0f);
            mat.SetFloat("_Translucency", leaf ? 0.35f : 0f);
            mat.renderQueue = leaf ? (int)RenderQueue.AlphaTest : (int)RenderQueue.Geometry;
            mat.enableInstancing = true;

            var saved = SaveMaterial(mat);
            saved.renderQueue = mat.renderQueue;
            if (leaf) saved.EnableKeyword("_ALPHATEST_ON"); else saved.DisableKeyword("_ALPHATEST_ON");
            windMaterials[source] = saved;
            return saved;
        }

        // ------------------------------------------------------------------ Vehicle

        static ExposureObject BuildVehicle(Transform parent, Transform laneOrigin)
        {
            var root = new GameObject("Vehicle");
            root.transform.SetParent(parent, false);
            var visual = Group("Visual", root.transform);

            var car = BuildCarModel(visual);
            var renderers = car.GetComponentsInChildren<Renderer>();
            var bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);

            // Soft contact shadow, for distances beyond the realtime shadow range.
            var shadowMat = SoftSprite("Blob_Shadow", new Color(0f, 0f, 0f, 0.35f), BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha);
            shadowMat.SetTexture("_MainTex", SoftCircleTexture());
            var shadow = GameObject.CreatePrimitive(PrimitiveType.Quad);
            shadow.name = "BlobShadow";
            Object.DestroyImmediate(shadow.GetComponent<Collider>());
            shadow.transform.SetParent(visual, false);
            shadow.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            shadow.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            shadow.transform.localScale = new Vector3(bounds.size.x * 1.4f, bounds.size.z * 1.15f, 1f);
            shadow.GetComponent<MeshRenderer>().sharedMaterial = shadowMat;
            shadow.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;

            visual.gameObject.SetActive(false);

            var exposure = root.AddComponent<ExposureObject>();
            SetFields(exposure, new Dictionary<string, object>
            {
                { "laneOrigin", laneOrigin },
                { "visual", visual.gameObject },
                { "lateralOffset", NearLaneX - PatientX },
                { "yaw", 180f }, // facing the patient, as if approaching
            });
            return exposure;
        }

        /// <summary>
        /// Extracts one car (body + its four wheels) from the pack's showroom FBX, turns it to face +Z,
        /// centres it on <paramref name="parent"/> with the wheels on the ground, and gives it proper
        /// URP materials (the FBX assigns one shared, wrong texture to every car).
        /// </summary>
        static GameObject BuildCarModel(Transform parent)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(CarModel);
            var pack = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            PrefabUtility.UnpackPrefabInstance(pack, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

            var body = pack.transform.Find($"{CarName} Body");
            float showroomYaw = body.eulerAngles.y;
            var wheels = pack.GetComponentsInChildren<Transform>()
                .Where(t => t.name.StartsWith("Wheel") && t.GetComponent<Renderer>() != null)
                .OrderBy(t => Vector3.Distance(t.position, body.position))
                .Take(4).ToList();

            var car = new GameObject("Car");
            car.transform.position = body.position;
            body.SetParent(car.transform, true);
            foreach (var w in wheels) w.SetParent(car.transform, true);
            Object.DestroyImmediate(pack); // the other nine cars and the showroom platform

            // Undo the showroom yaw so the car faces +Z, then parent under the vehicle and centre it.
            car.transform.rotation = Quaternion.Euler(0f, CarFrontYaw - showroomYaw, 0f);
            car.transform.SetParent(parent, true);
            car.transform.localRotation = Quaternion.Euler(0f, CarFrontYaw - showroomYaw, 0f);
            var renderers = car.GetComponentsInChildren<Renderer>();
            var bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            car.transform.position += new Vector3(parent.position.x - bounds.center.x, parent.position.y - bounds.min.y, parent.position.z - bounds.center.z);

            var paint = CarMaterial($"Car_{CarName}_Body", CarPaint, CarName);
            var glass = CarGlass();
            var optics = LitTextured("Car_Optics", CarPack + "textures/lights.jpg", null, Vector2.one, 0.85f);
            var tyre = CarMaterial($"Car_{CarWheels}", $"{CarWheels}_Diffuse", CarWheels);
            foreach (var r in renderers)
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    string n = mats[i] != null ? mats[i].name : "";
                    mats[i] = n.StartsWith("Glass") ? glass : n.StartsWith("Optics") ? optics : n.StartsWith("Whee") ? tyre : paint;
                }
                r.sharedMaterials = mats;
                r.shadowCastingMode = ShadowCastingMode.On;
            }
            foreach (var c in car.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            return car;
        }

        /// <summary>
        /// URP Lit material from the pack's texture set. The pack ships separate greyscale Metallic and
        /// Glossiness maps; URP wants them packed into one texture (R = metallic, A = smoothness).
        /// </summary>
        static Material CarMaterial(string name, string albedo, string setName)
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            mat.SetTexture("_BaseMap", FindCarTexture(albedo));
            var packed = PackMetallicGloss(setName);
            if (packed != null)
            {
                mat.SetTexture("_MetallicGlossMap", packed);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                mat.SetFloat("_Smoothness", 1f);            // scales the map's smoothness
                mat.SetFloat("_SmoothnessTextureChannel", 0f); // from the metallic map's alpha
            }
            else
            {
                mat.SetFloat("_Metallic", 0.3f);
                mat.SetFloat("_Smoothness", 0.6f);
            }
            mat.enableInstancing = true;
            var saved = SaveMaterial(mat);
            if (packed != null) saved.EnableKeyword("_METALLICSPECGLOSSMAP");
            return saved;
        }

        static Material CarGlass()
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Car_Glass" };
            mat.SetColor("_BaseColor", new Color(0.04f, 0.05f, 0.06f, 0.55f));
            mat.SetFloat("_Smoothness", 0.95f);
            mat.SetFloat("_Metallic", 0.1f);
            mat.SetFloat("_Surface", 1f);   // transparent
            mat.SetFloat("_Blend", 1f);     // premultiply: keeps reflections bright on dark glass
            var saved = SaveMaterial(mat);
            UnityEditor.BaseShaderGUI.SetMaterialKeywords(saved, UnityEditor.Rendering.Universal.ShaderGUI.LitGUI.SetMaterialKeywords);
            return saved;
        }

        static Texture2D FindCarTexture(string baseName)
        {
            foreach (var ext in new[] { ".png", ".jpg" })
            {
                // File names in the pack are inconsistently capitalised (Wheel_A_ vs wheel_B_).
                var dir = CarPack + "textures/";
                foreach (var file in System.IO.Directory.GetFiles(dir, "*" + ext))
                {
                    var fileName = System.IO.Path.GetFileNameWithoutExtension(file);
                    if (string.Equals(fileName, baseName, System.StringComparison.OrdinalIgnoreCase))
                        return AssetDatabase.LoadAssetAtPath<Texture2D>(dir + System.IO.Path.GetFileName(file));
                }
            }
            Debug.LogWarning($"[TherapistVR] Car texture '{baseName}' not found");
            return null;
        }

        /// <summary>Writes (once) and returns a linear RGBA texture: R = metallic, A = glossiness.</summary>
        static Texture2D PackMetallicGloss(string setName)
        {
            string outPath = $"{TextureDir}/Cars/{setName}_MetallicGloss.png";
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(outPath);
            if (existing != null) return existing;

            var metallic = FindCarTexture($"{setName}_Metallic");
            var gloss = FindCarTexture($"{setName}_Glossiness");
            if (metallic == null || gloss == null) return null;

            Texture2D Load(Texture2D t)
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                tex.LoadImage(System.IO.File.ReadAllBytes(AssetDatabase.GetAssetPath(t)));
                return tex;
            }
            var m = Load(metallic);
            var g = Load(gloss);
            if (g.width != m.width || g.height != m.height)
            {
                Debug.LogWarning($"[TherapistVR] {setName}: metallic and gloss maps differ in size; skipping");
                return null;
            }
            var mp = m.GetPixels32();
            var gp = g.GetPixels32();
            var outPixels = new Color32[mp.Length];
            for (int i = 0; i < mp.Length; i++) outPixels[i] = new Color32(mp[i].r, 0, 0, gp[i].r);

            var packed = new Texture2D(m.width, m.height, TextureFormat.RGBA32, false, true);
            packed.SetPixels32(outPixels);
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllBytes(outPath, packed.EncodeToPNG());
            Object.DestroyImmediate(m);
            Object.DestroyImmediate(g);
            Object.DestroyImmediate(packed);

            AssetDatabase.ImportAsset(outPath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(outPath);
            importer.sRGBTexture = false; // data, not colour
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(outPath);
        }

        // ------------------------------------------------------------------ Sky & rendering

        static Material HillsSkybox()
        {
            var hdri = AssetDatabase.LoadAssetAtPath<Texture>(HillsHdri);
            if (hdri == null)
            {
                Debug.LogWarning($"[TherapistVR] {HillsHdri} not found; using the default sky.");
                return AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
            }
            if (AssetImporter.GetAtPath(HillsHdri) is TextureImporter importer)
            {
                var android = importer.GetPlatformTextureSettings("Android");
                if (!android.overridden || importer.maxTextureSize != 4096)
                {
                    importer.maxTextureSize = 4096;
                    importer.mipmapEnabled = false;
                    importer.isReadable = false;
                    importer.wrapModeU = TextureWrapMode.Repeat;
                    importer.wrapModeV = TextureWrapMode.Clamp;
                    android.overridden = true;
                    android.maxTextureSize = 4096; // the backdrop fills the whole view; 2K looks soft in a headset
                    android.format = TextureImporterFormat.RGB9E5;
                    importer.SetPlatformTextureSettings(android);
                    importer.SaveAndReimport();
                }
            }
            var mat = new Material(Shader.Find("Skybox/Panoramic")) { name = "Sky_Hills" };
            mat.SetTexture("_MainTex", hdri);
            mat.SetFloat("_Exposure", 1.05f);
            mat.SetFloat("_Rotation", 0f);
            return SaveMaterial(mat);
        }

        /// <summary>
        /// Realtime sun shadows for the car, trees and fence. One cascade over 35 m keeps it affordable on
        /// Quest 2; beyond that the car's blob shadow takes over.
        /// </summary>
        static void EnableMainLightShadows()
        {
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                if (QualitySettings.GetRenderPipelineAssetAt(i) is not UniversalRenderPipelineAsset urp) continue;
                urp.shadowDistance = 35f;
                urp.shadowCascadeCount = 1;
                var so = new SerializedObject(urp);
                void Set(string property, System.Action<SerializedProperty> apply)
                {
                    var p = so.FindProperty(property);
                    if (p != null) apply(p);
                    else Debug.LogWarning($"[TherapistVR] URP asset has no '{property}'");
                }
                Set("m_MainLightShadowsSupported", p => p.boolValue = true);
                Set("m_MainLightShadowmapResolution", p => p.intValue = 2048);
                Set("m_SoftShadowsSupported", p => p.boolValue = false);
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(urp);
            }

            // The template's low quality levels (Quest uses "Low") have an LOD bias of 0.3-0.4, which
            // switches trees to their sparse, leafless-looking low LODs far too early.
            var quality = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var levels = quality.FindProperty("m_QualitySettings");
            for (int i = 0; i < levels.arraySize; i++)
            {
                var bias = levels.GetArrayElementAtIndex(i).FindPropertyRelative("lodBias");
                if (bias.floatValue < 1f) bias.floatValue = 1f;
            }
            quality.ApplyModifiedPropertiesWithoutUndo();
        }

        // ------------------------------------------------------------------ Ground helpers

        /// <summary>A flat ground slab whose top is at <paramref name="top"/> (local Y).</summary>
        static GameObject Surface(string name, Transform parent, float centreX, float centreZ, float width, float length, Material mat, float top = 0f)
        {
            var go = Box(name, parent, new Vector3(centreX, top - 0.05f, centreZ), new Vector3(width, 0.1f, length), mat);
            go.GetComponent<MeshRenderer>().receiveShadows = true;
            return go;
        }

        /// <summary>Road paint, raised 1 cm so it never z-fights with the asphalt at a distance.</summary>
        static GameObject Paint(Transform parent, Material mat, Vector3 centre, Vector3 size) =>
            Box("Paint", parent, new Vector3(centre.x, 0.006f, centre.z), size, mat);

        static void Line(Transform parent, Material mat, float x, float fromZ, float toZ, float width) =>
            Paint(parent, mat, new Vector3(x, 0f, (fromZ + toZ) / 2f), new Vector3(width, 0.012f, toZ - fromZ));

        static void Curb(Transform parent, Material mat, Vector3 centre, Vector3 size) =>
            SetCastShadows(Box("Curb", parent, new Vector3(centre.x, size.y / 2f, centre.z), size, mat));

        static GameObject SetCastShadows(GameObject go)
        {
            go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.On;
            return go;
        }
    }
}
