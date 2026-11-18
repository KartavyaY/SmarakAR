using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace Smarak.Editor
{
    /// <summary>
    /// Headless HUD screenshots at iPhone 16 resolution (1179 x 2556 px, safe area 59 pt top / 34 pt bottom),
    /// plus a log of every button and slider's size in points (Apple's minimum touch target is 44 pt).
    /// Renders the HUD states the scene cannot show in edit mode: searching, controls (and collapsed, if the
    /// HUD has a "Slider Group"), and the guide card with the longest fact. Never saves the scene.
    ///
    /// Batchmode (needs a GPU, so no -nographics; Unity must be closed):
    ///   -executeMethod Smarak.Editor.HudRenderCheck.Run   (output dir via env SMARAK_RENDER_DIR)
    /// </summary>
    public static class HudRenderCheck
    {
        const string k_ScenePath = "Assets/Scenes/SampleScene.unity";
        const string k_ContentPath = "Assets/Guide/GuideContent.json";
        const int k_Width = 1179, k_Height = 2556;
        const float k_PxPerPt = 3f;
        const float k_SafeTopPt = 59f, k_SafeBottomPt = 34f;

        public static void Run()
        {
            var dir = System.Environment.GetEnvironmentVariable("SMARAK_RENDER_DIR") ?? "/private/tmp";
            Directory.CreateDirectory(dir);
            var log = new System.Text.StringBuilder("[HudRender]\n");
            var ok = true;
            if (!Application.isBatchMode)
            {
                // It rewires the open scene's canvas and never restores it; a later save would keep that.
                Debug.LogError("HudRenderCheck: batchmode only (it modifies the open scene).");
                return;
            }
            try
            {
                ok = Render(dir, log);
            }
            catch (System.Exception e)
            {
                log.AppendLine("EXCEPTION " + e);
                ok = false;
            }
            Debug.Log(log.ToString());
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Render(string dir, System.Text.StringBuilder log)
        {
            EditorSceneManager.OpenScene(k_ScenePath, OpenSceneMode.Single);
            Transform hud = null;
            foreach (var t in Object.FindObjectsByType<RectTransform>(FindObjectsInactive.Include))
                if (t.name == "Smarak HUD") hud = t;
            if (hud == null) { log.AppendLine("FAIL: no Smarak HUD"); return false; }
            var canvas = hud.GetComponentInParent<Canvas>(true).rootCanvas;

            // Camera-space canvas at device resolution, scaled exactly like the CanvasScaler would on the phone.
            var rt = new RenderTexture(k_Width, k_Height, 24, RenderTextureFormat.ARGB32);
            var camGo = new GameObject("HudRenderCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.62f, 0.56f, 0.47f); // warm floor-ish backdrop
            cam.orthographic = true;
            cam.targetTexture = rt;
            cam.cullingMask = 1 << canvas.gameObject.layer;

            var scaler = canvas.GetComponent<CanvasScaler>();
            var scale = ScaleFor(scaler, log);
            if (scaler != null) scaler.enabled = false;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 1f;
            canvas.scaleFactor = scale;

            // Safe area in place of SafeAreaFitter (Screen.safeArea is meaningless in batchmode).
            var fitter = hud.GetComponent<Smarak.AR.SafeAreaFitter>();
            if (fitter != null) fitter.enabled = false;
            var hudRt = (RectTransform)hud;
            hudRt.anchorMin = new Vector2(0f, k_SafeBottomPt * k_PxPerPt / k_Height);
            hudRt.anchorMax = new Vector2(1f, 1f - k_SafeTopPt * k_PxPerPt / k_Height);
            hudRt.offsetMin = hudRt.offsetMax = Vector2.zero;

            // Other template UI off: only the HUD is under test.
            foreach (Transform child in canvas.transform)
                if (child != hud) child.gameObject.SetActive(false);

            Canvas.ForceUpdateCanvases();
            var canvasRect = ((RectTransform)canvas.transform).rect;
            log.AppendLine($"canvas {canvasRect.width:0.0} x {canvasRect.height:0.0} units, scale {scale:0.000} px/unit, " +
                           $"1 unit = {scale / k_PxPerPt:0.000} pt, 44 pt = {44f * k_PxPerPt / scale:0} units");

            var instruction = Find<TMP_Text>(hud, "Instruction");
            var controls = FindGo(hud, "Controls Panel");
            var card = FindGo(hud, "Guide Card");
            var sliderGroup = FindGo(hud, "Slider Group");

            // 1. Searching: banner only.
            SetActive(controls, false); SetActive(card, false);
            if (instruction != null) instruction.text = "Point at the Smarak marker, or tap the table";
            Shot(cam, rt, dir, "hud_1_searching", log);

            // 2. Placed: controls expanded.
            SetActive(controls, true);
            if (instruction != null) instruction.text = "Pinch to scale · twist to rotate · drag to move";
            if (sliderGroup != null) sliderGroup.SetActive(true);
            // Value labels are filled by SmarakHUD at runtime; show what Start would.
            var recon = Find<TMP_Text>(hud, "Reconstruction Value"); if (recon != null) recon.text = "100%";
            var shadow = Find<TMP_Text>(hud, "Shadows Value"); if (shadow != null) shadow.text = "60%";
            Shot(cam, rt, dir, "hud_2_controls", log);
            LogTargets(hud, scale, log);

            // 3. Collapsed (new HUD only).
            if (sliderGroup != null)
            {
                sliderGroup.SetActive(false);
                Shot(cam, rt, dir, "hud_3_collapsed", log);
                sliderGroup.SetActive(true);
            }

            // 4. Guide card with the longest fact.
            SetActive(controls, false);
            SetActive(card, true);
            if (instruction != null) instruction.text = "Tap a part of the Taj to learn about it";
            var content = Smarak.AR.GuideContent.Parse(AssetDatabase.LoadAssetAtPath<TextAsset>(k_ContentPath).text);
            string longest = "", title = "";
            Smarak.AR.GuidePart longestPart = null;
            foreach (var p in content.parts)
                foreach (var f in p.facts)
                    if (f.Length > longest.Length) { longest = f; title = p.title; longestPart = p; }
            // Chip labels as GuideController sets them for that part.
            for (var i = 0; i < 2; i++)
            {
                var chipGo = FindGo(hud, $"Card Question {i + 1}");
                var chipLabel = chipGo != null ? chipGo.GetComponentInChildren<TMP_Text>(true) : null;
                if (chipLabel != null && longestPart?.questions != null && i < longestPart.questions.Length)
                    chipLabel.text = longestPart.questions[i].q;
            }
            var cardTitle = Find<TMP_Text>(hud, "Card Title");
            var cardBody = Find<TMP_Text>(hud, "Card Body");
            var cardPage = Find<TMP_Text>(hud, "Card Page");
            if (cardTitle != null) cardTitle.text = title;
            if (cardBody != null) cardBody.text = longest;
            if (cardPage != null) cardPage.text = "2 / 4";
            Shot(cam, rt, dir, "hud_4_card", log);
            LogTargets(hud, scale, log);

            if (cardBody != null)
            {
                // Every fact, not just the longest string: wrapping depends on the words.
                cardBody.ForceMeshUpdate();
                var width = cardBody.rectTransform.rect.width;
                var have = cardBody.rectTransform.rect.height;
                var needed = 0f;
                foreach (var p in content.parts)
                    foreach (var f in p.facts)
                    {
                        var h = cardBody.GetPreferredValues(f, width, 0f).y;
                        needed = Mathf.Max(needed, h);
                        if (h > have + 0.5f) { log.AppendLine($"FAIL: fact overflows the card body ({h:0} of {have:0}): {f}"); return false; }
                    }
                log.AppendLine($"card body: tallest fact needs {needed:0} of {have:0} units");

                // Answers: every offline one must fit; the 50-word sample is what sized the body.
                foreach (var p in content.parts)
                    foreach (var q in p.questions ?? System.Array.Empty<Smarak.AR.GuideQuestion>())
                    {
                        var h = cardBody.GetPreferredValues(Smarak.AR.GuideController.AnswerText(q.q, q.answer), width, 0f).y;
                        if (h > have + 0.5f) { log.AppendLine($"FAIL: offline answer overflows the card body ({h:0} of {have:0}): {q.q}"); return false; }
                    }
                var askQ = longestPart?.questions != null && longestPart.questions.Length > 0 ? longestPart.questions[0] : null;
                if (askQ != null)
                {
                    var sampleH = cardBody.GetPreferredValues(Smarak.AR.GuideController.AnswerText(askQ.q, HudBuilder.k_SampleAnswer), width, 0f).y;
                    log.AppendLine($"card body: 50-word sample answer needs {sampleH:0} of {have:0} units");
                    if (sampleH > have + 0.5f) { log.AppendLine("FAIL: the 50-word sample answer overflows the card body"); return false; }
                    cardBody.text = Smarak.AR.GuideController.AnswerText(askQ.q, Smarak.AR.GuideController.k_LoadingBody);
                    if (cardPage != null) cardPage.text = Smarak.AR.GuideController.k_TagLoading;
                    Shot(cam, rt, dir, "hud_4_card_ask_loading", log);
                    cardBody.text = Smarak.AR.GuideController.AnswerText(askQ.q, HudBuilder.k_SampleAnswer);
                    if (cardPage != null) cardPage.text = Smarak.AR.GuideController.k_TagAI;
                    Shot(cam, rt, dir, "hud_4_card_ask_ai", log);
                    cardBody.text = Smarak.AR.GuideController.AnswerText(askQ.q, askQ.answer);
                    if (cardPage != null) cardPage.text = Smarak.AR.GuideController.k_TagOffline;
                    Shot(cam, rt, dir, "hud_4_card_ask_offline", log);
                    LogTargets(hud, scale, log);
                }
            }

            // 5. Home screen (the app's first screen), if this scene has one.
            Transform home = null;
            foreach (Transform child in canvas.transform)
                if (child.name == "Smarak Home") home = child;
            if (home != null)
            {
                hud.gameObject.SetActive(false);
                home.gameObject.SetActive(true);
                var homeSafe = home.Find("Home Safe Area");
                if (homeSafe != null)
                {
                    var homeFitter = homeSafe.GetComponent<Smarak.AR.SafeAreaFitter>();
                    if (homeFitter != null) homeFitter.enabled = false;
                    var safeRt = (RectTransform)homeSafe;
                    safeRt.anchorMin = hudRt.anchorMin; safeRt.anchorMax = hudRt.anchorMax;
                    safeRt.offsetMin = safeRt.offsetMax = Vector2.zero;
                }
                var group = home.GetComponent<CanvasGroup>();
                if (group != null) group.alpha = 1f;
                var planner = home.GetComponent<Smarak.AR.VisitPlanner>();
                if (planner != null) planner.ShowPage(planner.mainPage);
                // "Did you know?": the tallest home fact must fit (the builder leaves the longest one in place).
                var homeFact = Find<TMP_Text>(home, "Home Fact");
                if (homeFact == null || content.homeFacts == null) { log.AppendLine("FAIL: Home Fact text or homeFacts missing"); return false; }
                {
                    var w = homeFact.rectTransform.rect.width; var have = homeFact.rectTransform.rect.height;
                    var need = 0f;
                    foreach (var f in content.homeFacts) need = Mathf.Max(need, homeFact.GetPreferredValues(f, w, 0f).y);
                    log.AppendLine($"home fact: tallest needs {need:0} of {have:0} units");
                    if (need > have + 0.5f) { log.AppendLine("FAIL: a home fact overflows"); return false; }
                }
                Shot(cam, rt, dir, "hud_0_home", log);
                LogTargets(home, scale, log);

                // Planner pages: the form, then a 4-hour Saturday route from the Taj East Gate (demo day).
                if (planner != null && planner.data != null)
                {
                    planner.ShowPage(planner.formPage);
                    planner.SetVisitor(2); // "History fan": a non-default chip, to see the selection
                    Shot(cam, rt, dir, "hud_5_planner_form", log);
                    LogTargets(home, scale, log);
                    // The last chip row ("Visiting as") must end above the Make my route button.
                    var visitorRow = FindGo(home, "Visiting as Chips");
                    var makeBtn = FindGo(home, "Make Route Button");
                    if (visitorRow == null || makeBtn == null) { log.AppendLine("FAIL: Visiting as chips or Make Route button missing"); return false; }
                    {
                        var a = new Vector3[4]; var b = new Vector3[4];
                        ((RectTransform)visitorRow.transform).GetWorldCorners(a); // 0 = bottom-left
                        ((RectTransform)makeBtn.transform).GetWorldCorners(b);    // 1 = top-left
                        var gap = (a[0].y - b[1].y) / ((RectTransform)visitorRow.transform).lossyScale.y;
                        log.AppendLine($"form: gap between Visiting as chips and Make my route = {gap:0} units");
                        if (gap < 16f) { log.AppendLine("FAIL: Visiting as chips collide with Make my route"); return false; }
                    }
                    var demoDay = new System.DateTime(2026, 11, 21);
                    foreach (var (start, hours, tag) in new[] { ("taj_east_gate", 4, "4h"), ("agra_cantt", 8, "8h") })
                    {
                        var startName = System.Array.Find(planner.data.starts, x => x.id == start).name;
                        var route = Smarak.AR.RoutePlanner.Plan(planner.data, start, hours * 60, demoDay.DayOfWeek);
                        planner.Show(route, startName, hours, demoDay);
                        planner.ShowPage(planner.routePage);
                        Shot(cam, rt, dir, $"hud_6_planner_route_{tag}", log);
                    }
                    // 8-hour route (the longest list) with the AR (Taj) row open: fact + map pin + View in AR, and the
                    // list must still fit. The route on show is the last one of the loop above.
                    var openRoute = Smarak.AR.RoutePlanner.Plan(planner.data, "agra_cantt", 480, demoDay.DayOfWeek);
                    var openIndex = openRoute.stops.FindIndex(st => st.place.ar);
                    if (openRoute.stops.Count < 2 || openIndex < 0) { log.AppendLine("FAIL: 8h sample route too short or has no AR stop to open"); return false; }
                    planner.ToggleStop(openIndex);
                    var routeList = FindGo(home, "Route List");
                    if (routeList != null)
                    {
                        var listRt = (RectTransform)routeList.transform;
                        UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(listRt);
                        var needH = UnityEngine.UI.LayoutUtility.GetPreferredHeight(listRt);
                        log.AppendLine($"route list with a stop open: needs {needH:0} of {listRt.rect.height:0} units");
                        if (needH > listRt.rect.height + 0.5f) { log.AppendLine("FAIL: route list overflows with a stop open"); return false; }
                    }
                    Shot(cam, rt, dir, "hud_6_planner_route_8h_open", log);
                    LogTargets(home, scale, log);
                    planner.ToggleStop(openIndex);

                    // Guide's tips panel over the 8-hour route: offline, loading and a sample AI reply (longest case).
                    planner.OpenTips(true);
                    Shot(cam, rt, dir, "hud_8_tips_offline", log);
                    LogTargets(home, scale, log);
                    planner.SetTips(Smarak.AR.VisitPlanner.TipsState.Loading);
                    Shot(cam, rt, dir, "hud_8_tips_loading", log);
                    planner.SetTips(Smarak.AR.VisitPlanner.TipsState.AI,
                        "- Traffic between Agra Fort and the Taj Mahal can be heavy around late morning, so keep an auto-rickshaw waiting rather than looking for a new one.\n" +
                        "- Wear slip-on shoes: you will take them off at the Taj Mahal, Itimad-ud-Daulah and Akbar's Tomb.\n" +
                        "- Mehtab Bagh at 2:30 PM gives you the Taj from across the Yamuna with the sun behind you, so save some phone battery for photos.\n" +
                        "- Akbar's Tomb is a long drive north, so agree the waiting time with your driver before you go in.");
                    Shot(cam, rt, dir, "hud_8_tips_ai", log); // tag names the visitor type the route was made for (History fan)
                    planner.OpenTips(false);
                    // Friday: the Taj is closed, and the footnote says so.
                    var friday = new System.DateTime(2026, 11, 20);
                    planner.Show(Smarak.AR.RoutePlanner.Plan(planner.data, "taj_east_gate", 240, friday.DayOfWeek), "Taj East Gate", 4, friday);
                    Shot(cam, rt, dir, "hud_7_planner_route_friday", log);
                    LogTargets(home, scale, log);
                }
                else
                    log.AppendLine("no VisitPlanner / planner data on Home");
            }
            else
                log.AppendLine("no Smarak Home in scene (old HUD build?)");

            Object.DestroyImmediate(camGo);
            rt.Release();
            log.AppendLine("OK (scene not saved)");
            return true;
        }

        /// <summary>CanvasScaler "Scale With Screen Size" factor for the device resolution.</summary>
        static float ScaleFor(CanvasScaler scaler, System.Text.StringBuilder log)
        {
            if (scaler == null || scaler.uiScaleMode != CanvasScaler.ScaleMode.ScaleWithScreenSize)
            {
                log.AppendLine("WARN: no Scale With Screen Size scaler, using 1");
                return 1f;
            }
            var r = scaler.referenceResolution;
            float s;
            switch (scaler.screenMatchMode)
            {
                case CanvasScaler.ScreenMatchMode.Expand:
                    s = Mathf.Min(k_Width / r.x, k_Height / r.y); break;
                case CanvasScaler.ScreenMatchMode.Shrink:
                    s = Mathf.Max(k_Width / r.x, k_Height / r.y); break;
                default:
                    var lw = Mathf.Log(k_Width / r.x, 2); var lh = Mathf.Log(k_Height / r.y, 2);
                    s = Mathf.Pow(2, Mathf.Lerp(lw, lh, scaler.matchWidthOrHeight)); break;
            }
            log.AppendLine($"scaler: ref {r}, mode {scaler.screenMatchMode}, match {scaler.matchWidthOrHeight}");
            return s;
        }

        static void LogTargets(Transform hud, float scale, System.Text.StringBuilder log)
        {
            Canvas.ForceUpdateCanvases();
            foreach (var s in hud.GetComponentsInChildren<Selectable>(false))
            {
                var r = ((RectTransform)s.transform).rect;
                var w = r.width * scale / k_PxPerPt; var h = r.height * scale / k_PxPerPt;
                var handle = s is Slider sl && sl.handleRect != null ? sl.handleRect.rect : default;
                var extra = s is Slider ? $" (handle {handle.width * scale / k_PxPerPt:0}x{handle.height * scale / k_PxPerPt:0} pt)" : "";
                log.AppendLine($"  target {s.name}: {w:0} x {h:0} pt{(h < 44f ? "  < 44 pt" : "")}{extra}");
            }
        }

        static void Shot(Camera cam, RenderTexture rt, string dir, string name, System.Text.StringBuilder log)
        {
            Canvas.ForceUpdateCanvases();
            foreach (var t in Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Exclude))
                t.ForceMeshUpdate();
            Canvas.ForceUpdateCanvases();
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(k_Width, k_Height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, k_Width, k_Height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            var path = Path.Combine(dir, name + ".png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            log.AppendLine("wrote " + path);
        }

        static void SetActive(GameObject go, bool on) { if (go != null) go.SetActive(on); }

        static GameObject FindGo(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t.gameObject;
            return null;
        }

        static T Find<T>(Transform root, string name) where T : Component
        {
            var go = FindGo(root, name);
            return go != null ? go.GetComponent<T>() : null;
        }
    }
}
