using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace TherapistVR.Editor
{
    /// <summary>
    /// Exposure set dressing, built for Quest: a gravel verge, grass clumps and wildflowers, colour
    /// variation in the grass, roadside furniture (signs, marker posts, utility poles with wires),
    /// overlook props, countryside ambience and the car's engine sound.
    /// Props and sounds are CC0 from Poly Haven and BigSoundBank (see Assets/3D/PolyHaven/CREDITS.txt).
    /// Generated geometry is merged where it can be, textures are capped for Android, and nothing new
    /// casts shadows except the props and poles near the patient.
    /// </summary>
    public static partial class SessionSceneBuilder
    {
        const string PolyHavenDir = "Assets/3D/PolyHaven/";
        const string AudioDir = "Assets/Audio";
        const string AmbienceSource = AudioDir + "/BigSoundBank/0097.mp3";
        const string EngineSource = AudioDir + "/BigSoundBank/0187.mp3";
        const float EngineIdleStart = 20.5f, EngineIdleEnd = 27.5f; // steady idle between braking and restart
        const int PropTextureMaxAndroid = 512;

        // Layout (local metres; see the constants in SessionSceneBuilder.Exposure).
        const float CurbOuterX = RoadHalfWidth + 0.245f;   // outside edge of the right-hand curb
        const float VergeWidth = 1.15f;
        const float LotLeft = -16f, LotStart = -8f, LotEnd = 34f;
        const float FenceX = HilltopEdgeX - 2f;
        static readonly float[] PoleZ = { 40f, 75f, 110f }; // ahead of the patient, so no wires overhead
        const float PoleX = -6.2f;

        [MenuItem("TherapistVR/Rebuild Exposure Dressing")]
        static void RebuildDressingInScene()
        {
            var exposure = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()
                .FirstOrDefault(g => g.name == "Exposure");
            if (exposure == null)
            {
                Debug.LogError("[TherapistVR] Open the Session scene first.");
                return;
            }
            bool wasActive = exposure.activeSelf;
            exposure.SetActive(true);
            foreach (var name in DressingGroups)
            {
                var old = exposure.transform.Find(name);
                if (old != null) Object.DestroyImmediate(old.gameObject);
            }
            BuildDressing(exposure.transform);
            var car = exposure.transform.Find("Vehicle/Visual/Car");
            if (car != null && car.GetComponent<EngineSound>() == null) AddEngineSound(car.gameObject);
            if (exposure.TryGetComponent(out EnvironmentSettings env)) SetStaticGeometry(env, exposure.transform);
            exposure.SetActive(wasActive);
            AssetDatabase.SaveAssets();
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(exposure.scene);
            Debug.Log("[TherapistVR] Rebuilt the exposure dressing. Save the scene to keep it.");
        }

        static readonly string[] DressingGroups = { "Verge", "Roadside", "Props", "GrassClumps", "Ambience" };

        static void BuildDressing(Transform root)
        {
            ApplyGrassVariation(AssetDatabase.LoadAssetAtPath<Material>($"{MaterialDir}/Ground_Grass.mat"));
            BuildVerge(Group("Verge", root));
            BuildRoadside(Group("Roadside", root));
            BuildProps(Group("Props", root));
            BuildGrass(Group("GrassClumps", root), root.Find("Trees"));
            BuildAmbience(Group("Ambience", root));
        }

        /// <summary>Fixed geometry merged into a few draw calls when the exposure is first shown.</summary>
        static void SetStaticGeometry(EnvironmentSettings env, Transform exposure)
        {
            var groups = new[] { "Ground", "Road", "ParkingArea", "Fence", "Verge", "Roadside", "Props" }
                .Select(n => exposure.Find(n)).Where(t => t != null).Select(t => (Object)t.gameObject).ToArray();
            SetFields(env, new Dictionary<string, object> { { "staticGeometry", groups } });
        }

        // ------------------------------------------------------------------ Ground

        /// <summary>Gravel shoulders where the road meets the grass, in ~30 m pieces sharing one material.</summary>
        static void BuildVerge(Transform parent)
        {
            const float piece = 30f;
            var gravel = LitTextured("Verge_Gravel", GroundTextures + "gravel_road_diff_1k.jpg", GroundTextures + "gravel_road_nor_gl_1k.jpg",
                new Vector2(VergeWidth / 2f, piece / 2f), 0.1f);
            gravel.SetColor("_BaseColor", new Color(0.72f, 0.75f, 0.8f)); // the scan is reddish; roadside gravel is grey-brown
            EditorUtility.SetDirty(gravel);
            ConfigureTexture(GroundTextures + "gravel_road_diff_1k.jpg", normalMap: false, PropTextureMaxAndroid);
            ConfigureTexture(GroundTextures + "gravel_road_nor_gl_1k.jpg", normalMap: true, PropTextureMaxAndroid);

            void Strip(float x, float fromZ, float toZ)
            {
                int n = Mathf.Max(1, Mathf.RoundToInt((toZ - fromZ) / piece));
                float len = (toZ - fromZ) / n;
                for (int i = 0; i < n; i++)
                    Surface("Verge", parent, x, fromZ + len * (i + 0.5f), VergeWidth, len, gravel, top: -0.008f);
            }
            Strip(CurbOuterX + VergeWidth / 2f, -30f, RoadStraightEnd);               // right, beyond the curb
            Strip(-RoadHalfWidth - VergeWidth / 2f, -30f, LotStart - 0.25f);          // left, behind the patient
            Strip(-RoadHalfWidth - VergeWidth / 2f, LotEnd + 0.25f, RoadStraightEnd); // left, past the parking area
        }

        /// <summary>
        /// Breaks up the grass texture's repetition with large, soft light/dark and dry patches: a tiling
        /// noise in URP Lit's detail slot (×2 multiply, so mid-grey leaves the grass unchanged).
        /// </summary>
        static void ApplyGrassVariation(Material grass)
        {
            if (grass == null) return;
            string path = $"{TextureDir}/Ground/Grass_Variation.png";
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) == null)
            {
                const int size = 256;
                var pixels = new Color32[size * size];
                var rng = new System.Random(5);
                float Noise(float x, float y, int cells, float[,] lattice)
                {
                    float fx = x * cells, fy = y * cells;
                    int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
                    float tx = Mathf.SmoothStep(0f, 1f, fx - x0), ty = Mathf.SmoothStep(0f, 1f, fy - y0);
                    float V(int i, int j) => lattice[((i % cells) + cells) % cells, ((j % cells) + cells) % cells];
                    return Mathf.Lerp(Mathf.Lerp(V(x0, y0), V(x0 + 1, y0), tx), Mathf.Lerp(V(x0, y0 + 1), V(x0 + 1, y0 + 1), tx), ty);
                }
                float[,] Lattice(int cells)
                {
                    var l = new float[cells, cells];
                    for (int i = 0; i < cells; i++) for (int j = 0; j < cells; j++) l[i, j] = (float)rng.NextDouble();
                    return l;
                }
                var shade = new[] { Lattice(4), Lattice(8), Lattice(16) };
                var dry = Lattice(5);
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float u = x / (float)size, v = y / (float)size;
                        float n = Noise(u, v, 4, shade[0]) * 0.55f + Noise(u, v, 8, shade[1]) * 0.3f + Noise(u, v, 16, shade[2]) * 0.15f;
                        float light = 0.5f + (n - 0.5f) * 0.35f;                        // ±18% brightness
                        float d = Mathf.SmoothStep(0.55f, 0.85f, Noise(u, v, 5, dry));     // occasional dry patches
                        var c = new Color(light * (1f + 0.18f * d), light * (1f + 0.04f * d), light * (1f - 0.2f * d));
                        pixels[y * size + x] = c;
                    }
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.SetPixels32(pixels);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(path);
                ConfigureTexture(path, normalMap: false, 256);
            }
            grass.SetTexture("_DetailAlbedoMap", AssetDatabase.LoadAssetAtPath<Texture2D>(path));
            grass.SetTextureScale("_DetailAlbedoMap", new Vector2(24f, 48f)); // ~25 m patches on the 612 x 1200 m hilltop
            grass.SetFloat("_DetailAlbedoMapScale", 1f);
            grass.EnableKeyword("_DETAIL_MULX2");
            EditorUtility.SetDirty(grass);
        }

        // ------------------------------------------------------------------ Grass clumps

        /// <summary>
        /// Generated grass and wildflower clumps on the grass near the patient and around the closest
        /// trees: three crossed cards each, merged into ~20 m chunks (one draw call each) that sway with
        /// FoliageWind, cast no shadows and are culled beyond ~70 m.
        /// </summary>
        static void BuildGrass(Transform parent, Transform trees)
        {
            var mat = Foliage("Grass_Clumps", GrassAtlas(), new Color(0.78f, 0.8f, 0.66f), leaf: true, height: 0.45f);
            mat.SetFloat("_WindStrength", 0.06f);
            mat.SetFloat("_WindSpeed", 1.6f);
            mat.SetFloat("_Flutter", 0.01f);
            mat.SetFloat("_Translucency", 0.6f);
            EditorUtility.SetDirty(mat);

            var patient = new Vector2(PatientX, 0f);
            var rng = new System.Random(7);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            bool OnGrass(Vector2 p) =>
                !(p.x > -RoadHalfWidth - VergeWidth - 0.1f && p.x < CurbOuterX + VergeWidth + 0.1f) &&     // road + verges
                !(p.x > LotLeft - 0.35f && p.x < -RoadHalfWidth && p.y > LotStart - 0.35f && p.y < LotEnd + 0.35f) && // parking area
                p.x < HilltopEdgeX - 0.3f;
            float Density(Vector2 p) => Mathf.Lerp(0.7f, 0.08f, Mathf.InverseLerp(6f, 35f, Vector2.Distance(p, patient)));

            var clumps = new List<(Vector2 pos, float scale)>();
            void Scatter(Rect area)
            {
                int tries = Mathf.RoundToInt(area.width * area.height * 0.9f);
                for (int i = 0; i < tries; i++)
                {
                    var p = new Vector2(R(area.xMin, area.xMax), R(area.yMin, area.yMax));
                    if (OnGrass(p) && rng.NextDouble() < Density(p) / 0.9f) clumps.Add((p, R(0.75f, 1.25f)));
                }
            }
            Scatter(Rect.MinMaxRect(CurbOuterX + VergeWidth, -20f, HilltopEdgeX, 70f));   // between road and fence
            Scatter(Rect.MinMaxRect(-30f, -15f, LotLeft, 45f));                              // behind the parking area
            Scatter(Rect.MinMaxRect(LotLeft, -20f, -RoadHalfWidth, LotStart));               // behind the patient
            Scatter(Rect.MinMaxRect(-14f, LotEnd, -RoadHalfWidth, 70f));                     // beyond the parking area

            // Taller tufts around the trunks of the nearer trees.
            if (trees != null)
                foreach (Transform t in trees)
                {
                    var c = new Vector2(t.localPosition.x, t.localPosition.z);
                    if (Vector2.Distance(c, patient) > 45f) continue;
                    for (int i = 0; i < 14; i++)
                    {
                        float a = R(0f, Mathf.PI * 2f), r = R(0.4f, 2.2f);
                        var p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                        if (OnGrass(p)) clumps.Add((p, R(1.1f, 1.5f)));
                    }
                }

            const float cell = 20f;
            foreach (var chunk in clumps.GroupBy(c => (Mathf.FloorToInt(c.pos.x / cell), Mathf.FloorToInt(c.pos.y / cell))))
            {
                var centre = new Vector3((chunk.Key.Item1 + 0.5f) * cell, 0f, (chunk.Key.Item2 + 0.5f) * cell);
                var verts = new List<Vector3>();
                var uvs = new List<Vector2>();
                var tris = new List<int>();
                foreach (var (pos, scale) in chunk)
                {
                    bool flowers = rng.NextDouble() < 0.18;
                    float w = R(0.28f, 0.45f) * scale, h = R(0.2f, 0.38f) * scale * (flowers ? 1.15f : 1f);
                    float yaw = R(0f, 180f);
                    var basePos = new Vector3(pos.x, -0.02f, pos.y) - centre; // ground top is at -0.02
                    float u0 = flowers ? 0.5f : 0f;
                    for (int k = 0; k < 3; k++)
                    {
                        var dir = Quaternion.Euler(0f, yaw + k * 60f, 0f) * Vector3.right * (w / 2f);
                        int v = verts.Count;
                        verts.Add(basePos - dir); verts.Add(basePos + dir);
                        verts.Add(basePos - dir + Vector3.up * h); verts.Add(basePos + dir + Vector3.up * h);
                        uvs.Add(new Vector2(u0, 0f)); uvs.Add(new Vector2(u0 + 0.5f, 0f));
                        uvs.Add(new Vector2(u0, 1f)); uvs.Add(new Vector2(u0 + 0.5f, 1f));
                        tris.AddRange(new[] { v, v + 2, v + 1, v + 1, v + 2, v + 3 });
                    }
                }
                var mesh = new Mesh { name = $"Grass_{chunk.Key.Item1}_{chunk.Key.Item2}" };
                mesh.SetVertices(verts);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(tris, 0);
                // Upward normals: the cards shade like the ground they stand on instead of flat panels.
                mesh.SetNormals(Enumerable.Repeat(Vector3.up, verts.Count).ToList());
                mesh.RecalculateBounds();

                var go = new GameObject(mesh.name);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = centre;
                AddRenderer(go, SaveMesh(mesh, "Exposure_" + mesh.name), new[] { mat });
                var r = go.GetComponent<MeshRenderer>();
                r.shadowCastingMode = ShadowCastingMode.Off;
                var lod = go.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(0.12f, new Renderer[] { r }) }); // a 20 m chunk is culled beyond ~70 m
                lod.RecalculateBounds();
            }
        }

        /// <summary>
        /// A 512 px atlas drawn in code: a tuft of grass blades (left half) and the same with small
        /// white and yellow wildflowers (right half), on transparent leaf-green so mipmaps don't fringe.
        /// </summary>
        static Texture2D GrassAtlas()
        {
            string path = $"{TextureDir}/Ground/Grass_Clumps.png";
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) != null) return AssetDatabase.LoadAssetAtPath<Texture2D>(path);

            const int size = 512, half = size / 2;
            var px = Enumerable.Repeat(new Color(0.22f, 0.32f, 0.12f, 0f), size * size).ToArray();
            var rng = new System.Random(3);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            void Disc(float cx, float cy, float radius, Color c)
            {
                for (int y = Mathf.FloorToInt(cy - radius); y <= Mathf.CeilToInt(cy + radius); y++)
                    for (int x = Mathf.FloorToInt(cx - radius); x <= Mathf.CeilToInt(cx + radius); x++)
                        if (x >= 0 && y >= 0 && x < size && y < size && (x - cx) * (x - cx) + (y - cy) * (y - cy) <= radius * radius)
                            px[y * size + x] = c;
            }
            for (int tile = 0; tile < 2; tile++)
            {
                float left = tile * half;
                // Thin, separated blades in olive and straw tones (the hilltop grass), so a tuft reads as
                // grass rather than a solid green blob.
                for (int b = 0; b < 48; b++)
                {
                    float baseX = left + half * R(0.15f, 0.85f), height = size * R(0.35f, 0.97f), lean = R(-0.45f, 0.45f) * half;
                    float width = R(1.1f, 2.2f);
                    var tipColour = Color.Lerp(new Color(0.42f, 0.5f, 0.2f), new Color(0.66f, 0.6f, 0.34f), (float)rng.NextDouble() * 0.7f);
                    var baseColour = new Color(0.15f, 0.2f, 0.08f);
                    for (float t = 0f; t <= 1f; t += 1f / height)
                    {
                        float x = baseX + lean * t * t, y = t * height;
                        Disc(Mathf.Clamp(x, left + 2, left + half - 3), y, Mathf.Max(0.6f, width * (1f - t)), Color.Lerp(baseColour, tipColour, t));
                    }
                }
                if (tile == 1)
                    for (int f = 0; f < 9; f++)
                    {
                        float x = left + half * R(0.2f, 0.8f), y = size * R(0.5f, 0.92f);
                        var petal = rng.NextDouble() < 0.5 ? new Color(0.96f, 0.95f, 0.9f) : new Color(0.98f, 0.82f, 0.18f);
                        for (int s = 0; s < (int)y; s += 2) Disc(x, s, 0.9f, new Color(0.2f, 0.3f, 0.1f)); // stem
                        for (int p = 0; p < 5; p++)
                        {
                            float a = p * Mathf.PI * 2f / 5f;
                            Disc(x + Mathf.Cos(a) * 3.5f, y + Mathf.Sin(a) * 3.5f, 3f, petal);
                        }
                        Disc(x, y, 2.2f, new Color(0.9f, 0.65f, 0.1f));
                    }
            }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.SetPixels(px);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            ConfigureTreeTexture(path, cutout: true, 512, clamp: true);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ------------------------------------------------------------------ Roadside

        /// <summary>Marker posts, two road signs, and utility poles with sagging wires along the left side.</summary>
        static void BuildRoadside(Transform parent)
        {
            var white = Lit("Roadside_White", new Color(0.86f, 0.86f, 0.84f), 0.35f);
            var amber = Lit("Roadside_Reflector", new Color(0.95f, 0.55f, 0.1f), 0.8f);
            var galvanised = Lit("Roadside_Galvanised", new Color(0.58f, 0.6f, 0.62f), 0.5f);
            galvanised.SetFloat("_Metallic", 0.7f);
            EditorUtility.SetDirty(galvanised);
            var poleWood = Lit("Pole_Wood", new Color(0.24f, 0.18f, 0.13f), 0.15f);
            var wire = Lit("Pole_Wire", new Color(0.08f, 0.08f, 0.08f), 0.3f);
            var insulator = Lit("Pole_Insulator", new Color(0.42f, 0.5f, 0.45f), 0.8f);

            // Marker posts every 25 m, reflector facing the patient's end of the road.
            foreach (var (x, from) in new[] { (CurbOuterX + 0.7f, 10f), (-RoadHalfWidth - 0.75f, LotEnd + 6f) })
                for (float z = from; z < RoadStraightEnd; z += 25f)
                {
                    SetCastShadows(Box("MarkerPost", parent, new Vector3(x, 0.55f, z), new Vector3(0.1f, 1.1f, 0.1f), white));
                    Box("MarkerReflector", parent, new Vector3(x, 0.95f, z - 0.052f), new Vector3(0.06f, 0.14f, 0.01f), amber);
                }

            Sign(parent, "Sign_Curve", CurveSignTexture(), new Vector3(CurbOuterX + VergeWidth + 0.4f, 0f, 92f), 0.8f, 0.8f, galvanised, cutout: true);
            var limit = Sign(parent, "Sign_SpeedLimit", SpeedSignTexture(), new Vector3(CurbOuterX + VergeWidth + 0.4f, 0f, 30f), 0.6f, 0.75f, galvanised, cutout: false);
            SpeedLimitText(limit);

            // Utility poles: wooden pole, cross-arm, three insulators; wires merged into one mesh.
            var tops = new List<Vector3[]>();
            foreach (float z in PoleZ)
            {
                var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                pole.name = "UtilityPole";
                Object.DestroyImmediate(pole.GetComponent<Collider>());
                pole.transform.SetParent(parent, false);
                pole.transform.localPosition = new Vector3(PoleX, 4.5f, z);
                pole.transform.localScale = new Vector3(0.28f, 4.5f, 0.28f);
                pole.GetComponent<MeshRenderer>().sharedMaterial = poleWood;
                GameObjectUtility.SetStaticEditorFlags(pole, StaticEditorFlags.BatchingStatic);
                SetCastShadows(pole);
                SetCastShadows(Box("CrossArm", parent, new Vector3(PoleX, 8.4f, z), new Vector3(2.0f, 0.12f, 0.12f), poleWood));
                var pins = new Vector3[3];
                for (int i = 0; i < 3; i++)
                {
                    pins[i] = new Vector3(PoleX + (i - 1) * 0.8f, 8.62f, z);
                    Box("Insulator", parent, pins[i] - Vector3.up * 0.08f, new Vector3(0.09f, 0.16f, 0.09f), insulator);
                }
                tops.Add(pins);
            }
            var wireMesh = new Mesh { name = "Exposure_Wires" };
            var wv = new List<Vector3>();
            var wt = new List<int>();
            for (int p = 0; p + 1 < tops.Count; p++)
                for (int i = 0; i < 3; i++)
                    WireSpan(wv, wt, tops[p][i], tops[p + 1][i], sag: 0.012f * Vector3.Distance(tops[p][i], tops[p + 1][i]), thickness: 0.025f);
            wireMesh.SetVertices(wv);
            wireMesh.SetTriangles(wt, 0);
            wireMesh.RecalculateNormals();
            wireMesh.RecalculateBounds();
            var wires = new GameObject("Wires");
            wires.transform.SetParent(parent, false);
            AddRenderer(wires, SaveMesh(wireMesh, "Exposure_Wires"), new[] { wire });
            wires.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            GameObjectUtility.SetStaticEditorFlags(wires, StaticEditorFlags.BatchingStatic);
        }

        /// <summary>A sagging wire as a chain of crossed thin ribbons, so it reads from any angle.</summary>
        static void WireSpan(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, float sag, float thickness)
        {
            const int segments = 12;
            var dir = (b - a).normalized;
            var side = Vector3.Cross(dir, Vector3.up).normalized * (thickness / 2f);
            var up = Vector3.up * (thickness / 2f);
            for (int s = 0; s < segments; s++)
            {
                float t0 = s / (float)segments, t1 = (s + 1) / (float)segments;
                var p0 = Vector3.Lerp(a, b, t0) - Vector3.up * sag * 4f * t0 * (1f - t0);
                var p1 = Vector3.Lerp(a, b, t1) - Vector3.up * sag * 4f * t1 * (1f - t1);
                foreach (var off in new[] { side, up })
                {
                    int v = verts.Count;
                    verts.Add(p0 - off); verts.Add(p0 + off); verts.Add(p1 - off); verts.Add(p1 + off);
                    tris.AddRange(new[] { v, v + 2, v + 1, v + 1, v + 2, v + 3, v, v + 1, v + 2, v + 1, v + 3, v + 2 });
                }
            }
        }

        /// <summary>A post with a plate facing the patient's end of the road (−Z) and a plain metal back.</summary>
        static Transform Sign(Transform parent, string name, Texture2D face, Vector3 basePos, float width, float height, Material back, bool cutout)
        {
            var sign = Group(name, parent);
            sign.localPosition = basePos;
            SetCastShadows(Box("Post", sign, new Vector3(0f, 1.25f, 0.03f), new Vector3(0.07f, 2.5f, 0.07f), back));

            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            mat.SetTexture("_BaseMap", face);
            mat.SetFloat("_Smoothness", 0.45f);
            if (cutout) { mat.SetFloat("_AlphaClip", 1f); mat.SetFloat("_Cutoff", 0.5f); }
            mat.enableInstancing = true;
            var saved = SaveMaterial(mat);
            UnityEditor.BaseShaderGUI.SetMaterialKeywords(saved, UnityEditor.Rendering.Universal.ShaderGUI.LitGUI.SetMaterialKeywords);

            float centreY = 2.5f - height / 2f;
            foreach (var (faceName, yaw, mat2, z) in new[] { ("Face", 0f, saved, -0.005f), ("Back", 180f, back, 0.005f) })
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = faceName;
                Object.DestroyImmediate(q.GetComponent<Collider>());
                q.transform.SetParent(sign, false);
                q.transform.localPosition = new Vector3(0f, centreY, z);
                q.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                q.transform.localScale = new Vector3(width, height, 1f);
                q.GetComponent<MeshRenderer>().sharedMaterial = mat2;
                GameObjectUtility.SetStaticEditorFlags(q, StaticEditorFlags.BatchingStatic);
            }
            return sign;
        }

        static void SpeedLimitText(Transform sign)
        {
            void Line(string text, float y, float height)
            {
                var go = new GameObject("Text_" + text);
                go.transform.SetParent(sign, false);
                go.transform.localPosition = new Vector3(0f, y, -0.01f);
                var tmp = go.AddComponent<TextMeshPro>();
                tmp.text = text;
                tmp.color = new Color(0.05f, 0.05f, 0.05f);
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.fontStyle = FontStyles.Bold;
                tmp.enableAutoSizing = true;
                tmp.fontSizeMin = 0.1f;
                tmp.fontSizeMax = 20f;
                tmp.rectTransform.sizeDelta = new Vector2(0.48f, height);
                tmp.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            }
            Line("SPEED", 2.27f, 0.09f);
            Line("LIMIT", 2.17f, 0.09f);
            Line("35", 1.96f, 0.26f);
        }

        /// <summary>Yellow diamond, black border, arrow bending left (the road ahead does), cut out of a square.</summary>
        static Texture2D CurveSignTexture()
        {
            string path = $"{TextureDir}/Roadside_CurveSign.png";
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) != null) return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            const int size = 256;
            float c = size / 2f;
            var yellow = new Color(0.98f, 0.78f, 0.05f);
            var black = new Color(0.05f, 0.05f, 0.05f);
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Abs(x - c) + Mathf.Abs(y - c);
                    px[y * size + x] = d > c - 2 ? new Color(yellow.r, yellow.g, yellow.b, 0f)
                        : d > c - 12 && d < c - 6 ? black : yellow;
                }
            void Disc(float cx, float cy, float r)
            {
                for (int y = Mathf.FloorToInt(cy - r); y <= Mathf.CeilToInt(cy + r); y++)
                    for (int x = Mathf.FloorToInt(cx - r); x <= Mathf.CeilToInt(cx + r); x++)
                        if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r) px[y * size + x] = black;
            }
            // Shaft: up from the bottom, then curving to the left.
            for (float t = 0f; t <= 1f; t += 0.004f)
            {
                float x = t < 0.5f ? c + 10 : c + 10 - 40f * (1f - Mathf.Cos((t - 0.5f) * 2f * Mathf.PI / 2f));
                float y = t < 0.5f ? 62 + t * 2f * 70f : 132 + 48f * Mathf.Sin((t - 0.5f) * 2f * Mathf.PI / 2f);
                Disc(x, y, 9f);
            }
            // Arrowhead pointing left.
            var tip = new Vector2(c - 52, 180);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = x - tip.x, dy = Mathf.Abs(y - tip.y);
                    if (dx >= 0 && dx <= 34 && dy <= dx * 0.75f) px[y * size + x] = black;
                }
            return SaveSignTexture(px, size, size, path);
        }

        /// <summary>White plate with a black inset border; the text is TextMeshPro on top.</summary>
        static Texture2D SpeedSignTexture()
        {
            string path = $"{TextureDir}/Roadside_SpeedSign.png";
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) != null) return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            const int w = 192, h = 240;
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int edge = Mathf.Min(Mathf.Min(x, w - 1 - x), Mathf.Min(y, h - 1 - y));
                    px[y * w + x] = edge >= 6 && edge < 11 ? new Color(0.05f, 0.05f, 0.05f) : new Color(0.93f, 0.93f, 0.9f);
                }
            return SaveSignTexture(px, w, h, path);
        }

        static Texture2D SaveSignTexture(Color[] px, int w, int h, string path)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels(px);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            if (AssetImporter.GetAtPath(path) is TextureImporter importer)
            {
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }
            ConfigureTexture(path, normalMap: false, 256);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ------------------------------------------------------------------ Props

        /// <summary>
        /// Picnic table and bin on the grass behind the parking area, a utility box, rocks. (Poly Haven's
        /// painted_wooden_bench turned out to be an indoor hall bench, so it isn't placed.)
        /// </summary>
        static void BuildProps(Transform parent)
        {
            var table = PropMesh("wooden_picnic_table", null, 0.3f, 0f);
            // The set holds a clean and a rusty bin, each with a lid posed leaning on its own; keep the clean bin, lid off.
            var bin = PropMesh("metal_trash_can", r => !r.name.Contains("rust") && !r.name.Contains("lid"), 0.45f, 0.5f);
            var box = PropMesh("utility_box_01", null, 0.4f, 0.5f);
            var rock = PropMesh("rock_07", null, 0.2f, 0f);

            PlaceProp(parent, bin, new Vector3(LotLeft - 1.4f, 0f, 10.6f), 15f, 1f);
            PlaceProp(parent, table, new Vector3(LotLeft - 3.8f, 0f, 21f), 8f, 1f);
            PlaceProp(parent, box, new Vector3(PoleX - 0.7f, 0f, PoleZ[1] + 1.1f), 90f, 1f);
            PlaceProp(parent, rock, new Vector3(CurbOuterX + VergeWidth + 1.2f, -0.12f, 57f), 30f, 5f);
            PlaceProp(parent, rock, new Vector3(FenceX - 0.8f, -0.1f, 21f), 140f, 4f);
            PlaceProp(parent, rock, new Vector3(LotLeft - 1.5f, -0.12f, 31f), 250f, 4.5f);
        }

        /// <summary>
        /// One Poly Haven model as a single merged mesh with plain URP Lit materials (colour + normal map,
        /// constant smoothness/metallic: one texture less than its packed glTF maps, and textures capped
        /// for Quest). Pivot at the base centre.
        /// </summary>
        static (Mesh mesh, Material[] materials) PropMesh(string id, System.Func<MeshRenderer, bool> keep, float smoothness, float metallic)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"{PolyHavenDir}{id}/{id}_1k.gltf");
            if (asset == null)
            {
                Debug.LogWarning($"[TherapistVR] Missing {id} (needs glTFast)");
                return (null, null);
            }
            var source = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            PrefabUtility.UnpackPrefabInstance(source, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            source.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var parts = source.GetComponentsInChildren<MeshRenderer>().Where(r => keep == null || keep(r)).ToList();
            var bounds = parts[0].bounds;
            foreach (var r in parts) bounds.Encapsulate(r.bounds);

            var converted = new Dictionary<Material, Material>();
            Material Convert(Material src)
            {
                if (converted.TryGetValue(src, out var c)) return c;
                var albedo = src.GetTexture("baseColorTexture") as Texture2D;
                var normal = src.GetTexture("normalTexture") as Texture2D;
                var mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = $"Prop_{src.name}" };
                if (albedo != null) { ConfigureTexture(AssetDatabase.GetAssetPath(albedo), normalMap: false, PropTextureMaxAndroid); mat.SetTexture("_BaseMap", albedo); }
                if (normal != null) { ConfigureTexture(AssetDatabase.GetAssetPath(normal), normalMap: true, PropTextureMaxAndroid); mat.SetTexture("_BumpMap", normal); }
                mat.SetFloat("_Smoothness", smoothness);
                mat.SetFloat("_Metallic", metallic);
                mat.enableInstancing = true;
                var saved = SaveMaterial(mat);
                UnityEditor.BaseShaderGUI.SetMaterialKeywords(saved, UnityEditor.Rendering.Universal.ShaderGUI.LitGUI.SetMaterialKeywords);
                return converted[src] = saved;
            }
            var pivot = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            var mesh = SaveMesh(CombineParts(parts, pivot, Convert, out var materials), $"Prop_{id}");
            Object.DestroyImmediate(source);
            return (mesh, materials);
        }

        static void PlaceProp(Transform parent, (Mesh mesh, Material[] materials) prop, Vector3 position, float yaw, float scale)
        {
            if (prop.mesh == null) return;
            var go = new GameObject(prop.mesh.name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.localScale = Vector3.one * scale;
            AddRenderer(go, prop.mesh, prop.materials);
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ReflectionProbeStatic);
        }

        /// <summary>Caps a texture for Android (Quest) and marks normal maps as such; the desktop import is untouched.</summary>
        static void ConfigureTexture(string path, bool normalMap, int androidMax)
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer) return;
            bool changed = false;
            if (normalMap && importer.textureType != TextureImporterType.NormalMap) { importer.textureType = TextureImporterType.NormalMap; changed = true; }
            var android = importer.GetPlatformTextureSettings("Android");
            if (!android.overridden || android.maxTextureSize != androidMax)
            {
                android.overridden = true;
                android.maxTextureSize = androidMax;
                android.format = TextureImporterFormat.Automatic; // ASTC on Quest
                importer.SetPlatformTextureSettings(android);
                changed = true;
            }
            if (changed) importer.SaveAndReimport();
        }

        // ------------------------------------------------------------------ Sound

        /// <summary>Countryside ambience (wind in the trees, birds, insects) looping while the exposure is shown.</summary>
        static void BuildAmbience(Transform parent)
        {
            var clip = LoopedClip(AmbienceSource, $"{AudioDir}/Countryside_Loop.wav", 0f, float.MaxValue, crossfade: 1.5f, streaming: true);
            if (clip == null) return;
            var source = parent.gameObject.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.playOnAwake = true;
            source.spatialBlend = 0f;
            source.volume = 0.35f;
            source.priority = 32;
        }

        /// <summary>Engine idle on the car, 3D, rising with speed (see EngineSound).</summary>
        static void AddEngineSound(GameObject car)
        {
            var clip = LoopedClip(EngineSource, $"{AudioDir}/Engine_IdleLoop.wav", EngineIdleStart, EngineIdleEnd, crossfade: 0.6f, streaming: false);
            if (clip == null) return;
            var source = car.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.playOnAwake = true;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.minDistance = 4f;
            source.maxDistance = 80f;
            source.dopplerLevel = 0f;
            source.priority = 64;
            car.AddComponent<EngineSound>();
        }

        /// <summary>
        /// Cuts <paramref name="from"/>..<paramref name="to"/> seconds out of a recording and writes it as
        /// a seamless loop (the tail cross-faded into the head), imported as compressed Vorbis for Quest.
        /// </summary>
        static AudioClip LoopedClip(string sourcePath, string loopPath, float from, float to, float crossfade, bool streaming)
        {
            if (AssetDatabase.LoadAssetAtPath<AudioClip>(loopPath) == null)
            {
                if (AssetImporter.GetAtPath(sourcePath) is not AudioImporter sourceImporter)
                {
                    Debug.LogWarning($"[TherapistVR] Missing {sourcePath}");
                    return null;
                }
                var settings = sourceImporter.defaultSampleSettings;
                if (settings.loadType != AudioClipLoadType.DecompressOnLoad)
                {
                    settings.loadType = AudioClipLoadType.DecompressOnLoad; // GetData needs the samples
                    sourceImporter.defaultSampleSettings = settings;
                    sourceImporter.SaveAndReimport();
                }
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(sourcePath);
                int ch = clip.channels, hz = clip.frequency;
                var all = new float[clip.samples * ch];
                clip.GetData(all, 0);
                int start = Mathf.Clamp(Mathf.RoundToInt(from * hz), 0, clip.samples);
                int end = Mathf.Clamp(Mathf.RoundToInt(Mathf.Min(to, clip.length) * hz), start, clip.samples);
                int fade = Mathf.Min(Mathf.RoundToInt(crossfade * hz), (end - start) / 3);
                int length = end - start - fade;
                var loop = new float[length * ch];
                for (int i = 0; i < length; i++)
                {
                    // Equal-power blend of the segment's head with the audio that followed its loop point.
                    float a = i < fade ? i / (float)fade : 1f;
                    float wHead = Mathf.Sin(a * Mathf.PI / 2f), wTail = Mathf.Cos(a * Mathf.PI / 2f);
                    for (int c = 0; c < ch; c++)
                    {
                        float head = all[(start + i) * ch + c];
                        float tail = i < fade ? all[(start + length + i) * ch + c] : 0f;
                        loop[i * ch + c] = head * wHead + tail * wTail;
                    }
                }
                Directory.CreateDirectory(Path.GetDirectoryName(loopPath));
                WriteWav(loopPath, loop, ch, hz);
                AssetDatabase.ImportAsset(loopPath);
            }
            if (AssetImporter.GetAtPath(loopPath) is AudioImporter importer)
            {
                var s = importer.defaultSampleSettings;
                var load = streaming ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
                if (s.loadType != load || s.compressionFormat != AudioCompressionFormat.Vorbis)
                {
                    s.loadType = load;
                    s.compressionFormat = AudioCompressionFormat.Vorbis;
                    s.quality = 0.6f;
                    importer.defaultSampleSettings = s;
                    importer.SaveAndReimport();
                }
            }
            return AssetDatabase.LoadAssetAtPath<AudioClip>(loopPath);
        }

        static void WriteWav(string path, float[] samples, int channels, int frequency)
        {
            using var stream = new FileStream(path, FileMode.Create);
            using var w = new BinaryWriter(stream);
            int bytes = samples.Length * 2;
            w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes);
            w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
            w.Write((short)1); w.Write((short)channels); w.Write(frequency); w.Write(frequency * channels * 2);
            w.Write((short)(channels * 2)); w.Write((short)16);
            w.Write(System.Text.Encoding.ASCII.GetBytes("data")); w.Write(bytes);
            foreach (var s in samples) w.Write((short)Mathf.Clamp(Mathf.RoundToInt(s * 32767f), short.MinValue, short.MaxValue));
        }
    }
}
