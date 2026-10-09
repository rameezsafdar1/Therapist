using System.Linq;
using UnityEditor;
using UnityEditor.Rendering.Universal.ShaderGUI;
using UnityEngine;

namespace TherapistVR.Editor
{
    /// <summary>
    /// Converts Built-in "Standard" materials (as shipped by many Asset Store packs) to URP Lit.
    /// Unity 6 no longer has the one-click menu for this outside the Render Pipeline Converter window,
    /// and doing it here keeps the conversion repeatable from the scene builder.
    /// </summary>
    public static class StandardToUrpConverter
    {
        static readonly int MainTex = Shader.PropertyToID("_MainTex");
        static readonly int Color = Shader.PropertyToID("_Color");

        [MenuItem("TherapistVR/Convert Modern Loft Materials to URP")]
        static void ConvertLoft() => ConvertFolder("Assets/Modern Loft Interior");

        public static int ConvertFolder(string folder)
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            int converted = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { folder }))
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                string shader = mat.shader.name;
                if (shader != "Standard" && shader != "Standard (Specular setup)" && !shader.StartsWith("Legacy Shaders/"))
                    continue;

                Convert(mat, lit, shader.StartsWith("Legacy Shaders/Self-Illumin"));
                converted++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[TherapistVR] Converted {converted} materials in {folder} to URP Lit");
            return converted;
        }

        static void Convert(Material mat, Shader lit, bool selfIlluminated)
        {
            // Read Standard values before the shader swap (property blocks persist, but be explicit).
            var albedo = mat.HasProperty(MainTex) ? mat.GetTexture(MainTex) : null;
            var offset = mat.HasProperty(MainTex) ? mat.GetTextureOffset(MainTex) : Vector2.zero;
            var scale = mat.HasProperty(MainTex) ? mat.GetTextureScale(MainTex) : Vector2.one;
            var color = mat.HasProperty(Color) ? mat.GetColor(Color) : UnityEngine.Color.white;
            float mode = mat.HasProperty("_Mode") ? mat.GetFloat("_Mode") : 0f;
            bool hasGlossMap = mat.HasProperty("_MetallicGlossMap") && mat.GetTexture("_MetallicGlossMap") != null;
            float smoothness = hasGlossMap && mat.HasProperty("_GlossMapScale") ? mat.GetFloat("_GlossMapScale")
                : mat.HasProperty("_Glossiness") ? mat.GetFloat("_Glossiness") : 0.5f;

            mat.shader = lit;

            mat.SetTexture("_BaseMap", albedo);
            mat.SetTextureOffset("_BaseMap", offset);
            mat.SetTextureScale("_BaseMap", scale);
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_WorkflowMode", 1f); // metallic

            // Standard _Mode: 0 opaque, 1 cutout, 2 fade, 3 transparent.
            mat.SetFloat("_Surface", mode >= 2f ? 1f : 0f);
            mat.SetFloat("_AlphaClip", mode == 1f ? 1f : 0f);
            mat.SetFloat("_Blend", mode == 3f ? 1f : 0f); // 1 = premultiply, keeps glass reflections visible

            if (selfIlluminated)
            {
                mat.SetTexture("_EmissionMap", albedo);
                mat.SetColor("_EmissionColor", UnityEngine.Color.white);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            }

            bool emissive = mat.HasProperty("_EmissionColor") && mat.GetColor("_EmissionColor").maxColorComponent > 0.01f
                            && (mat.IsKeywordEnabled("_EMISSION") || selfIlluminated);
            mat.SetFloat("_EmissionEnabled", emissive ? 1f : 0f);

            // Let URP derive render states and keywords from the properties above.
            BaseShaderGUI.SetMaterialKeywords(mat, LitGUI.SetMaterialKeywords);
            if (emissive) mat.EnableKeyword("_EMISSION"); else mat.DisableKeyword("_EMISSION");
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
        }
    }
}
