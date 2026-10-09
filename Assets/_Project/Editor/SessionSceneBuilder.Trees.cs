using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace TherapistVR.Editor
{
    /// <summary>
    /// Exposure trees: a sugar maple ("Maple tree" by atrodler on Sketchfab, CC BY 4.0; see
    /// Assets/3D/MapleTree/CREDITS.txt) turned into Quest-ready prefabs. The SketchUp export arrives as
    /// ~2,000 tiny parts in inches with a ground disc; this merges the tree into one mesh (bark + leaves)
    /// in metres, and adds a camera-captured, camera-facing card as the distant LOD. One prefab per leaf
    /// tint, so a grove isn't a single colour while each tint still batches.
    /// </summary>
    public static partial class SessionSceneBuilder
    {
        const string MapleSource = "Assets/3D/MapleTree/maple_tree.glb";
        const string PrefabDir = "Assets/_Project/Prefabs";
        const float MapleUnitScale = 0.0254f;      // SketchUp inches -> metres (an ~8.3 m tree)
        const float MapleBillboardHeight = 0.1f;   // full mesh above 10% of screen height: ~40 m away for a 9 m tree
        const float MapleCullHeight = 0.004f;
        const float MapleLeafTilt = 0.5f;          // see TiltOutward
        const float MapleBillboardBrightness = 1.3f;
        static readonly Color[] MapleLeafTints =
        {
            new Color(0.78f, 0.84f, 0.72f),
            new Color(0.68f, 0.78f, 0.60f),
            new Color(0.86f, 0.87f, 0.68f),
        };

        static GameObject[] maplePrefabs;

        /// <summary>Rebuilds the maple prefabs and re-plants the trees in the open Session scene.</summary>
        [MenuItem("TherapistVR/Rebuild Exposure Trees")]
        static void RebuildTreesInScene()
        {
            var exposure = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()
                .FirstOrDefault(g => g.name == "Exposure");
            var trees = exposure != null ? exposure.transform.Find("Trees") : null;
            if (trees == null)
            {
                Debug.LogError("[TherapistVR] Open the Session scene first (no Exposure/Trees found).");
                return;
            }
            for (int i = trees.childCount - 1; i >= 0; i--) Object.DestroyImmediate(trees.GetChild(i).gameObject);
            maplePrefabs = null; // pick up changes to the source model or settings
            BuildTrees(trees);
            AssetDatabase.SaveAssets();
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(exposure.scene);
            Debug.Log($"[TherapistVR] Re-planted {trees.childCount} exposure trees. Save the scene to keep them.");
        }

        /// <summary>The maple prefabs (one per leaf tint), built from the source model on first use.</summary>
        static GameObject[] MaplePrefabs()
        {
            if (maplePrefabs != null && maplePrefabs.All(p => p != null)) return maplePrefabs;
            maplePrefabs = new GameObject[0];

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(MapleSource);
            if (asset == null)
            {
                Debug.LogError($"[TherapistVR] Missing {MapleSource} (needs the glTFast package to import)");
                return maplePrefabs;
            }
            var source = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            PrefabUtility.UnpackPrefabInstance(source, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            source.transform.position = Vector3.zero;
            source.transform.localScale = Vector3.one * MapleUnitScale;

            // Only the tree: the export also carries a grass and wood-chip ground disc.
            var parts = source.GetComponentsInChildren<MeshRenderer>()
                .Where(r => r.sharedMaterial != null && r.sharedMaterial.name.StartsWith("sugar_maple")).ToList();
            var bark = parts.Where(r => r.sharedMaterial.name.Contains("bark")).ToList();
            var leaf = parts.Where(r => r.sharedMaterial.name.Contains("leaf")).ToList();
            var trunk = bark[0].bounds;
            foreach (var r in bark) trunk.Encapsulate(r.bounds);
            var pivot = new Vector3(trunk.center.x, trunk.min.y, trunk.center.z);
            foreach (var r in leaf) TiltOutward(r, pivot, MapleLeafTilt);

            System.IO.Directory.CreateDirectory($"{TextureDir}/Trees");
            var barkTexture = ExtractTexture(bark[0].sharedMaterial.GetTexture("baseColorTexture"), $"{TextureDir}/Trees/Maple_Bark.png", cutout: false);
            var leafTexture = ExtractTexture(leaf[0].sharedMaterial.GetTexture("baseColorTexture"), $"{TextureDir}/Trees/Maple_Leaf.png", cutout: true, KeyMapleLeaves);

            // Wind needs the model height, so merge first with stand-in materials, then make the real ones.
            var sourceBark = bark[0].sharedMaterial;
            var standIns = new System.Collections.Generic.Dictionary<Material, Material>();
            Material StandIn(Material m) => standIns.TryGetValue(m, out var s) ? s : standIns[m] = m;
            var mesh = SaveMesh(CombineParts(parts, pivot, StandIn, out var order), "Tree_Maple");
            Object.DestroyImmediate(source);
            float height = mesh.bounds.max.y;

            var barkMat = Foliage("Tree_Maple_Bark", barkTexture, Color.white, leaf: false, height);
            var leafMats = MapleLeafTints.Select((tint, i) => Foliage($"Tree_Maple_Leaf_{i}", leafTexture, tint, leaf: true, height)).ToArray();
            Material[] Materials(int variant) => order.Select(m => m == sourceBark ? barkMat : leafMats[variant]).ToArray();

            var billboardTexture = CaptureBillboard(mesh, Materials(0), $"{TextureDir}/Trees/Maple_Billboard.png", out float size);
            var billboardMesh = SaveMesh(BillboardCard(size, mesh.bounds.center.y), "Tree_Maple_Billboard");

            System.IO.Directory.CreateDirectory(PrefabDir);
            maplePrefabs = new GameObject[MapleLeafTints.Length];
            for (int i = 0; i < MapleLeafTints.Length; i++)
            {
                var root = new GameObject($"Tree_Maple_{i}");
                var full = new GameObject("Tree");
                full.transform.SetParent(root.transform, false);
                AddRenderer(full, mesh, Materials(i));

                var far = new GameObject("Billboard");
                far.transform.SetParent(root.transform, false);
                var billboardMat = Foliage($"Tree_Maple_Billboard_{i}", billboardTexture, MapleLeafTints[i], leaf: true, height);
                billboardMat.SetFloat("_Flutter", 0f);
                // A flat card catches less light than the real canopy; match the full tree's brightness
                // so the LOD switch doesn't show as a darkening.
                var brighter = MapleLeafTints[i] * MapleBillboardBrightness;
                billboardMat.SetColor("_BaseColor", new Color(brighter.r, brighter.g, brighter.b, 1f)); // alpha drives the cutout
                billboardMat.SetFloat("_Translucency", 0.6f);
                billboardMat.SetFloat("_Billboard", 1f); // turns to face the camera (crossed cards showed dark overlap bands)
                billboardMat.enableInstancing = false;    // instanced draws turned rotated trees' cards edge-on; the SRP Batcher covers batching
                AddRenderer(far, billboardMesh, new[] { billboardMat });
                far.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off; // beyond shadow range anyway

                var lods = root.AddComponent<LODGroup>();
                lods.SetLODs(new[]
                {
                    new LOD(MapleBillboardHeight, new Renderer[] { full.GetComponent<Renderer>() }),
                    new LOD(MapleCullHeight, new Renderer[] { far.GetComponent<Renderer>() }),
                });
                lods.RecalculateBounds();

                maplePrefabs[i] = PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabDir}/Tree_Maple_{i}.prefab");
                Object.DestroyImmediate(root);
            }
            return maplePrefabs;
        }

        /// <summary>
        /// The model's leaf cards lie mostly flat: full from above (the Sketchfab preview) but edge-on
        /// slivers from eye level, so the canopy reads thin against the sky. Turns each card part of the
        /// way (<paramref name="amount"/> 0..1) towards facing outward from the trunk, about its centre.
        /// </summary>
        static void TiltOutward(MeshRenderer card, Vector3 trunk, float amount)
        {
            var mesh = card.GetComponent<MeshFilter>().sharedMesh;
            var v = mesh.vertices;
            var t = mesh.triangles;
            if (t.Length < 3) return;
            var xf = card.transform;
            // Face normal of the first triangle: SketchUp exports both sides, so averaged normals cancel out.
            var normal = Vector3.Cross(xf.TransformPoint(v[t[1]]) - xf.TransformPoint(v[t[0]]), xf.TransformPoint(v[t[2]]) - xf.TransformPoint(v[t[0]])).normalized;
            var centre = card.bounds.center;
            var outward = Vector3.ProjectOnPlane(centre - trunk, Vector3.up);
            if (normal == Vector3.zero || outward.sqrMagnitude < 0.0001f) return;
            outward.Normalize();
            if (Vector3.Dot(normal, outward) < 0f) normal = -normal; // the card is two-sided; turn the nearer face
            var target = Vector3.Slerp(normal, outward, amount);
            var turn = Quaternion.FromToRotation(normal, target);
            turn.ToAngleAxis(out float angle, out var axis);
            if (angle > 0.01f) xf.RotateAround(centre, axis, angle);
        }

        static Material Foliage(string name, Texture texture, Color tint, bool leaf, float height)
        {
            var mat = new Material(Shader.Find("TherapistVR/FoliageWind")) { name = name };
            mat.SetTexture("_BaseMap", texture);
            mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_AlphaClip", leaf ? 1f : 0f);
            mat.SetFloat("_Cutoff", 0.5f);
            mat.SetFloat("_Cull", (float)CullMode.Off); // SketchUp faces are single quads with mixed winding
            mat.SetFloat("_WindHeight", height);
            mat.SetFloat("_Flutter", leaf ? 0.015f : 0f);
            mat.SetFloat("_Translucency", leaf ? 0.4f : 0f);
            mat.enableInstancing = true;
            var saved = SaveMaterial(mat);
            saved.renderQueue = leaf ? (int)RenderQueue.AlphaTest : (int)RenderQueue.Geometry;
            if (leaf) saved.EnableKeyword("_ALPHATEST_ON"); else saved.DisableKeyword("_ALPHATEST_ON");
            return saved;
        }

        /// <summary>
        /// Copies a texture embedded in an imported model to a PNG, so it gets its own import settings:
        /// 512 max on Quest and, for cutout leaves, mipmaps that keep their alpha coverage (otherwise
        /// distant canopies thin out).
        /// </summary>
        static Texture2D ExtractTexture(Texture source, string path, bool cutout, System.Action<Color32[]> process = null)
        {
            var rt = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(source, rt);
            WritePng(rt, path, process);
            RenderTexture.ReleaseTemporary(rt);
            ConfigureTreeTexture(path, cutout, 512);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>
        /// Sketchfab's glTF conversion dropped the leaf texture's alpha: leaves are dark green on a pale
        /// green/white card. Rebuild the cutout from that (leaf red stays below ~95, the card is above
        /// ~110), and fill the cut-away pixels with leaf green so mipmaps don't fringe pale.
        /// </summary>
        static void KeyMapleLeaves(Color32[] pixels)
        {
            long r = 0, g = 0, b = 0, n = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                float alpha = 1f - Mathf.InverseLerp(95f, 112f, pixels[i].r);
                pixels[i].a = (byte)Mathf.RoundToInt(alpha * 255f);
                if (alpha >= 1f) { r += pixels[i].r; g += pixels[i].g; b += pixels[i].b; n++; }
            }
            if (n == 0) return;
            var leaf = new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 0);
            for (int i = 0; i < pixels.Length; i++)
                if (pixels[i].a == 0) pixels[i] = leaf;
        }

        static void WritePng(RenderTexture rt, string path, System.Action<Color32[]> process = null)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            RenderTexture.active = previous;
            if (process != null)
            {
                var pixels = tex.GetPixels32();
                process(pixels);
                tex.SetPixels32(pixels);
            }
            tex.Apply();
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
        }

        static void ConfigureTreeTexture(string path, bool cutout, int androidMax, bool clamp = false)
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer) return;
            importer.alphaSource = cutout ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            importer.alphaIsTransparency = cutout;
            importer.mipmapEnabled = true;
            importer.mipMapsPreserveCoverage = cutout;
            importer.alphaTestReferenceValue = 0.5f;
            importer.wrapMode = clamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat; // SketchUp UVs tile well outside 0..1
            var android = importer.GetPlatformTextureSettings("Android");
            android.overridden = true;
            android.maxTextureSize = androidMax;
            android.format = TextureImporterFormat.Automatic; // ASTC on Quest
            importer.SetPlatformTextureSettings(android);
            importer.SaveAndReimport();
        }

        /// <summary>
        /// Renders the tree's albedo from the side onto a square transparent texture. The billboard is
        /// lit by FoliageWind like the real tree, so the capture is unlit. <paramref name="size"/> is the
        /// captured square's edge in metres.
        /// </summary>
        static Texture2D CaptureBillboard(Mesh mesh, Material[] materials, string path, out float size)
        {
            const int resolution = 512;
            int layer = Enumerable.Range(8, 24).First(l => string.IsNullOrEmpty(LayerMask.LayerToName(l)));
            var b = mesh.bounds;
            size = Mathf.Max(b.size.y, b.size.x, b.size.z);

            var origin = new Vector3(0f, -5000f, 0f);
            var tree = new GameObject("__BillboardCapture") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
            tree.transform.position = origin;
            tree.AddComponent<MeshFilter>().sharedMesh = mesh;
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            var captureMats = materials.Select(m =>
            {
                var u = new Material(unlit) { hideFlags = HideFlags.HideAndDontSave };
                u.SetTexture("_BaseMap", m.GetTexture("_BaseMap"));
                u.SetFloat("_AlphaClip", 1f);
                u.SetFloat("_Cutoff", 0.5f);
                u.SetFloat("_Cull", (float)CullMode.Off);
                u.EnableKeyword("_ALPHATEST_ON");
                return u;
            }).ToArray();
            tree.AddComponent<MeshRenderer>().sharedMaterials = captureMats;

            var cam = new GameObject("__BillboardCamera") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<Camera>();
            cam.enabled = false;
            cam.orthographic = true;
            cam.orthographicSize = size / 2f;
            cam.cullingMask = 1 << layer;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.20f, 0.27f, 0.12f, 0f); // leaf-ish, so mip edges don't fringe dark
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 100f;
            cam.transform.position = origin + new Vector3(b.center.x, b.center.y, b.center.z - 50f);
            cam.transform.rotation = Quaternion.identity;

            bool fog = RenderSettings.fog;
            RenderSettings.fog = false;
            var rt = new RenderTexture(resolution, resolution, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = null;
            RenderSettings.fog = fog;
            WritePng(rt, path);

            rt.Release();
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(cam.gameObject);
            Object.DestroyImmediate(tree);
            foreach (var m in captureMats) Object.DestroyImmediate(m);

            ConfigureTreeTexture(path, cutout: true, 256, clamp: true);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>
        /// One quad, <paramref name="size"/> square and centred at <paramref name="centreY"/>, in the
        /// object-space layout FoliageWind's billboard mode expects (X across, Y up).
        /// </summary>
        static Mesh BillboardCard(float size, float centreY)
        {
            float h = size / 2f, bottom = centreY - h, top = centreY + h;
            var mesh = new Mesh
            {
                vertices = new[] { new Vector3(-h, bottom, 0f), new Vector3(h, bottom, 0f), new Vector3(-h, top, 0f), new Vector3(h, top, 0f) },
                uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) },
                triangles = new[] { 0, 2, 1, 1, 2, 3 },
                normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back },
            };
            // The card turns to face the camera, so its bounds must cover every orientation.
            mesh.bounds = new Bounds(new Vector3(0f, centreY, 0f), new Vector3(size, size, size));
            return mesh;
        }
    }
}
