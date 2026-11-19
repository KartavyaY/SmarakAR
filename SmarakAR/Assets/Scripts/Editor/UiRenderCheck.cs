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
    /// disclaimer runs into the home bar, or a button is under 44 pt. Never saves the scene.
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
            return ok;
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
                if (e.resolvedStyle.display == DisplayStyle.None) return;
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
