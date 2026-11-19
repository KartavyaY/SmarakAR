using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Smarak.Editor
{
    /// <summary>
    /// Headless UI Toolkit screenshots at iPhone 16 resolution (1179 x 2556 px, safe area 59 pt top / 34 pt bottom),
    /// through a PanelSettings targetTexture, plus a log of touch targets in points (Apple minimum 44 pt).
    /// Home: rendered with the longest and the shortest "Did you know?" fact; FAILS if the three blocks overlap, the
    /// disclaimer runs into the home bar, or a button is under 44 pt.
    /// AR HUD: searching (longest instruction), controls, collapsed, and locked (longest button labels); FAILS if the
    /// sheet leaves under <see cref="k_MinArRoomPt"/> of AR view under the top bar, runs into the disclaimer or the home
    /// bar, a button label doesn't fit its button, or a target is under 44 pt. Never saves the scene.
    ///
    /// Batchmode (needs a GPU, so no -nographics; Unity must be closed):
    ///   -executeMethod Smarak.Editor.UiRenderCheck.Run   (output dir via env SMARAK_RENDER_DIR)
    /// </summary>
    public static class UiRenderCheck
    {
        const string k_ScenePath = "Assets/Scenes/SampleScene.unity";
        const string k_ContentPath = "Assets/Guide/GuideContent.json";
        const int k_Width = 1179, k_Height = 2556;
        const float k_SafeTopPt = 59f, k_SafeBottomPt = 34f;
        const float k_MinArRoomPt = 200f; // AR view left between the instruction pill and the expanded sheet

        public static void Run()
        {
            var dir = System.Environment.GetEnvironmentVariable("SMARAK_RENDER_DIR") ?? "/private/tmp";
            Directory.CreateDirectory(dir);
            var log = new System.Text.StringBuilder("[UiRender]\n");
            var ok = false;
            if (!Application.isBatchMode)
            {
                Debug.LogError("UiRenderCheck: batchmode only (it rewires the open scene's UIDocument).");
                return;
            }
            try { ok = Render(dir, log); }
            catch (System.Exception e) { log.AppendLine("EXCEPTION " + e); }
            log.AppendLine(ok ? "OK" : "FAILED");
            Debug.Log(log.ToString());
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Render(string dir, System.Text.StringBuilder log)
        {
            EditorSceneManager.OpenScene(k_ScenePath, OpenSceneMode.Single);
            var go = GameObject.Find(UiToolkitBuilder.k_UiName);
            var doc = go != null ? go.GetComponent<UIDocument>() : null;
            if (doc == null) { log.AppendLine("FAIL: no 'Smarak UI' UIDocument (run Smarak > Build Demo HUD first)"); return false; }
            var content = Smarak.AR.GuideContent.Parse(AssetDatabase.LoadAssetAtPath<TextAsset>(k_ContentPath).text);
            if (content?.homeFacts == null || content.homeFacts.Length == 0) { log.AppendLine("FAIL: no homeFacts"); return false; }

            var rt = new RenderTexture(k_Width, k_Height, 24, RenderTextureFormat.ARGB32) { name = "UiRenderCheck" };
            var ps = Object.Instantiate(doc.panelSettings);
            ps.targetTexture = rt;
            ps.clearColor = true;
            ps.colorClearValue = new Color(0.62f, 0.56f, 0.47f); // warm floor-ish backdrop: shows anything see-through
            doc.panelSettings = ps;

            var root = doc.rootVisualElement;
            if (root == null) { log.AppendLine("FAIL: rootVisualElement null in batchmode"); return false; }
            root.pickingMode = PickingMode.Ignore;
            Smarak.AR.HomeScreen.Populate(root);
            root.Query(className: Smarak.AR.SafeArea.k_Class).ForEach(e =>
                Smarak.AR.SafeArea.Apply(e, new Vector4(0f, k_SafeTopPt, 0f, k_SafeBottomPt)));

            Pump(root, log);
            var panelBox = root.panel.visualTree.layout;
            log.AppendLine($"panel {panelBox.width:0.0} x {panelBox.height:0.0} units for {k_Width}x{k_Height} px " +
                           $"(expect 393 x 852: 1 unit = 1 pt)");
            var ok = Mathf.Abs(panelBox.width - 393f) < 1f;

            var facts = content.homeFacts.OrderBy(f => f.Length).ToArray();
            var fact = root.Q<Label>(Smarak.AR.HomeScreen.k_Fact);
            foreach (var (text, tag) in new[] { (facts[facts.Length - 1], "longest"), (facts[0], "shortest") })
            {
                fact.text = text;
                Pump(root, log);
                Shot(rt, dir, $"uitk_home_{tag}_fact", log);
                ok &= CheckHome(root, panelBox.height, tag, log);
            }
            ok &= LogTargets(root, log);
            ok &= SmokeHud(root, log);
            ok &= RenderHud(root, rt, dir, panelBox.height, log);
            return ok;
        }

        /// <summary>The AR HUD states SmarakHUD can show, with Home hidden (as in AR).</summary>
        static bool RenderHud(VisualElement root, RenderTexture rt, string dir, float panelHeight, System.Text.StringBuilder log)
        {
            root.Q(Smarak.AR.HomeScreen.k_Screen).style.display = DisplayStyle.None;
            root.Q(Smarak.AR.SmarakHUD.k_Screen).style.display = DisplayStyle.Flex;
            Smarak.AR.SmarakHUD.Populate(root);
            var instruction = root.Q<Label>(Smarak.AR.SmarakHUD.k_Instruction);
            var sheet = root.Q(Smarak.AR.SmarakHUD.k_Sheet);
            var sliders = root.Q(Smarak.AR.SmarakHUD.k_Sliders);
            void Tod(Smarak.AR.TimeOfDay.Preset on)
            {
                foreach (Smarak.AR.TimeOfDay.Preset p in System.Enum.GetValues(typeof(Smarak.AR.TimeOfDay.Preset)))
                    root.Q<Button>(Smarak.AR.SmarakHUD.TodName(p)).EnableInClassList(Smarak.AR.SmarakHUD.k_TodOnClass, p == on);
            }
            var ok = true;

            // Every instruction must fit the pill on one line (the shortest one sets the line height).
            var texts = new[] { Smarak.AR.SmarakHUD.k_FindTable, Smarak.AR.SmarakHUD.k_TapToPlace, Smarak.AR.SmarakHUD.k_MarkerSeen,
                Smarak.AR.SmarakHUD.k_Interact, Smarak.AR.SmarakHUD.k_Locked };
            var pillEl = root.Q("hud-instruction-pill");
            instruction.text = texts.OrderBy(t => t.Length).First();
            Pump(root, log);
            var oneLine = pillEl.worldBound.height;
            foreach (var t in texts)
            {
                instruction.text = t;
                Pump(root, log);
                var h = pillEl.worldBound.height;
                if (h > oneLine + 1f) { log.AppendLine($"FAIL: instruction wraps ({h:0} pt pill, one line is {oneLine:0}): '{t}'"); ok = false; }
            }
            log.AppendLine($"instruction pill: one line = {oneLine:0} pt, all {texts.Length} instructions checked");

            // 1. Searching: no sheet, the longest "not placed yet" instruction.
            sheet.style.display = DisplayStyle.None;
            instruction.text = new[] { Smarak.AR.SmarakHUD.k_FindTable, Smarak.AR.SmarakHUD.k_TapToPlace, Smarak.AR.SmarakHUD.k_MarkerSeen }
                .OrderByDescending(t => t.Length).First();
            Pump(root, log);
            Shot(rt, dir, "uitk_hud_1_searching", log);
            ok &= CheckHud(root, panelHeight, "searching", false, log);

            // 2. Placed: sheet expanded, values as SmarakHUD starts them.
            sheet.style.display = DisplayStyle.Flex;
            sliders.style.display = DisplayStyle.Flex;
            instruction.text = Smarak.AR.SmarakHUD.k_Interact;
            root.Q<Slider>(Smarak.AR.SmarakHUD.k_ReconSlider).SetValueWithoutNotify(1f);
            root.Q<Slider>(Smarak.AR.SmarakHUD.k_ShadowSlider).SetValueWithoutNotify(0.6f);
            root.Q<Label>(Smarak.AR.SmarakHUD.k_ReconValue).text = "100%";
            root.Q<Label>(Smarak.AR.SmarakHUD.k_ShadowValue).text = "60%";
            Tod(Smarak.AR.TimeOfDay.Preset.Live);
            Pump(root, log);
            Shot(rt, dir, "uitk_hud_2_controls", log);
            ok &= CheckHud(root, panelHeight, "controls", true, log);
            ok &= LogTargets(root, log);

            // 3. Collapsed: header + buttons.
            sliders.style.display = DisplayStyle.None;
            root.Q(Smarak.AR.SmarakHUD.k_CollapseIcon).style.rotate = new Rotate(180f);
            Pump(root, log);
            Shot(rt, dir, "uitk_hud_3_collapsed", log);
            ok &= CheckHud(root, panelHeight, "collapsed", false, log);

            // 4. Locked, planes hidden, Moon, a mid reconstruction value: the longest labels on every button.
            sliders.style.display = DisplayStyle.Flex;
            root.Q(Smarak.AR.SmarakHUD.k_CollapseIcon).style.rotate = new Rotate(0f);
            instruction.text = Smarak.AR.SmarakHUD.k_Locked;
            root.Q<Label>(Smarak.AR.SmarakHUD.k_LockLabel).text = "Unlock";
            root.Q<Label>(Smarak.AR.SmarakHUD.k_LockIcon).text = Smarak.AR.Icons.LockOpen;
            root.Q<Label>(Smarak.AR.SmarakHUD.k_PlanesLabel).text = "Show planes";
            root.Q<Label>(Smarak.AR.SmarakHUD.k_PlanesIcon).text = Smarak.AR.Icons.Visible;
            root.Q<Slider>(Smarak.AR.SmarakHUD.k_ReconSlider).SetValueWithoutNotify(0.45f);
            root.Q<Slider>(Smarak.AR.SmarakHUD.k_ShadowSlider).SetValueWithoutNotify(0f);
            root.Q<Label>(Smarak.AR.SmarakHUD.k_ReconValue).text = "45%";
            root.Q<Label>(Smarak.AR.SmarakHUD.k_ShadowValue).text = "Off";
            Tod(Smarak.AR.TimeOfDay.Preset.Moon);
            Pump(root, log);
            Shot(rt, dir, "uitk_hud_4_locked", log);
            ok &= CheckHud(root, panelHeight, "locked", true, log);
            ok &= LogTargets(root, log);
            return ok;
        }

        /// <summary>
        /// Runs the scene's real SmarakHUD view code (Bind, a collapse toggle, Unbind) against this UIDocument, so the
        /// wiring (m_Ui, m_TimeOfDay, element names and types) is proven before a device test. Edit mode: nothing is
        /// placed, no planes, no marker, so the sheet must be hidden and the instruction is the "find a table" one.
        /// </summary>
        static bool SmokeHud(VisualElement root, System.Text.StringBuilder log)
        {
            var hud = Object.FindAnyObjectByType<Smarak.AR.SmarakHUD>(FindObjectsInactive.Include);
            if (hud == null) { log.AppendLine("FAIL: no SmarakHUD in the scene"); return false; }
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.NonPublic;
            void Call(string m) => typeof(Smarak.AR.SmarakHUD).GetMethod(m, inst).Invoke(hud, null);
            var ok = true;
            void Expect(bool cond, string what) { if (!cond) { log.AppendLine("FAIL: SmarakHUD smoke: " + what); ok = false; } }

            var bound = (bool)typeof(Smarak.AR.SmarakHUD).GetMethod("Bind", inst).Invoke(hud, null);
            Expect(bound, "Bind returned false (m_Ui unset or no hud-screen)");
            if (!bound) return false;
            Expect(root.Q(Smarak.AR.SmarakHUD.k_Screen).style.display == DisplayStyle.Flex, "hud-screen not shown after Bind");
            Expect(root.Q(Smarak.AR.SmarakHUD.k_Sheet).style.display == DisplayStyle.None, "sheet shown with nothing placed");
            Expect(root.Q<Label>(Smarak.AR.SmarakHUD.k_Instruction).text == Smarak.AR.SmarakHUD.k_FindTable, "instruction is not the find-a-table one");
            Expect(root.Q<Label>(Smarak.AR.SmarakHUD.k_ReconValue).text == "100%", "reconstruction value not 100%");
            Expect(root.Q<Label>(Smarak.AR.SmarakHUD.k_ShadowValue).text == "60%", "shadow value not 60%");
            Expect(root.Q<Label>(Smarak.AR.SmarakHUD.k_LockLabel).text == "Lock", "lock label not Lock");
            Expect(root.Q<Label>(Smarak.AR.SmarakHUD.k_PlanesLabel).text == "Hide planes", "planes label not Hide planes");
            foreach (Smarak.AR.TimeOfDay.Preset p in System.Enum.GetValues(typeof(Smarak.AR.TimeOfDay.Preset)))
                Expect(root.Q(Smarak.AR.SmarakHUD.TodName(p)).ClassListContains(Smarak.AR.SmarakHUD.k_TodOnClass) == (p == Smarak.AR.TimeOfDay.Preset.Live),
                    $"time chip '{p}' highlight wrong");
            Call("OnToggleCollapse");
            Expect(root.Q(Smarak.AR.SmarakHUD.k_Sliders).style.display == DisplayStyle.None, "collapse did not hide the sliders");
            Call("OnToggleCollapse");
            Expect(root.Q(Smarak.AR.SmarakHUD.k_Sliders).style.display == DisplayStyle.Flex, "expand did not show the sliders");
            // Picking: AR gaps must fall through (null), controls must catch taps. Needs layout, so pump first.
            root.Q(Smarak.AR.HomeScreen.k_Screen).style.display = DisplayStyle.None;
            root.Q(Smarak.AR.SmarakHUD.k_Sheet).style.display = DisplayStyle.Flex;
            Pump(root, log);
            VisualElement PickCentre(VisualElement e) => root.panel.Pick(e.worldBound.center);
            var sheetBox = root.Q(Smarak.AR.SmarakHUD.k_Sheet).worldBound;
            var topBox = root.Q("hud-top").worldBound;
            var gap = new Vector2(196f, (topBox.yMax + sheetBox.yMin) / 2f);
            Expect(root.panel.Pick(gap) == null, $"AR gap at {gap} is picked by '{root.panel.Pick(gap)?.name}'");
            var besideHome = new Vector2(150f, root.Q(Smarak.AR.SmarakHUD.k_HomeButton).worldBound.center.y);
            Expect(root.panel.Pick(besideHome) == null, $"top bar gap is picked by '{root.panel.Pick(besideHome)?.name}'");
            Expect(PickCentre(root.Q("hud-disclaimer")) == null, "disclaimer catches taps");
            foreach (var n in new[] { Smarak.AR.SmarakHUD.k_HomeButton, Smarak.AR.SmarakHUD.k_LockButton, Smarak.AR.SmarakHUD.TodName(Smarak.AR.TimeOfDay.Preset.Dawn) })
            {
                var hit = PickCentre(root.Q(n));
                var under = hit;
                while (under != null && under.name != n) under = under.parent;
                Expect(under != null, $"'{n}' does not catch taps (picked '{hit?.name}')");
            }
            Expect(PickCentre(root.Q("hud-instruction-pill")) != null, "instruction pill lets taps through");
            Expect(root.panel.Pick(new Vector2(sheetBox.xMin + 6f, sheetBox.center.y)) != null, "sheet edge lets taps through");
            root.Q(Smarak.AR.SmarakHUD.k_Sheet).style.display = DisplayStyle.None;
            root.Q(Smarak.AR.HomeScreen.k_Screen).style.display = DisplayStyle.Flex;

            // Home -> AR -> Home cycle: unbind, collapse while hidden, bind again; state comes back, no double handlers.
            Call("Unbind");
            Expect(root.Q(Smarak.AR.SmarakHUD.k_Screen).style.display == DisplayStyle.None, "hud-screen still shown after Unbind");
            Call("OnToggleCollapse");
            typeof(Smarak.AR.SmarakHUD).GetMethod("Bind", inst).Invoke(hud, null);
            Expect(root.Q(Smarak.AR.SmarakHUD.k_Sliders).style.display == DisplayStyle.None, "collapse not restored on rebind");
            // Exactly one handler per button after the second Bind (Clickable.clicked's backing delegate).
            foreach (var n in new[] { Smarak.AR.SmarakHUD.k_CollapseButton, Smarak.AR.SmarakHUD.k_ResetButton, Smarak.AR.SmarakHUD.TodName(Smarak.AR.TimeOfDay.Preset.Live) })
            {
                var clickable = root.Q<Button>(n).clickable;
                var field = typeof(Clickable).GetField("clicked", BindingFlags.Instance | BindingFlags.NonPublic);
                var handlers = (field?.GetValue(clickable) as System.Delegate)?.GetInvocationList().Length ?? -1;
                if (handlers < 0) log.AppendLine($"  (could not read handler count for '{n}')");
                else Expect(handlers == 1, $"'{n}' has {handlers} click handlers after rebind");
            }
            Call("Unbind");
            Expect(root.Q(Smarak.AR.SmarakHUD.k_Screen).style.display == DisplayStyle.None, "hud-screen still shown after the second Unbind");
            log.AppendLine(ok ? "SmarakHUD smoke: Bind / collapse / Unbind OK (wired to the scene's UIDocument)" : "SmarakHUD smoke FAILED");
            return ok;
        }

        /// <summary>
        /// Layout checks for one HUD state: AR room between the top block and the sheet (expanded only), sheet above the
        /// disclaimer, disclaimer above the home bar, top block inside the screen, and every label inside its button.
        /// </summary>
        static bool CheckHud(VisualElement root, float panelHeight, string tag, bool expanded, System.Text.StringBuilder log)
        {
            var ok = true;
            var top = root.Q("hud-top").worldBound;
            var pill = root.Q("hud-instruction-pill").worldBound;
            var disclaimer = root.Q("hud-disclaimer").worldBound;
            var sheetEl = root.Q(Smarak.AR.SmarakHUD.k_Sheet);
            var bottomRoom = panelHeight - k_SafeBottomPt - disclaimer.yMax;
            var line = $"hud ({tag}): top block {top.yMin:0}-{top.yMax:0} (pill {pill.width:0} x {pill.height:0} pt), " +
                       $"disclaimer ends {disclaimer.yMax:0} ({bottomRoom:0} pt above the home bar)";
            if (bottomRoom < -0.5f) { log.AppendLine($"FAIL: hud ({tag}) disclaimer runs into the home bar"); ok = false; }
            if (pill.xMin < -0.5f || pill.xMax > 393.5f) { log.AppendLine($"FAIL: hud ({tag}) instruction pill wider than the screen"); ok = false; }
            if (Shown(sheetEl))
            {
                var sheet = sheetEl.worldBound;
                var room = sheet.yMin - top.yMax;
                line += $", sheet {sheet.yMin:0}-{sheet.yMax:0} ({sheet.height:0} pt), AR room {room:0} pt";
                if (sheet.yMax > disclaimer.yMin + 0.5f) { log.AppendLine($"FAIL: hud ({tag}) sheet overlaps the disclaimer"); ok = false; }
                if (expanded && room < k_MinArRoomPt) { log.AppendLine($"FAIL: hud ({tag}) leaves only {room:0} pt of AR view (< {k_MinArRoomPt})"); ok = false; }
                ok &= LabelsFit(root.Q("hud-actions"), tag, log);
                if (Shown(root.Q(Smarak.AR.SmarakHUD.k_Sliders))) ok &= LabelsFit(root.Q("hud-tod"), tag, log);
            }
            log.AppendLine(line);
            return ok;
        }

        /// <summary>Each button's children (text measured unwrapped) plus its padding must fit inside the button.</summary>
        static bool LabelsFit(VisualElement row, string tag, System.Text.StringBuilder log)
        {
            var ok = true;
            foreach (var b in row.Query<Button>().ToList())
            {
                var s = b.resolvedStyle;
                var need = s.paddingLeft + s.paddingRight + s.borderLeftWidth + s.borderRightWidth;
                foreach (var c in b.Children())
                {
                    var cs = c.resolvedStyle;
                    var w = c is TextElement t
                        ? t.MeasureTextSize(t.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x
                        : c.layout.width;
                    if (c.ClassListContains("seg__label")) w += 8f; // the chip needs a little air around its word
                    need += w + cs.marginLeft + cs.marginRight;
                }
                var have = b.worldBound.width;
                if (need > have + 0.5f) { log.AppendLine($"FAIL: hud ({tag}) '{b.name}' needs {need:0} pt, has {have:0}"); ok = false; }
                else log.AppendLine($"  fit {b.name,-20} {need:0} of {have:0} pt");
            }
            return ok;
        }

        static bool Shown(VisualElement e)
        {
            for (var x = e; x != null; x = x.parent)
                if (x.resolvedStyle.display == DisplayStyle.None) return false;
            return true;
        }

        /// <summary>Hero, steps and footer must not overlap, and the disclaimer must end above the home bar.</summary>
        static bool CheckHome(VisualElement root, float panelHeight, string tag, System.Text.StringBuilder log)
        {
            var hero = root.Q("home-hero").worldBound;
            var steps = root.Q("home-steps").worldBound;
            var footer = root.Q("home-footer").worldBound;
            var disclaimer = root.Q("home-disclaimer").worldBound;
            var gapTop = steps.yMin - hero.yMax;
            var gapBottom = footer.yMin - steps.yMax;
            var bottomRoom = panelHeight - k_SafeBottomPt - disclaimer.yMax;
            log.AppendLine($"home ({tag} fact): hero ends {hero.yMax:0}, steps {steps.yMin:0}-{steps.yMax:0}, footer from {footer.yMin:0}, " +
                           $"gaps {gapTop:0} / {gapBottom:0} pt, disclaimer ends {disclaimer.yMax:0} ({bottomRoom:0} pt above the home bar)");
            var ok = gapTop >= 8f && gapBottom >= 8f && bottomRoom >= -0.5f;
            if (!ok) log.AppendLine($"FAIL: home layout overflows with the {tag} fact");
            return ok;
        }

        // ---- headless panel update + repaint (internal API, via reflection) ------------------------------------

        static bool s_Logged;

        static void Pump(VisualElement root, System.Text.StringBuilder log)
        {
            var asm = typeof(VisualElement).Assembly;
            var util = asm.GetType("UnityEngine.UIElements.UIElementsRuntimeUtility");
            const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            if (!s_Logged)
            {
                s_Logged = true;
                if (util != null)
                    log.AppendLine("UIElementsRuntimeUtility: " + string.Join(", ", util.GetMethods(any & ~BindingFlags.Instance)
                        .Where(m => m.GetParameters().Length <= 1).Select(m => m.Name + "(" + string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name)) + ")").Distinct()));
                var pt = root.panel.GetType();
                log.AppendLine($"panel type {pt.FullName}: " + string.Join(", ", AllMethods(pt)
                    .Where(m => m.GetParameters().Length == 0 && (m.Name.Contains("Render") || m.Name.Contains("Repaint") || m.Name.Contains("Validate") || m.Name.Contains("Update") || m.Name.Contains("Tick")))
                    .Select(m => m.Name).Distinct()));
            }

            for (var i = 0; i < 4; i++)
            {
                Invoke(util, null, "UpdatePanels", log);
                Invoke(root.panel.GetType(), root.panel, "ValidateLayout", log);
                Invoke(root.panel.GetType(), root.panel, "UpdateAnimations", log);
                Invoke(root.panel.GetType(), root.panel, "UpdateBindings", log);
                Invoke(root.panel.GetType(), root.panel, "ValidateLayout", log);
                if (!Invoke(util, null, "RepaintPanels", log, false))
                    Invoke(util, null, "RenderOffscreenPanels", log);
                if (!Invoke(root.panel.GetType(), root.panel, "Render", log))
                    Invoke(root.panel.GetType(), root.panel, "Repaint", log, new Event());
            }
        }

        static System.Collections.Generic.IEnumerable<MethodInfo> AllMethods(System.Type t)
        {
            for (; t != null; t = t.BaseType)
                foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    yield return m;
        }

        static readonly System.Collections.Generic.HashSet<string> s_Reported = new();

        static bool Invoke(System.Type t, object target, string name, System.Text.StringBuilder log, params object[] args)
        {
            if (t == null) return false;
            var types = args.Select(a => a.GetType()).ToArray();
            MethodInfo m = null;
            for (var cur = t; cur != null && m == null; cur = cur.BaseType)
                m = cur.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(x => x.Name == name && x.IsStatic == (target == null) &&
                                         x.GetParameters().Select(p => p.ParameterType).SequenceEqual(types));
            if (m == null) return false;
            try { m.Invoke(target, args); }
            catch (TargetInvocationException e)
            {
                if (s_Reported.Add(name)) log.AppendLine($"  {name} threw {e.InnerException?.GetType().Name}: {e.InnerException?.Message}");
                return false;
            }
            if (s_Reported.Add(name + "+")) log.AppendLine($"  called {t.Name}.{name}");
            return true;
        }

        // ---- output -------------------------------------------------------------------------------------------

        static void Shot(RenderTexture rt, string dir, string name, System.Text.StringBuilder log)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            // Blank check: a render that never happened leaves one flat colour.
            var px = tex.GetPixels32();
            var first = px[0];
            var distinct = px.Any(p => Mathf.Abs(p.r - first.r) + Mathf.Abs(p.g - first.g) + Mathf.Abs(p.b - first.b) > 30);
            var path = Path.Combine(dir, name + ".png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            log.AppendLine($"{(distinct ? "wrote" : "BLANK")} {path}");
        }

        static bool LogTargets(VisualElement root, System.Text.StringBuilder log)
        {
            var under = 0;
            root.Query<VisualElement>().Where(e => e is Button || e is Slider).ForEach(e =>
            {
                if (!Shown(e)) return;
                var b = e.worldBound;
                var small = b.width < 44f || b.height < 44f;
                if (small) under++;
                log.AppendLine($"  target {e.name,-16} {b.width:0} x {b.height:0} pt at ({b.x:0},{b.y:0}){(small ? "  < 44 pt" : "")}");
            });
            log.AppendLine(under == 0 ? "touch targets: all >= 44 pt" : $"FAIL: {under} touch targets under 44 pt");
            return under == 0;
        }
    }
}
