using System.Collections.Generic;
using Smarak.AR;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace Smarak.Editor
{
    /// <summary>
    /// UI Toolkit migration, Phase 1: the shared theme assets (Inter + Material Symbols
    /// FontAssets, PanelTextSettings, PanelSettings at the iPhone 16 393 x 852 pt reference) and the "Smarak UI"
    /// UIDocument (Root.uxml: the AR HUD, Home and the planner form, route and tips) with <see cref="SafeArea"/> and <see cref="HomeScreen"/>. The HUD
    /// screen is driven by <see cref="SmarakHUD"/> and its guide card by <see cref="GuideController"/>, both on the uGUI
    /// HUD root; HudBuilder wires them to this UIDocument.
    /// Not run on its own: HudBuilder calls <see cref="BuildUi"/> after it has built the uGUI HUD, the uGUI Home canvas
    /// (now only the planner pages' host) and AppFlow, so one "Build Demo HUD" run builds everything, in order.
    /// </summary>
    public static class UiToolkitBuilder
    {
        const string k_FontSrc = "Assets/Fonts";
        public const string k_ThemeDir = "Assets/UI/Toolkit/Theme";
        public const string k_FontDir = k_ThemeDir + "/Fonts";
        public const string k_PanelSettingsPath = k_ThemeDir + "/SmarakPanelSettings.asset";
        const string k_TextSettingsPath = k_ThemeDir + "/SmarakTextSettings.asset";
        const string k_ThemePath = k_ThemeDir + "/SmarakRuntime.tss";
        public const string k_RootUxml = "Assets/UI/Toolkit/Root.uxml";
        public const string k_UiName = "Smarak UI";
        const string k_OldSpikeName = "Smarak UI Spike"; // Phase 0 throwaway; removed if a scene still has it
        public static readonly Vector2Int k_Reference = new(393, 852); // iPhone 16 in points

        /// <summary>
        /// Theme + the "Smarak UI" root object, wired to AppFlow and the planner. The scene must already be open
        /// (OpenScene unloads unreferenced assets, which would null the theme). Null (with a FAIL line) on any problem.
        /// </summary>
        public static HomeScreen BuildUi(Scene scene, AppFlow flow, VisitPlanner planner, System.Text.StringBuilder log)
        {
            var panel = BuildTheme(log);
            if (panel == null) return null;
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(k_RootUxml);
            if (uxml == null) { log.Append($"FAIL: {k_RootUxml} did not import\n"); return null; }

            foreach (var go in scene.GetRootGameObjects())
                if (go.name == k_UiName || go.name == k_OldSpikeName)
                {
                    log.Append($"scene: removed old '{go.name}'\n");
                    Object.DestroyImmediate(go);
                }

            var ui = new GameObject(k_UiName);
            var doc = ui.AddComponent<UIDocument>();
            // Serialized fields directly, so the saved scene is exactly what is checked in CheckSaved.
            var so = new SerializedObject(doc);
            so.FindProperty("m_PanelSettings").objectReferenceValue = panel;
            so.FindProperty("sourceAsset").objectReferenceValue = uxml;
            so.ApplyModifiedPropertiesWithoutUndo();
            if (doc.panelSettings != panel) { log.Append("FAIL: UIDocument.panelSettings not set\n"); return null; }
            ui.AddComponent<SafeArea>();
            var home = ui.AddComponent<HomeScreen>();
            var homeSo = new SerializedObject(home);
            homeSo.FindProperty("m_Flow").objectReferenceValue = flow;
            homeSo.FindProperty("m_Planner").objectReferenceValue = planner;
            homeSo.ApplyModifiedPropertiesWithoutUndo();

            // Every element HomeScreen queries must exist in the imported tree.
            var tree = uxml.Instantiate();
            foreach (var name in new[] { HomeScreen.k_Screen, HomeScreen.k_Fact, HomeScreen.k_Plan, HomeScreen.k_Explore })
                if (tree.Q(name) == null) { log.Append($"FAIL: Root.uxml has no element '{name}'\n"); return null; }
            try { HomeScreen.Populate(tree); }
            catch (System.NullReferenceException) { log.Append("FAIL: Home.uxml is missing an icon label HomeScreen.Populate sets\n"); return null; }
            // ...and every element SmarakHUD binds, with the right types, plus one time-of-day chip per preset.
            foreach (var name in SmarakHUD.k_Required)
                if (tree.Q(name) == null) { log.Append($"FAIL: Hud.uxml has no element '{name}'\n"); return null; }
            foreach (var name in new[] { SmarakHUD.k_ReconSlider, SmarakHUD.k_ShadowSlider })
                if (tree.Q<Slider>(name) == null) { log.Append($"FAIL: Hud.uxml '{name}' is not a Slider\n"); return null; }
            foreach (var name in new[] { SmarakHUD.k_HomeButton, SmarakHUD.k_ResetButton, SmarakHUD.k_PlanesButton, SmarakHUD.k_LockButton, SmarakHUD.k_CollapseButton })
                if (tree.Q<Button>(name) == null) { log.Append($"FAIL: Hud.uxml '{name}' is not a Button\n"); return null; }
            foreach (TimeOfDay.Preset p in System.Enum.GetValues(typeof(TimeOfDay.Preset)))
                if (tree.Q<Button>(SmarakHUD.TodName(p)) == null) { log.Append($"FAIL: Hud.uxml has no time-of-day button '{SmarakHUD.TodName(p)}'\n"); return null; }
            try { SmarakHUD.Populate(tree); }
            catch (System.NullReferenceException) { log.Append("FAIL: Hud.uxml is missing an icon label SmarakHUD.Populate sets\n"); return null; }
            // ...and the guide card GuideController binds (migration Phase 3).
            foreach (var name in GuideController.k_Required)
                if (tree.Q(name) == null) { log.Append($"FAIL: Hud.uxml has no guide card element '{name}'\n"); return null; }
            var cardButtons = new List<string> { GuideController.k_Close, GuideController.k_Back, GuideController.k_Next };
            for (var i = 0; i < GuideController.k_ChipCount; i++) cardButtons.Add(GuideController.ChipName(i));
            foreach (var name in cardButtons)
                if (tree.Q<Button>(name) == null) { log.Append($"FAIL: Hud.uxml '{name}' is not a Button\n"); return null; }
            foreach (var name in new[] { GuideController.k_Title, GuideController.k_Question, GuideController.k_Body, GuideController.k_Tag,
                         GuideController.ChipLabelName(0), GuideController.ChipLabelName(1) })
                if (tree.Q<Label>(name) == null) { log.Append($"FAIL: Hud.uxml '{name}' is not a Label\n"); return null; }
            // Inline UXML styles only resolve on a panel, so read the source: the card's element must carry display: none.
            var hudSrc = System.IO.File.ReadAllText("Assets/UI/Toolkit/Screens/Hud.uxml");
            if (!System.Text.RegularExpressions.Regex.IsMatch(hudSrc, $"name=\"{GuideController.k_Card}\"[^>]*style=\"display: none;\""))
            { log.Append("FAIL: Hud.uxml hud-card must start hidden (display: none), or it blocks AR taps before GuideController binds\n"); return null; }
            try { GuideController.Populate(tree); }
            catch (System.NullReferenceException) { log.Append("FAIL: Hud.uxml is missing an icon label GuideController.Populate sets\n"); return null; }
            // ...and the planner form VisitPlanner binds (migration Phase 4), against the planner data.
            foreach (var name in VisitPlanner.FormRequired())
                if (tree.Q(name) == null) { log.Append($"FAIL: PlannerForm.uxml has no element '{name}'\n"); return null; }
            var formButtons = new List<string> { VisitPlanner.k_FormBack, VisitPlanner.k_MakeRoute };
            var formLabels = new List<string> { VisitPlanner.k_City };
            for (var i = 0; i < VisitPlanner.k_StartCards; i++) { formButtons.Add(VisitPlanner.StartName(i)); formLabels.Add(VisitPlanner.StartName(i) + "-name"); formLabels.Add(VisitPlanner.StartName(i) + "-icon"); }
            for (var i = 0; i < VisitPlanner.hourCount; i++) formButtons.Add(VisitPlanner.HourName(i));
            for (var i = 0; i < VisitPlanner.k_DayCount; i++) { formButtons.Add(VisitPlanner.DayName(i)); formLabels.Add(VisitPlanner.DayName(i) + "-sub"); formLabels.Add(VisitPlanner.DayName(i) + "-closed"); formLabels.Add(VisitPlanner.DayName(i) + "-icon"); }
            for (var i = 0; i < VisitPlanner.k_Visitors.Length; i++) formButtons.Add(VisitPlanner.VisitorName(i));
            foreach (var name in formButtons)
                if (tree.Q<Button>(name) == null) { log.Append($"FAIL: PlannerForm.uxml '{name}' is not a Button\n"); return null; }
            foreach (var name in formLabels)
                if (tree.Q<Label>(name) == null) { log.Append($"FAIL: PlannerForm.uxml '{name}' is not a Label\n"); return null; }
            for (var i = 0; i < VisitPlanner.hourCount; i++)
                if (tree.Q<Button>(VisitPlanner.HourName(i)).Q<Label>() == null) { log.Append($"FAIL: PlannerForm.uxml hour option {i} has no Label\n"); return null; }
            for (var i = 0; i < VisitPlanner.k_Visitors.Length; i++)
                if (tree.Q<Button>(VisitPlanner.VisitorName(i)).Q<Label>() == null) { log.Append($"FAIL: PlannerForm.uxml visitor chip {i} has no Label\n"); return null; }
            if (tree.Q(VisitPlanner.HourName(VisitPlanner.hourCount)) != null || tree.Q(VisitPlanner.VisitorName(VisitPlanner.k_Visitors.Length)) != null)
            { log.Append("FAIL: PlannerForm.uxml has more hour or visitor items than VisitPlanner has options\n"); return null; }
            if (planner == null || planner.data == null) { log.Append("FAIL: no VisitPlanner / planner data for the form check\n"); return null; }
            if (planner.data.starts.Length > VisitPlanner.k_StartCards)
            { log.Append($"FAIL: planner data has {planner.data.starts.Length} starts, PlannerForm.uxml has {VisitPlanner.k_StartCards} cards\n"); return null; }
            var formSrc = System.IO.File.ReadAllText("Assets/UI/Toolkit/Screens/PlannerForm.uxml");
            if (!System.Text.RegularExpressions.Regex.IsMatch(formSrc, $"name=\"{VisitPlanner.k_FormScreen}\"[^>]*style=\"display: none;\""))
            { log.Append("FAIL: PlannerForm.uxml plan-form-screen must start hidden (display: none), or it covers Home and the Route page before VisitPlanner binds\n"); return null; }
            try { VisitPlanner.PopulateForm(tree); }
            catch (System.NullReferenceException) { log.Append("FAIL: PlannerForm.uxml is missing an icon label VisitPlanner.PopulateForm sets\n"); return null; }
            // ...and the route page (migration Phase 5): fixed elements, types, hidden start, and the slots VisitPlanner builds.
            foreach (var name in VisitPlanner.RouteRequired())
                if (tree.Q(name) == null) { log.Append($"FAIL: Route.uxml has no element '{name}'\n"); return null; }
            foreach (var name in new[] { VisitPlanner.k_RouteBack, VisitPlanner.k_Directions, VisitPlanner.k_TipsOpen })
                if (tree.Q<Button>(name) == null) { log.Append($"FAIL: Route.uxml '{name}' is not a Button\n"); return null; }
            foreach (var name in new[] { VisitPlanner.k_RouteTitle, VisitPlanner.k_RouteSub, VisitPlanner.k_RouteChipLabel, VisitPlanner.k_Notice, VisitPlanner.k_Footnote })
                if (tree.Q<Label>(name) == null) { log.Append($"FAIL: Route.uxml '{name}' is not a Label\n"); return null; }
            if (tree.Q<ScrollView>(VisitPlanner.k_Scroll) == null) { log.Append($"FAIL: Route.uxml '{VisitPlanner.k_Scroll}' is not a ScrollView\n"); return null; }
            var routeSrc = System.IO.File.ReadAllText("Assets/UI/Toolkit/Screens/Route.uxml");
            if (!System.Text.RegularExpressions.Regex.IsMatch(routeSrc, $"name=\"{VisitPlanner.k_RouteScreen}\"[^>]*style=\"display: none;\""))
            { log.Append("FAIL: Route.uxml route-screen must start hidden (display: none), or it covers Home before VisitPlanner binds\n"); return null; }
            try { VisitPlanner.PopulateRoute(tree); }
            catch (System.NullReferenceException) { log.Append("FAIL: Route.uxml is missing an icon label VisitPlanner.PopulateRoute sets\n"); return null; }
            var slots = planner.data.places.Length;
            VisitPlanner.BuildRouteSlots(tree.Q(VisitPlanner.k_RouteList), slots);
            VisitPlanner.BuildRouteSlots(tree.Q(VisitPlanner.k_RouteList), slots); // a rebind must not double the slots
            if (tree.Q(VisitPlanner.RouteStopName(slots)) != null || tree.Query(VisitPlanner.RouteStopName(0)).ToList().Count != 1 || tree.Q(VisitPlanner.k_RouteLine) == null)
            { log.Append("FAIL: BuildRouteSlots built the wrong number of slots or removed the timeline line\n"); return null; }
            for (var i = 0; i < slots; i++)
            {
                var n = VisitPlanner.RouteStopName(i);
                foreach (var b in new[] { n + "-open", n + "-ar", n + "-map" })
                    if (tree.Q<Button>(b) == null) { log.Append($"FAIL: route slot '{b}' is not a Button\n"); return null; }
                if (tree.Q<Button>(n + "-open").Query<Button>().ToList().Count != 1)
                    { log.Append($"FAIL: route slot {i} nests a button in the summary button\n"); return null; } // Query includes the root itself (Q<Button>() on it returns it)
                foreach (var l in new[] { n + "-time", n + "-name", n + "-detail", n + "-more", n + "-fact", VisitPlanner.RouteTravelName(i) + "-text" })
                    if (tree.Q<Label>(l) == null) { log.Append($"FAIL: route slot label '{l}' missing\n"); return null; }
            }
            // Route text glyphs the Inter FontAsset must draw (the stop hint arrows and the middle dot).
            var inter = AssetDatabase.LoadAssetAtPath<FontAsset>($"{k_FontDir}/Inter Regular.asset");
            foreach (var ch in VisitPlanner.k_More + VisitPlanner.k_Less + "·")
                if (ch != ' ' && (inter == null || !inter.HasCharacter(ch, false, true)))
                { log.Append($"FAIL: Inter Regular has no '{ch}' (U+{(int)ch:X4}) for the route page\n"); return null; }
            log.Append($"route page: {slots} stop slots, elements and glyphs checked\n");
            // ...and the Guide's tips page (migration Phase 6): elements, types, hidden start, icons, and the tag glyphs.
            foreach (var name in VisitPlanner.TipsRequired())
                if (tree.Q(name) == null) { log.Append($"FAIL: Tips.uxml has no element '{name}'\n"); return null; }
            foreach (var name in new[] { VisitPlanner.k_TipsBack, VisitPlanner.k_TipsDone })
                if (tree.Q<Button>(name) == null) { log.Append($"FAIL: Tips.uxml '{name}' is not a Button\n"); return null; }
            if (tree.Q<ScrollView>(VisitPlanner.k_TipsScroll) == null) { log.Append($"FAIL: Tips.uxml '{VisitPlanner.k_TipsScroll}' is not a ScrollView\n"); return null; }
            if (tree.Q(VisitPlanner.TipCardName(VisitPlanner.k_TipCards)) != null) { log.Append("FAIL: Tips.uxml has more tip cards than VisitPlanner.k_TipCards\n"); return null; }
            var tipsSrc = System.IO.File.ReadAllText("Assets/UI/Toolkit/Screens/Tips.uxml");
            if (!System.Text.RegularExpressions.Regex.IsMatch(tipsSrc, $"name=\"{VisitPlanner.k_TipsScreen}\"[^>]*style=\"display: none;\""))
            { log.Append("FAIL: Tips.uxml tips-screen must start hidden (display: none), or it covers Home before VisitPlanner binds\n"); return null; }
            try { VisitPlanner.PopulateTips(tree); }
            catch (System.NullReferenceException) { log.Append("FAIL: Tips.uxml is missing an icon label VisitPlanner.PopulateTips sets\n"); return null; }
            var semiBold = AssetDatabase.LoadAssetAtPath<FontAsset>($"{k_FontDir}/Inter SemiBold.asset");
            foreach (var ch in VisitPlanner.k_TipsLoadingTag + VisitPlanner.LongestAiTag() + "'")
                if (ch != ' ' && (semiBold == null || !semiBold.HasCharacter(ch, false, true)))
                { log.Append($"FAIL: Inter SemiBold has no '{ch}' (U+{(int)ch:X4}) for the tips tag\n"); return null; }
            log.Append($"tips page: {VisitPlanner.k_TipCards} cards, elements and glyphs checked\n");
            log.Append($"ui toolkit: '{k_UiName}' (UIDocument Root.uxml + SafeArea + HomeScreen) wired to AppFlow + VisitPlanner\n");
            return home;
        }

        /// <summary>After the scene is saved: the UIDocument's PanelSettings reference must be in the file.</summary>
        public static bool CheckSaved(string scenePath, System.Text.StringBuilder log)
        {
            var saved = System.IO.File.ReadAllText(scenePath);
            var guid = AssetDatabase.AssetPathToGUID(k_PanelSettingsPath);
            if (!saved.Contains("m_PanelSettings: {fileID: 11400000, guid: " + guid))
            {
                log.Append("FAIL: saved scene has no PanelSettings reference on the UIDocument\n");
                return false;
            }
            log.Append("scene: UIDocument -> SmarakPanelSettings saved\n");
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

            var missing = new List<string>();
            foreach (var c in Icons.All)
                if (!icons.HasCharacter(c[0], false, true))
                    missing.Add($"U+{(int)c[0]:X4}");
            if (missing.Count > 0) { log.Append($"FAIL: Material Symbols has no glyph for {string.Join(", ", missing)}\n"); return null; }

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
            panel.sortingOrder = 100; // above the uGUI canvases
            panel.clearColor = false;
            EditorUtility.SetDirty(panel);
            AssetDatabase.SaveAssets();
            log.Append($"theme: PanelSettings {k_Reference.x}x{k_Reference.y} match width, Inter R/SB/B + Material Symbols fallback, {Icons.All.Length} icons present\n");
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
