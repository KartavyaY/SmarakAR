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
    /// Phase 0: renders the spike only. Never saves the scene.
    ///
    /// Batchmode (needs a GPU, so no -nographics; Unity must be closed):
    ///   -executeMethod Smarak.Editor.UiRenderCheck.Run   (output dir via env SMARAK_RENDER_DIR)
    /// </summary>
    public static class UiRenderCheck
    {
        const string k_ScenePath = "Assets/Scenes/SampleScene.unity";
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
            Debug.Log(log.ToString());
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Render(string dir, System.Text.StringBuilder log)
        {
            EditorSceneManager.OpenScene(k_ScenePath, OpenSceneMode.Single);
            var go = GameObject.Find(UiToolkitSpikeBuilder.k_SpikeName);
            var doc = go != null ? go.GetComponent<UIDocument>() : null;
            if (doc == null) { log.AppendLine("FAIL: no spike UIDocument (run UiToolkitSpikeBuilder first)"); return false; }

            var rt = new RenderTexture(k_Width, k_Height, 24, RenderTextureFormat.ARGB32) { name = "UiRenderCheck" };
            var ps = Object.Instantiate(doc.panelSettings);
            ps.targetTexture = rt;
            ps.clearColor = true;
            ps.colorClearValue = new Color(0.62f, 0.56f, 0.47f); // warm floor-ish backdrop, like HudRenderCheck
            doc.panelSettings = ps;

            var root = doc.rootVisualElement;
            if (root == null) { log.AppendLine("FAIL: rootVisualElement null in batchmode"); return false; }
            root.pickingMode = PickingMode.Ignore;
            Smarak.AR.SpikeScreen.Populate(root);
            var safe = root.Q("safe-area");
            safe.style.paddingTop = k_SafeTopPt;
            safe.style.paddingBottom = k_SafeBottomPt;
            root.Q<Label>("diag").text =
                "touch #3 at 590,1300px  EventSystem=UI  Pick=btn-gradient\nclicks: gradient 2, outline 1, float 0\n" +
                "spawn trigger: on, attempts 4, blocked as UI 3\n" +
                "screen 1179x2556px  panel 393x852pt\nsafeArea x0 y102 w1179 h2277px  pad L0 T59 R0 B34pt";

            Pump(root, log);
            var panelBox = root.panel.visualTree.layout;
            log.AppendLine($"panel {panelBox.width:0.0} x {panelBox.height:0.0} units for {k_Width}x{k_Height} px " +
                           $"(expect 393 x 852: 1 unit = 1 pt)");
            var okScale = Mathf.Abs(panelBox.width - 393f) < 1f;

            Shot(rt, dir, "uitk_0_spike", log);
            LogTargets(root, log);

            root.Q("spike-body").style.display = DisplayStyle.None;
            Pump(root, log);
            Shot(rt, dir, "uitk_1_spike_collapsed", log);
            return okScale;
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

        static void LogTargets(VisualElement root, System.Text.StringBuilder log)
        {
            var under = 0;
            root.Query<VisualElement>().Where(e => e is Button || e is Slider).ForEach(e =>
            {
                var b = e.worldBound;
                var small = b.width < 44f || b.height < 44f;
                if (small) under++;
                log.AppendLine($"  target {e.name,-14} {b.width:0} x {b.height:0} pt at ({b.x:0},{b.y:0}){(small ? "  < 44 pt" : "")}");
            });
            log.AppendLine(under == 0 ? "touch targets: all >= 44 pt" : $"touch targets: {under} under 44 pt");
        }
    }
}
