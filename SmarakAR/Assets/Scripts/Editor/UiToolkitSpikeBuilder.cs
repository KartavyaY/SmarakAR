using System.Collections.Generic;
using Smarak.AR;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace Smarak.Editor
{
    /// <summary>
    /// UI Toolkit migration Phase 0 (spike). Creates the shared theme assets (Inter + Material Symbols FontAssets,
    /// PanelTextSettings, PanelSettings at the iPhone 16 393 x 852 pt reference) and adds one "Smarak UI Spike"
    /// UIDocument to the scene. Leaves the uGUI HUD, Home and AppFlow untouched. Re-runnable.
    ///
    /// Batchmode (Unity must be closed): -executeMethod Smarak.Editor.UiToolkitSpikeBuilder.BuildBatch
    /// </summary>
    public static class UiToolkitSpikeBuilder
    {
        const string k_ScenePath = "Assets/Scenes/SampleScene.unity";
        const string k_FontSrc = "Assets/Fonts";
        public const string k_ThemeDir = "Assets/UI/Toolkit/Theme";
        public const string k_FontDir = k_ThemeDir + "/Fonts";
        public const string k_PanelSettingsPath = k_ThemeDir + "/SmarakPanelSettings.asset";
        const string k_TextSettingsPath = k_ThemeDir + "/SmarakTextSettings.asset";
        const string k_ThemePath = k_ThemeDir + "/SmarakRuntime.tss";
        const string k_SpikeUxml = "Assets/UI/Toolkit/Spike/Spike.uxml";
        public const string k_SpikeName = "Smarak UI Spike";
        public static readonly Vector2Int k_Reference = new(393, 852); // iPhone 16 in points

        [MenuItem("Smarak/UI Toolkit/Build Spike")]
        public static void BuildMenu()
        {
            var ok = Build(out var report);
            Debug.Log(report);
            EditorUtility.DisplayDialog("UI Toolkit spike", ok ? "Done. See Console." : "FAILED. See Console.", "OK");
        }

        public static void BuildBatch()
        {
            var ok = false;
            string report;
            try { ok = Build(out report); }
            catch (System.Exception e) { report = "[UITK] EXCEPTION " + e; }
            Debug.Log(report);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Build(out string report)
        {
            var log = new System.Text.StringBuilder("[UITK spike]\n");
            // Open the scene first: OpenScene unloads unreferenced assets, which would null the theme loaded below.
            var scene = EditorSceneManager.OpenScene(k_ScenePath, OpenSceneMode.Single);
            var panel = BuildTheme(log);
            if (panel == null) { report = log.Append("FAIL: theme").ToString(); return false; }

            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(k_SpikeUxml);
            if (uxml == null) { report = log.Append($"FAIL: {k_SpikeUxml} did not import").ToString(); return false; }

            foreach (var go in scene.GetRootGameObjects())
                if (go.name == k_SpikeName) Object.DestroyImmediate(go);

            var spike = new GameObject(k_SpikeName);
            var doc = spike.AddComponent<UIDocument>();
            // Serialized fields directly, so the saved scene is exactly what is checked below.
            var so = new SerializedObject(doc);
            so.FindProperty("m_PanelSettings").objectReferenceValue = panel;
            so.FindProperty("sourceAsset").objectReferenceValue = uxml;
            so.ApplyModifiedPropertiesWithoutUndo();
            if (doc.panelSettings != panel) { report = log.Append("FAIL: UIDocument.panelSettings not set").ToString(); return false; }
            spike.AddComponent<SafeArea>();
            spike.AddComponent<SpikeScreen>();
            log.Append($"scene: added '{k_SpikeName}' (UIDocument + SafeArea + SpikeScreen)\n");

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) { report = log.Append("FAIL: scene save").ToString(); return false; }
            AssetDatabase.SaveAssets();
            var saved = System.IO.File.ReadAllText(k_ScenePath);
            var guid = AssetDatabase.AssetPathToGUID(k_PanelSettingsPath);
            if (!saved.Contains("m_PanelSettings: {fileID: 11400000, guid: " + guid))
            {
                report = log.Append($"FAIL: saved scene has no PanelSettings reference (persistent={EditorUtility.IsPersistent(panel)})").ToString();
                return false;
            }
            log.Append("scene: UIDocument -> SmarakPanelSettings saved\n");
            report = log.Append("OK").ToString();
            return true;
        }

        /// <summary>FontAssets, text settings and panel settings shared by every UI Toolkit screen.</summary>
        public static PanelSettings BuildTheme(System.Text.StringBuilder log)
        {
            System.IO.Directory.CreateDirectory(k_FontDir);
            var icons = Font("MaterialSymbolsRounded.ttf", "Material Symbols", log);
            var regular = Font("Inter-Regular.ttf", "Inter Regular", log);
            var semi = Font("Inter-SemiBold.ttf", "Inter SemiBold", log);
            var bold = Font("Inter-Bold.ttf", "Inter Bold", log);
            if (icons == null || regular == null || semi == null || bold == null) return null;
            // Style sheets that point at these fonts imported before the fonts existed on a first run: re-import them.
            foreach (var guid in AssetDatabase.FindAssets("t:StyleSheet", new[] { "Assets/UI/Toolkit" }))
                AssetDatabase.ImportAsset(AssetDatabase.GUIDToAssetPath(guid), ImportAssetOptions.ForceUpdate);

            foreach (var c in new[] { SpikeScreen.IcHome, SpikeScreen.IcHand, SpikeScreen.IcExpand, SpikeScreen.IcCollapse, SpikeScreen.IcLayers })
                if (!icons.HasCharacter(c[0], false, true))
                    log.Append($"WARN icon U+{(int)c[0]:X4} not in Material Symbols\n");

            foreach (var fa in new[] { regular, semi, bold })
            {
                fa.fallbackFontAssetTable = new List<FontAsset> { icons };
                EditorUtility.SetDirty(fa);
            }

            var text = AssetDatabase.LoadAssetAtPath<PanelTextSettings>(k_TextSettingsPath);
            if (text == null)
            {
                text = ScriptableObject.CreateInstance<PanelTextSettings>();
                AssetDatabase.CreateAsset(text, k_TextSettingsPath);
            }
            text.fallbackFontAssets = new List<FontAsset> { regular, icons };
            EditorUtility.SetDirty(text);

            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(k_ThemePath);
            if (theme == null) { log.Append($"FAIL: {k_ThemePath} did not import as a ThemeStyleSheet\n"); return null; }

            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(k_PanelSettingsPath);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panel, k_PanelSettingsPath);
            }
            panel.themeStyleSheet = theme;
            panel.textSettings = text;
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = k_Reference;
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 0f; // match width: 1 panel unit = 1 pt on a 393 pt wide phone
            panel.sortingOrder = 100;
            panel.clearColor = false;
            EditorUtility.SetDirty(panel);
            AssetDatabase.SaveAssets();
            log.Append($"theme: PanelSettings {k_Reference.x}x{k_Reference.y} match width, Inter R/SB/B + Material Symbols fallback\n");
            return panel;
        }

        static FontAsset Font(string ttf, string name, System.Text.StringBuilder log)
        {
            var path = $"{k_FontDir}/{name}.asset";
            var fa = AssetDatabase.LoadAssetAtPath<FontAsset>(path);
            if (fa != null) return fa;
            var font = AssetDatabase.LoadAssetAtPath<Font>($"{k_FontSrc}/{ttf}");
            if (font == null) { log.Append($"FAIL: font {k_FontSrc}/{ttf} missing\n"); return null; }
            fa = FontAsset.CreateFontAsset(font, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
            if (fa == null) { log.Append($"FAIL: CreateFontAsset({ttf})\n"); return null; }
            fa.name = name;
            AssetDatabase.CreateAsset(fa, path);
            foreach (var tex in fa.atlasTextures)
            {
                if (tex == null) continue;
                tex.name = name + " Atlas";
                AssetDatabase.AddObjectToAsset(tex, fa);
            }
            if (fa.material != null)
            {
                fa.material.name = name + " Material";
                AssetDatabase.AddObjectToAsset(fa.material, fa);
            }
            log.Append($"font: created {path}\n");
            return fa;
        }
    }
}
