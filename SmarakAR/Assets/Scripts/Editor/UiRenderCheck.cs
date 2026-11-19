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
    /// bar, a button label doesn't fit its button, or a target is under 44 pt.
    /// Guide card (Phase 3): the scene's real GuideController driven through Bind / open / Next / Back / question /
    /// close / rebind, card picking, then shots of a fact, a loading, AI and offline answer and an over-long reply. FAILS
    /// if any fact, offline answer or the 50-word sample doesn't fit the fixed body, the title wraps, the card leaves under
    /// <see cref="k_MinArRoomPt"/> of AR view or runs into the disclaimer, a label doesn't fit, or a target is under 44 pt.
    /// Planner form (Phase 4): the scene's real VisitPlanner driven through BindForm / open / taps on every row / day
    /// labels for a Thursday and a Friday / Back / Make my route / unbind + rebind, then shots on Saturday (demo day) and
    /// on a Thursday (Tomorrow = Friday, Taj closed: the tallest day cards). FAILS if a row runs into the CTA, the CTA into
    /// the home bar, the top bar items overlap, a label doesn't fit, or a target is under 44 pt.
    /// Route page (Phase 5): the real VisitPlanner through BindRoute / Show / page switching (exactly one planner screen
    /// per page) / taps on a stop / Guide's tips (route hides) / Back / unbind + rebind, then shots of a 4 h and an 8 h
    /// Saturday route (top, one stop open, scrolled to the end), a Friday and an empty route. FAILS if the header items
    /// overlap, "View in AR" covers the time, the footnote can't be scrolled into view, a card doesn't catch its own taps,
    /// a label doesn't fit, or a target is under 44 pt. Never taps Directions, map pins or View in AR (they leave the app).
    /// Guide's tips (Phase 6): the real VisitPlanner through BindTips / open from the route / offline, loading, AI and an
    /// over-long reply / Back and the CTA / a reply set while unbound then rebind, with shots of each state. FAILS if a
    /// state shows the wrong tag or card count, the tag runs past two lines, the list runs under the CTA, the CTA into the
    /// home bar, the end of an over-long reply can't be scrolled into view, a card doesn't catch taps, or a target < 44 pt.
    /// Never saves the scene.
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
            ok &= SmokeGuide(root, content, log);
            ok &= RenderCard(root, rt, dir, panelBox.height, content, log);
            ok &= FormChecks(root, rt, dir, panelBox.height, log);
            ok &= RouteChecks(root, rt, dir, panelBox.height, log);
            ok &= TipsChecks(root, rt, dir, panelBox.height, log);
            return ok;
        }

        // ---- guide card (Phase 3) ----------------------------------------------------------------------------

        const string k_OverlongAnswer = "This reply is far longer than the fifty words the prompt allows, so it checks that the card clips it " +
            "inside the body instead of pushing the chips and the buttons down or drawing over them. Gemini can ignore a word limit, " +
            "so the card must stay the same size whatever comes back. The rest of this paragraph is padding: the builders, the " +
            "river, the garden, the marble, the inlay, the dome, the minarets and the gateway all fill space here until it overflows.";

        /// <summary>
        /// The scene's real GuideController against this UIDocument: Bind, open a part, Next / Back enable states, an offline
        /// question (edit mode never calls Gemini), back to the fact, picking on the card, close, then unbind / rebind with
        /// one handler per button. Methods are private, so they are called by reflection.
        /// </summary>
        static bool SmokeGuide(VisualElement root, Smarak.AR.GuideContent content, System.Text.StringBuilder log)
        {
            var guide = Object.FindAnyObjectByType<Smarak.AR.GuideController>(FindObjectsInactive.Include);
            if (guide == null) { log.AppendLine("FAIL: no GuideController in the scene"); return false; }
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.NonPublic;
            var t = typeof(Smarak.AR.GuideController);
            object Call(string m, params object[] args) => t.GetMethods(inst | BindingFlags.Public).First(x => x.Name == m && x.GetParameters().Length == args.Length).Invoke(guide, args);
            var ok = true;
            void Expect(bool cond, string what) { if (!cond) { log.AppendLine("FAIL: guide smoke: " + what); ok = false; } }

            root.Q(Smarak.AR.HomeScreen.k_Screen).style.display = DisplayStyle.None;
            root.Q(Smarak.AR.SmarakHUD.k_Screen).style.display = DisplayStyle.Flex;
            root.Q(Smarak.AR.SmarakHUD.k_Sheet).style.display = DisplayStyle.None;
            var card = root.Q(Smarak.AR.GuideController.k_Card);
            Pump(root, log);
            Expect(card.resolvedStyle.display == DisplayStyle.None, "card shown before Bind (Hud.uxml must start it hidden)");
            var bound = (bool)Call("Bind");
            Expect(bound, "Bind returned false (m_Ui unset or no hud-card)");
            if (!bound) return false;
            Expect(card.style.display == DisplayStyle.None, "card shown after Bind with nothing open");

            var part = content.parts.OrderByDescending(p => p.facts.Length).First();
            var n = part.facts.Length;
            var tag = root.Q<Label>(Smarak.AR.GuideController.k_Tag);
            var body = root.Q<Label>(Smarak.AR.GuideController.k_Body);
            var question = root.Q<Label>(Smarak.AR.GuideController.k_Question);
            var back = root.Q<Button>(Smarak.AR.GuideController.k_Back);
            var next = root.Q<Button>(Smarak.AR.GuideController.k_Next);
            Expect((bool)Call("Open", part.id, System.Array.Empty<Renderer>()), $"Open('{part.id}') returned false");
            Expect(guide.cardOpen && card.style.display == DisplayStyle.Flex, "card not shown after Open");
            Expect(root.Q<Label>(Smarak.AR.GuideController.k_Title).text == part.title, "title not the part's");
            Expect(tag.text == $"1 / {n}" && body.text == part.facts[0], $"page 1 wrong ('{tag.text}')");
            Expect(!back.enabledSelf && next.enabledSelf, "page 1: Back should be off, Next on");
            Expect(question.style.display == DisplayStyle.None, "question shown on a fact page");
            for (var i = 0; i < Smarak.AR.GuideController.k_ChipCount; i++)
                Expect(root.Q<Label>(Smarak.AR.GuideController.ChipLabelName(i)).text == part.questions[i].q, $"chip {i} label wrong");
            Call("OnNext");
            Expect(tag.text == $"2 / {n}" && body.text == part.facts[1] && back.enabledSelf, "Next did not go to page 2");
            Call("OnQuestion", 0);
            Expect(question.style.display == DisplayStyle.Flex && question.text == part.questions[0].q, "question not shown");
            Expect(body.text == part.questions[0].answer && tag.text == Smarak.AR.GuideController.k_TagOffline, "offline answer not shown");
            Expect(back.enabledSelf && next.enabledSelf, "answer: Back and Next should both be on");
            Call("OnBack");
            Expect(tag.text == $"2 / {n}" && question.style.display == DisplayStyle.None, "Back from an answer did not return to page 2");
            for (var i = 2; i < n; i++) Call("OnNext");
            Expect(tag.text == $"{n} / {n}" && !next.enabledSelf, "last page: Next should be off");
            for (var i = 1; i < n; i++) Call("OnBack");

            // Picking (page 1: Back is disabled and must still swallow the tap).
            Pump(root, log);
            var cardBox = card.worldBound;
            var top = root.Q("hud-top").worldBound;
            Expect(root.panel.Pick(body.worldBound.center) != null, "card body lets taps through");
            Expect(root.panel.Pick(back.worldBound.center) != null, "disabled Back lets taps through");
            Expect(root.panel.Pick(new Vector2(cardBox.xMin + 6f, cardBox.center.y)) != null, "card edge lets taps through");
            var gap = new Vector2(196f, (top.yMax + cardBox.yMin) / 2f);
            Expect(root.panel.Pick(gap) == null, $"AR gap above the card is picked by '{root.panel.Pick(gap)?.name}'");
            foreach (var name in new[] { Smarak.AR.GuideController.k_Close, Smarak.AR.GuideController.k_Next, Smarak.AR.GuideController.ChipName(1) })
            {
                var hit = root.panel.Pick(root.Q(name).worldBound.center);
                var under = hit;
                while (under != null && under.name != name) under = under.parent;
                Expect(under != null, $"'{name}' does not catch taps (picked '{hit?.name}')");
            }

            Call("CloseCard");
            Expect(!guide.cardOpen && card.style.display == DisplayStyle.None, "card still shown after Close");
            Call("Open", part.id, System.Array.Empty<Renderer>());
            Call("Unbind");
            Expect(card.style.display == DisplayStyle.None, "card still shown after Unbind");
            Call("Bind");
            Expect(card.style.display == DisplayStyle.Flex && tag.text == $"1 / {n}", "open card not restored on rebind");
            foreach (var name in new[] { Smarak.AR.GuideController.k_Close, Smarak.AR.GuideController.k_Next, Smarak.AR.GuideController.ChipName(0) })
            {
                var field = typeof(Clickable).GetField("clicked", BindingFlags.Instance | BindingFlags.NonPublic);
                var handlers = (field?.GetValue(root.Q<Button>(name).clickable) as System.Delegate)?.GetInvocationList().Length ?? -1;
                if (handlers < 0) log.AppendLine($"  (could not read handler count for '{name}')");
                else Expect(handlers == 1, $"'{name}' has {handlers} click handlers after rebind");
            }
            Call("CloseCard");
            Call("Unbind");
            log.AppendLine(ok ? "GuideController smoke: Bind / open / Next / Back / question / close / rebind OK (wired to the scene's UIDocument)" : "GuideController smoke FAILED");
            return ok;
        }

        /// <summary>Card shots and the fixed-body fit for every fact, every offline answer and the 50-word sample.</summary>
        static bool RenderCard(VisualElement root, RenderTexture rt, string dir, float panelHeight, Smarak.AR.GuideContent content, System.Text.StringBuilder log)
        {
            root.Q(Smarak.AR.HomeScreen.k_Screen).style.display = DisplayStyle.None;
            root.Q(Smarak.AR.SmarakHUD.k_Screen).style.display = DisplayStyle.Flex;
            root.Q(Smarak.AR.SmarakHUD.k_Sheet).style.display = DisplayStyle.None;
            root.Q<Label>(Smarak.AR.SmarakHUD.k_Instruction).text = Smarak.AR.SmarakHUD.k_Locked;
            Smarak.AR.GuideController.Populate(root);
            var card = root.Q(Smarak.AR.GuideController.k_Card);
            var title = root.Q<Label>(Smarak.AR.GuideController.k_Title);
            var question = root.Q<Label>(Smarak.AR.GuideController.k_Question);
            var body = root.Q<Label>(Smarak.AR.GuideController.k_Body);
            var tag = root.Q<Label>(Smarak.AR.GuideController.k_Tag);
            var textBox = root.Q("hud-card-text");
            var back = root.Q<Button>(Smarak.AR.GuideController.k_Back);
            var next = root.Q<Button>(Smarak.AR.GuideController.k_Next);
            card.style.display = DisplayStyle.Flex;
            var ok = true;

            void Show(Smarak.AR.GuidePart p, string q, string text, string tagText)
            {
                title.text = p.title;
                for (var i = 0; i < Smarak.AR.GuideController.k_ChipCount; i++)
                    root.Q<Label>(Smarak.AR.GuideController.ChipLabelName(i)).text = p.questions[i].q;
                question.style.display = q != null ? DisplayStyle.Flex : DisplayStyle.None;
                question.text = q ?? "";
                body.text = text;
                tag.text = tagText;
                tag.EnableInClassList(Smarak.AR.GuideController.k_TagAIClass, tagText == Smarak.AR.GuideController.k_TagAI);
                back.SetEnabled(true);
                next.SetEnabled(true);
                Pump(root, log);
            }
            // The text must end inside the fixed text box (it clips, so overflow would be cut off silently).
            var have = 0f; var need = 0f; var needWhat = "";
            bool Fits(string what)
            {
                var box = textBox.worldBound;
                have = box.height;
                var used = body.worldBound.yMax - box.yMin;
                if (used > need) { need = used; needWhat = what; }
                if (used > have + 0.5f) { log.AppendLine($"FAIL: card text overflows ({used:0} of {have:0} pt): {what}"); return false; }
                return true;
            }

            // Title on one line for every part (a wrap would make the card jump).
            var oneLine = 0f;
            foreach (var p in content.parts.OrderBy(p => p.title.Length))
            {
                Show(p, null, p.facts[0], "1 / 1");
                if (oneLine == 0f) oneLine = title.worldBound.height;
                else if (title.worldBound.height > oneLine + 1f) { log.AppendLine($"FAIL: card title wraps: '{p.title}'"); ok = false; }
            }
            string longestQ = "";
            foreach (var p in content.parts)
            {
                foreach (var f in p.facts) { Show(p, null, f, "1 / 4"); ok &= Fits($"fact '{f.Substring(0, Mathf.Min(40, f.Length))}...'"); }
                foreach (var q in p.questions)
                {
                    Show(p, q.q, q.answer, Smarak.AR.GuideController.k_TagOffline); ok &= Fits($"offline answer to '{q.q}'");
                    if (q.q.Length > longestQ.Length) longestQ = q.q;
                }
            }
            var part = content.parts.First(p => p.questions.Any(q => q.q == longestQ));
            Show(part, longestQ, HudBuilder.k_SampleAnswer, Smarak.AR.GuideController.k_TagAI);
            ok &= Fits("50-word sample answer");
            // An over-long reply after GuideController's word cap (what the device shows) must fit too.
            var capped = Smarak.AR.GuideController.CapWords(k_OverlongAnswer + " " + k_OverlongAnswer);
            Show(part, longestQ, capped, Smarak.AR.GuideController.k_TagAI);
            ok &= Fits($"over-long reply capped to {capped.Split(' ').Length} words");
            log.AppendLine($"card text box: {have:0} pt, tallest content needs {need:0} pt ({needWhat})");

            // Shots: longest fact (page 2, both nav buttons on), loading, AI, offline, over-long reply.
            var longest = content.parts.SelectMany(p => p.facts.Select(f => (p, f))).OrderByDescending(x => x.f.Length).First();
            Show(longest.p, null, longest.f, "2 / " + longest.p.facts.Length);
            Shot(rt, dir, "uitk_hud_5_card", log);
            ok &= CheckCard(root, panelHeight, "card", log);
            ok &= LogTargets(root, log);
            Show(part, longestQ, Smarak.AR.GuideController.k_LoadingBody, Smarak.AR.GuideController.k_TagLoading);
            Shot(rt, dir, "uitk_hud_6_card_loading", log);
            Show(part, longestQ, HudBuilder.k_SampleAnswer, Smarak.AR.GuideController.k_TagAI);
            Shot(rt, dir, "uitk_hud_7_card_ai", log);
            ok &= CheckCard(root, panelHeight, "card ai", log);
            var offlineQ = part.questions.First(q => q.q == longestQ);
            Show(part, offlineQ.q, offlineQ.answer, Smarak.AR.GuideController.k_TagOffline);
            Shot(rt, dir, "uitk_hud_8_card_offline", log);
            var chipsBefore = root.Q(Smarak.AR.GuideController.k_Chips).worldBound;
            Show(part, longestQ, k_OverlongAnswer, Smarak.AR.GuideController.k_TagAI);
            Shot(rt, dir, "uitk_hud_9_card_overlong", log);
            var chipsAfter = root.Q(Smarak.AR.GuideController.k_Chips).worldBound;
            if (Mathf.Abs(chipsAfter.yMin - chipsBefore.yMin) > 0.5f)
            { log.AppendLine($"FAIL: an over-long reply moves the chips ({chipsBefore.yMin:0} -> {chipsAfter.yMin:0})"); ok = false; }
            else log.AppendLine("card: over-long reply clipped inside the text box (chips stay put)");
            ok &= CheckCard(root, panelHeight, "card overlong", log);
            card.style.display = DisplayStyle.None;
            return ok;
        }

        static bool CheckCard(VisualElement root, float panelHeight, string tag, System.Text.StringBuilder log)
        {
            var ok = true;
            var top = root.Q("hud-top").worldBound;
            var card = root.Q(Smarak.AR.GuideController.k_Card).worldBound;
            var disclaimer = root.Q("hud-disclaimer").worldBound;
            var room = card.yMin - top.yMax;
            log.AppendLine($"hud ({tag}): card {card.yMin:0}-{card.yMax:0} ({card.height:0} pt), AR room {room:0} pt, " +
                           $"disclaimer ends {disclaimer.yMax:0} ({panelHeight - k_SafeBottomPt - disclaimer.yMax:0} pt above the home bar)");
            if (room < k_MinArRoomPt) { log.AppendLine($"FAIL: hud ({tag}) card leaves only {room:0} pt of AR view"); ok = false; }
            if (card.yMax > disclaimer.yMin + 0.5f) { log.AppendLine($"FAIL: hud ({tag}) card overlaps the disclaimer"); ok = false; }
            if (panelHeight - k_SafeBottomPt - disclaimer.yMax < -0.5f) { log.AppendLine($"FAIL: hud ({tag}) disclaimer runs into the home bar"); ok = false; }
            ok &= LabelsFit(root.Q(Smarak.AR.GuideController.k_Chips), tag, log);
            ok &= LabelsFit(root.Q("hud-card-nav"), tag, log);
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

        // ---- planner form (Phase 4) ---------------------------------------------------------------------------

        static readonly System.DateTime k_Thursday = new(2026, 11, 19), k_Friday = new(2026, 11, 20), k_DemoDay = new(2026, 11, 21);

        static bool FormChecks(VisualElement root, RenderTexture rt, string dir, float panelHeight, System.Text.StringBuilder log)
        {
            var planner = Object.FindAnyObjectByType<Smarak.AR.VisitPlanner>(FindObjectsInactive.Include);
            if (planner == null || planner.data == null) { log.AppendLine("FAIL: no VisitPlanner / planner data in the scene"); return false; }
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.NonPublic;
            bool Call(string m) => (typeof(Smarak.AR.VisitPlanner).GetMethod(m, inst).Invoke(planner, null) as bool?) ?? true;
            var clickedField = typeof(Clickable).GetField("clicked", BindingFlags.Instance | BindingFlags.NonPublic);
            System.Delegate Handlers(string n) => clickedField?.GetValue(root.Q<Button>(n).clickable) as System.Delegate;
            void Click(string n) => (Handlers(n) as System.Action)?.Invoke();
            var ok = true;
            void Expect(bool cond, string what) { if (!cond) { log.AppendLine("FAIL: planner form smoke: " + what); ok = false; } }
            var screen = root.Q(Smarak.AR.VisitPlanner.k_FormScreen);
            string On(System.Func<int, string> name, int count)
            {
                var on = Enumerable.Range(0, count).Where(i => root.Q(name(i)).ClassListContains(Smarak.AR.VisitPlanner.k_OnClass)).ToList();
                return string.Join(",", on);
            }
            string Text(string n) => root.Q<Label>(n).text;
            var starts = planner.data.starts.Length;
            var hours = Smarak.AR.VisitPlanner.hourCount;
            var visitors = Smarak.AR.VisitPlanner.k_Visitors.Length;

            // Home and the HUD hide while the form is up (HomeScreen / SmarakHUD do this at runtime).
            root.Q(Smarak.AR.HomeScreen.k_Screen).style.display = DisplayStyle.None;
            root.Q(Smarak.AR.SmarakHUD.k_Screen).style.display = DisplayStyle.None;
            planner.ShowPage(Smarak.AR.VisitPlanner.Page.Main);
            if (clickedField == null) { log.AppendLine("FAIL: Clickable.clicked not found: taps and handler counts can't be checked"); ok = false; }

            Expect(Call("BindForm"), "BindForm returned false (m_Ui unset or no plan-form-screen)");
            if (!ok) return false;
            Expect(screen.style.display == DisplayStyle.None, "form shown on the Main page");
            planner.OpenForm();
            Expect(planner.page == Smarak.AR.VisitPlanner.Page.Form && screen.style.display == DisplayStyle.Flex, "OpenForm did not show the form");
            Expect(Text(Smarak.AR.VisitPlanner.k_City) == planner.data.city, "city pill is not data.city");
            for (var i = 0; i < starts; i++)
                Expect(Text(Smarak.AR.VisitPlanner.StartName(i) + "-name") == planner.data.starts[i].name, $"start card {i} is not '{planner.data.starts[i].name}'");
            for (var i = starts; i < Smarak.AR.VisitPlanner.k_StartCards; i++)
                Expect(root.Q(Smarak.AR.VisitPlanner.StartName(i)).style.display == DisplayStyle.None, $"start card {i} shown with no start");
            for (var i = 0; i < hours; i++)
                Expect(root.Q(Smarak.AR.VisitPlanner.HourName(i)).Q<Label>().text == Smarak.AR.VisitPlanner.HourLabel(i), $"hour option {i} label");
            for (var i = 0; i < visitors; i++)
                Expect(root.Q(Smarak.AR.VisitPlanner.VisitorName(i)).Q<Label>().text == Smarak.AR.VisitPlanner.k_Visitors[i], $"visitor chip {i} label");
            var selection = $"{On(Smarak.AR.VisitPlanner.StartName, starts)}|{On(Smarak.AR.VisitPlanner.HourName, hours)}|" +
                            $"{On(Smarak.AR.VisitPlanner.DayName, Smarak.AR.VisitPlanner.k_DayCount)}|{On(Smarak.AR.VisitPlanner.VisitorName, visitors)}";
            Expect(selection == "0|1|0|0", $"default selection {selection}, expected start 0, 4 h, Today, Anyone");

            if (clickedField != null)
            {
                Click(Smarak.AR.VisitPlanner.StartName(starts - 1));
                Click(Smarak.AR.VisitPlanner.HourName(hours - 1));
                Click(Smarak.AR.VisitPlanner.DayName(1));
                Click(Smarak.AR.VisitPlanner.VisitorName(2));
                selection = $"{On(Smarak.AR.VisitPlanner.StartName, starts)}|{On(Smarak.AR.VisitPlanner.HourName, hours)}|" +
                            $"{On(Smarak.AR.VisitPlanner.DayName, Smarak.AR.VisitPlanner.k_DayCount)}|{On(Smarak.AR.VisitPlanner.VisitorName, visitors)}";
                Expect(selection == $"{starts - 1}|{hours - 1}|1|2", $"selection after taps {selection}");
            }

            // Day labels from the real closing rule (closedOn): Thursday -> Tomorrow is Friday, Taj closed; Friday -> Today.
            string Day(int i) => Text(Smarak.AR.VisitPlanner.DayName(i) + "-sub");
            bool Closed(int i) => root.Q(Smarak.AR.VisitPlanner.DayName(i) + "-closed").style.display == DisplayStyle.Flex;
            planner.RefreshDays(k_Thursday);
            Expect(Day(0) == "Thursday" && Day(1) == "Friday", $"Thursday day labels '{Day(0)}' / '{Day(1)}'");
            Expect(!Closed(0) && Closed(1) && Text(Smarak.AR.VisitPlanner.DayName(1) + "-closed") == planner.ClosedNote(System.DayOfWeek.Friday),
                "Thursday: only Tomorrow (Friday) should say what is closed");
            Expect(planner.ClosedNote(System.DayOfWeek.Friday) == "Taj Mahal closed", $"Friday note is '{planner.ClosedNote(System.DayOfWeek.Friday)}'");
            planner.RefreshDays(k_Friday);
            Expect(Closed(0) && !Closed(1) && Day(1) == "Saturday", "Friday: only Today should say what is closed");

            if (clickedField != null)
            {
                Click(Smarak.AR.VisitPlanner.k_FormBack);
                Expect(planner.page == Smarak.AR.VisitPlanner.Page.Main && screen.style.display == DisplayStyle.None, "Back did not return to Main and hide the form");
                planner.OpenForm();
                Click(Smarak.AR.VisitPlanner.k_MakeRoute);
                Expect(planner.page == Smarak.AR.VisitPlanner.Page.Route && screen.style.display == DisplayStyle.None, "Make my route did not open the Route page and hide the form");
            }

            // Home -> AR -> Home: unbind, change page while unbound, bind again; page and selection come back, one handler each.
            planner.ShowPage(Smarak.AR.VisitPlanner.Page.Form);
            Call("UnbindForm");
            Expect(screen.style.display == DisplayStyle.None, "form still shown after UnbindForm");
            planner.SetVisitor(1); // unbound: state only
            Call("BindForm");
            Expect(screen.style.display == DisplayStyle.Flex, "form not shown on rebind while on the Form page");
            Expect(On(Smarak.AR.VisitPlanner.VisitorName, visitors) == "1", "visitor chosen while unbound not shown on rebind");
            if (clickedField != null)
                foreach (var n in new[] { Smarak.AR.VisitPlanner.k_FormBack, Smarak.AR.VisitPlanner.k_MakeRoute, Smarak.AR.VisitPlanner.StartName(0),
                             Smarak.AR.VisitPlanner.HourName(0), Smarak.AR.VisitPlanner.DayName(0), Smarak.AR.VisitPlanner.VisitorName(0) })
                {
                    var count = Handlers(n)?.GetInvocationList().Length ?? 0;
                    Expect(count == 1, $"'{n}' has {count} click handlers after rebind");
                }

            // Shots: demo day (Saturday, nothing closed) with a non-default visitor, then a Thursday (Tomorrow: Taj closed).
            if (clickedField != null)
            {
                Click(Smarak.AR.VisitPlanner.StartName(0));
                Click(Smarak.AR.VisitPlanner.HourName(1));
                Click(Smarak.AR.VisitPlanner.DayName(0));
                Click(Smarak.AR.VisitPlanner.VisitorName(2));
            }
            planner.RefreshDays(k_DemoDay);
            Pump(root, log);
            Shot(rt, dir, "uitk_planner_form", log);
            ok &= CheckForm(root, panelHeight, "saturday", log);
            ok &= LogTargets(root, log);
            planner.RefreshDays(k_Thursday);
            Pump(root, log);
            Shot(rt, dir, "uitk_planner_form_friday_closed", log);
            ok &= CheckForm(root, panelHeight, "thursday", log);

            // Picking: the opaque form swallows taps everywhere; buttons catch their own.
            var gapPt = new Vector2(196f, root.Q("plan-head").worldBound.center.y);
            Expect(root.panel.Pick(gapPt) != null, "the form lets a tap on its title through");
            foreach (var n in new[] { Smarak.AR.VisitPlanner.k_MakeRoute, Smarak.AR.VisitPlanner.StartName(1), Smarak.AR.VisitPlanner.VisitorName(2) })
            {
                var hit = root.panel.Pick(root.Q(n).worldBound.center);
                var under = hit;
                while (under != null && under.name != n) under = under.parent;
                Expect(under != null, $"'{n}' does not catch taps (picked '{hit?.name}')");
            }

            Call("UnbindForm");
            planner.ShowPage(Smarak.AR.VisitPlanner.Page.Main);
            root.Q(Smarak.AR.HomeScreen.k_Screen).style.display = DisplayStyle.Flex;
            log.AppendLine(ok ? "planner form smoke + layout OK (wired to the scene's UIDocument)" : "planner form FAILED");
            return ok;
        }

        // ---- route page (Phase 5) ----------------------------------------------------------------------------

        static bool RouteChecks(VisualElement root, RenderTexture rt, string dir, float panelHeight, System.Text.StringBuilder log)
        {
            var planner = Object.FindAnyObjectByType<Smarak.AR.VisitPlanner>(FindObjectsInactive.Include);
            if (planner == null || planner.data == null) { log.AppendLine("FAIL: no VisitPlanner / planner data in the scene"); return false; }
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.NonPublic;
            bool Call(string m) => (typeof(Smarak.AR.VisitPlanner).GetMethod(m, inst).Invoke(planner, null) as bool?) ?? true;
            var clickedField = typeof(Clickable).GetField("clicked", BindingFlags.Instance | BindingFlags.NonPublic);
            System.Delegate Handlers(string n) => clickedField?.GetValue(root.Q<Button>(n).clickable) as System.Delegate;
            void Click(string n) => (Handlers(n) as System.Action)?.Invoke();
            var ok = true;
            void Expect(bool cond, string what) { if (!cond) { log.AppendLine("FAIL: route smoke: " + what); ok = false; } }
            string Text(string n) => root.Q<Label>(n).text;
            bool Displayed(string n) => root.Q(n).style.display != DisplayStyle.None;
            var form = root.Q(Smarak.AR.VisitPlanner.k_FormScreen);
            var screen = root.Q(Smarak.AR.VisitPlanner.k_RouteScreen);
            var scroll = root.Q<ScrollView>(Smarak.AR.VisitPlanner.k_Scroll);
            var demoDay = k_DemoDay;
            Smarak.AR.RoutePlanner.Route Plan(string start, int hours, System.DateTime day, int startMinute = -1) =>
                startMinute < 0 ? Smarak.AR.RoutePlanner.Plan(planner.data, start, hours * 60, day.DayOfWeek)
                                : Smarak.AR.RoutePlanner.Plan(planner.data, start, hours * 60, day.DayOfWeek, startMinute);
            string StartName(string id) => System.Array.Find(planner.data.starts, x => x.id == id).name;
            int StopsShown() => Enumerable.Range(0, planner.data.places.Length).Count(i => Displayed(Smarak.AR.VisitPlanner.RouteStopName(i)));

            root.Q(Smarak.AR.HomeScreen.k_Screen).style.display = DisplayStyle.None;
            root.Q(Smarak.AR.SmarakHUD.k_Screen).style.display = DisplayStyle.None;
            planner.ShowPage(Smarak.AR.VisitPlanner.Page.Main);
            Call("BindForm");
            Expect(Call("BindRoute"), "BindRoute returned false (m_Ui unset or no route-screen)");
            if (!ok) return false;

            // Exactly one planner screen per page (Home is HomeScreen's: it shows only on Main).
            foreach (Smarak.AR.VisitPlanner.Page page in System.Enum.GetValues(typeof(Smarak.AR.VisitPlanner.Page)))
            {
                planner.ShowPage(page);
                Expect((form.style.display == DisplayStyle.Flex) == (page == Smarak.AR.VisitPlanner.Page.Form) &&
                       (screen.style.display == DisplayStyle.Flex) == (page == Smarak.AR.VisitPlanner.Page.Route),
                    $"page {page}: form {form.style.display}, route {screen.style.display}");
                Expect(planner.onMainPage == (page == Smarak.AR.VisitPlanner.Page.Main), $"onMainPage wrong on {page}");
            }

            // 4 h Saturday from the Taj East Gate (demo day).
            var r4 = Plan("taj_east_gate", 4, demoDay);
            planner.Show(r4, StartName("taj_east_gate"), 4, demoDay);
            planner.ShowPage(Smarak.AR.VisitPlanner.Page.Route);
            Expect(Text(Smarak.AR.VisitPlanner.k_RouteTitle) == "Your 4-hour route", $"title '{Text(Smarak.AR.VisitPlanner.k_RouteTitle)}'");
            Expect(StopsShown() == r4.stops.Count, $"{StopsShown()} stop cards shown for {r4.stops.Count} stops");
            Expect(Text(Smarak.AR.VisitPlanner.k_RouteChipLabel) == $"{r4.stops.Count} stops" || (r4.stops.Count == 1 && Text(Smarak.AR.VisitPlanner.k_RouteChipLabel) == "1 stop"), "stops chip");
            Expect(Displayed(Smarak.AR.VisitPlanner.k_Directions) && Displayed(Smarak.AR.VisitPlanner.k_TipsOpen), "Directions / Guide's tips hidden on a route with stops");
            for (var i = 0; i < r4.stops.Count; i++)
            {
                var n = Smarak.AR.VisitPlanner.RouteStopName(i);
                Expect(Text(n + "-name") == r4.stops[i].place.name, $"stop {i} name");
                Expect(Displayed(n + "-ar") == r4.stops[i].place.ar, $"stop {i} View in AR shown = {Displayed(n + "-ar")}, place ar = {r4.stops[i].place.ar}");
                Expect(!Displayed(n + "-details"), $"stop {i} open on a new route");
            }
            Expect(!Displayed(Smarak.AR.VisitPlanner.RouteTravelName(0)) || r4.stops[0].travelBefore > 0, "travel row before a first stop with no travel");
            Pump(root, log);
            Shot(rt, dir, "uitk_route_4h", log);
            ok &= CheckRoute(root, panelHeight, "4h", log);
            ok &= LogTargets(root, log);

            // Taps: open / close a stop, Guide's tips (route hides, comes back), Back to the form.
            if (clickedField == null) { log.AppendLine("FAIL: Clickable.clicked not found: taps and handler counts can't be checked"); ok = false; }
            else
            {
                var open0 = Smarak.AR.VisitPlanner.RouteStopName(0) + "-open";
                Click(open0);
                Expect(planner.openStop == 0 && Displayed(Smarak.AR.VisitPlanner.RouteStopName(0) + "-details") &&
                       Text(Smarak.AR.VisitPlanner.RouteStopName(0) + "-more") == Smarak.AR.VisitPlanner.k_Less, "tap did not open stop 0");
                Click(open0);
                Expect(planner.openStop == -1 && !Displayed(Smarak.AR.VisitPlanner.RouteStopName(0) + "-details"), "second tap did not close stop 0");
                Click(Smarak.AR.VisitPlanner.k_TipsOpen);
                Expect(screen.style.display == DisplayStyle.None && root.Q(Smarak.AR.VisitPlanner.k_TipsScreen).style.display == DisplayStyle.Flex,
                    "Guide's tips did not replace the route");
                planner.OpenTips(false);
                Expect(screen.style.display == DisplayStyle.Flex && root.Q(Smarak.AR.VisitPlanner.k_TipsScreen).style.display == DisplayStyle.None,
                    "route not back after closing the tips");
                Click(Smarak.AR.VisitPlanner.k_RouteBack);
                Expect(planner.page == Smarak.AR.VisitPlanner.Page.Form && screen.style.display == DisplayStyle.None && form.style.display == DisplayStyle.Flex,
                    "Back did not return to the form");
                planner.ShowPage(Smarak.AR.VisitPlanner.Page.Route);
            }

            // 8 h Saturday from Agra Cantt (the longest list): top, an AR stop open, then scrolled to the end.
            var r8 = Plan("agra_cantt", 8, demoDay);
            planner.Show(r8, StartName("agra_cantt"), 8, demoDay);
            Pump(root, log);
            Shot(rt, dir, "uitk_route_8h", log);
            ok &= CheckRoute(root, panelHeight, "8h", log);
            var arIndex = r8.stops.FindIndex(st => st.place.ar);
            if (r8.stops.Count < 2 || arIndex < 0) { log.AppendLine("FAIL: 8h sample route too short or has no AR stop to open"); ok = false; }
            else
            {
                planner.ToggleStop(arIndex);
                Pump(root, log);
                Shot(rt, dir, "uitk_route_8h_open", log);
                ok &= CheckRoute(root, panelHeight, "8h open", log);
                ok &= LogTargets(root, log);
                // The open AR card: the map pin and View in AR catch their own taps, the summary the rest.
                var n = Smarak.AR.VisitPlanner.RouteStopName(arIndex);
                foreach (var (target, at) in new[] { (n + "-ar", root.Q(n + "-ar").worldBound.center), (n + "-map", root.Q(n + "-map").worldBound.center),
                             (n + "-open", new Vector2(root.Q(n + "-open").worldBound.xMin + 30f, root.Q(n + "-name").worldBound.center.y)) })
                {
                    var hit = root.panel.Pick(at);
                    var under = hit;
                    while (under != null && under.name != target) under = under.parent;
                    Expect(under != null, $"'{target}' does not catch taps at ({at.x:0},{at.y:0}) (picked '{hit?.name}')");
                }
                var footnote = root.Q(Smarak.AR.VisitPlanner.k_Footnote);
                // To the end (headless, the setter doesn't clamp, so compute the range).
                scroll.scrollOffset = new Vector2(0f, Mathf.Max(0f, scroll.contentContainer.layout.height - scroll.contentViewport.layout.height));
                Pump(root, log);
                var view = scroll.contentViewport.worldBound;
                var fn = footnote.worldBound;
                log.AppendLine($"route (8h open, scrolled {scroll.scrollOffset.y:0} pt): footnote {fn.yMin:0}-{fn.yMax:0}, viewport {view.yMin:0}-{view.yMax:0}");
                Expect(fn.yMax <= view.yMax + 0.5f && fn.yMin >= view.yMin - 0.5f && fn.height > 1f, "footnote can't be scrolled into view");
                Shot(rt, dir, "uitk_route_8h_end", log);
                planner.ToggleStop(arIndex);

                // Flick glide (ScrollInertia): a 5-frame drag at 15 pt/frame, then release. The glide must move the list
                // every frame, slow down, and stop inside the scroll range; a slow drag must not glide.
                Pump(root, log);
                scroll.scrollOffset = Vector2.zero;
                var glide = new Smarak.AR.ScrollInertia(scroll);
                const float frame = 1f / 60f;
                for (var f = 0; f < 5; f++) { scroll.scrollOffset += new Vector2(0f, 15f); glide.Tick(true, frame); }
                glide.Tick(false, frame);
                Expect(glide.gliding && glide.velocity > 500f, $"flick at 900 pt/s did not glide (velocity {glide.velocity:0})");
                var steps = new System.Collections.Generic.List<float>();
                var last = scroll.scrollOffset.y;
                for (var f = 0; f < 600 && glide.gliding; f++)
                {
                    glide.Tick(false, frame);
                    steps.Add(scroll.scrollOffset.y - last);
                    last = scroll.scrollOffset.y;
                }
                var monotone = steps.Count > 10 && steps.Take(steps.Count - 1).Zip(steps.Skip(1), (p, q) => q <= p + 0.01f).All(x => x) && steps.Take(steps.Count - 1).All(d => d > 0f);
                log.AppendLine($"glide: {steps.Count} frames, first step {(steps.Count > 0 ? steps[0] : 0):0.0} pt, ends at {scroll.scrollOffset.y:0} of max {glide.maxOffset:0}");
                Expect(monotone, "glide does not move every frame and slow down smoothly");
                Expect(!glide.gliding && scroll.scrollOffset.y >= 0f && scroll.scrollOffset.y <= glide.maxOffset + 0.5f, "glide did not stop inside the scroll range");
                scroll.scrollOffset = Vector2.zero;
                glide.Stop();
                for (var f = 0; f < 5; f++) { scroll.scrollOffset += new Vector2(0f, 0.5f); glide.Tick(true, frame); }
                glide.Tick(false, frame);
                Expect(!glide.gliding, "a slow drag (30 pt/s) glided");
                scroll.scrollOffset = Vector2.zero;
            }

            // Home -> AR -> Home: unbind, make a Friday route while unbound, bind again; it draws, one handler per button.
            Call("UnbindRoute");
            Expect(screen.style.display == DisplayStyle.None, "route still shown after UnbindRoute");
            var friday = k_Friday;
            var rf = Plan("taj_east_gate", 4, friday);
            planner.Show(rf, StartName("taj_east_gate"), 4, friday);
            Call("BindRoute");
            Expect(screen.style.display == DisplayStyle.Flex, "route not shown on rebind while on the Route page");
            Expect(!rf.stops.Exists(st => st.place.id == "taj") && Text(Smarak.AR.VisitPlanner.k_Footnote).Contains("Taj Mahal is closed on Fridays"),
                $"Friday route: footnote '{Text(Smarak.AR.VisitPlanner.k_Footnote)}'");
            Expect(StopsShown() == rf.stops.Count, "Friday route drawn on rebind");
            if (clickedField != null)
                foreach (var n in new[] { Smarak.AR.VisitPlanner.k_RouteBack, Smarak.AR.VisitPlanner.k_Directions, Smarak.AR.VisitPlanner.k_TipsOpen,
                             Smarak.AR.VisitPlanner.RouteStopName(0) + "-open", Smarak.AR.VisitPlanner.RouteStopName(0) + "-ar", Smarak.AR.VisitPlanner.RouteStopName(0) + "-map" })
                {
                    var count = Handlers(n)?.GetInvocationList().Length ?? 0;
                    Expect(count == 1, $"'{n}' has {count} click handlers after rebind");
                }
            Pump(root, log);
            Shot(rt, dir, "uitk_route_friday", log);
            ok &= CheckRoute(root, panelHeight, "friday", log);

            // Empty: 30 min before closing. Notice shown; no chip, Directions or Guide's tips.
            var empty = Plan("taj_east_gate", 8, demoDay, planner.data.dayEndMinutes - 30);
            planner.Show(empty, StartName("taj_east_gate"), 8, demoDay);
            Expect(empty.stops.Count == 0 && StopsShown() == 0, "late route should be empty");
            Expect(Displayed(Smarak.AR.VisitPlanner.k_Notice) && Text(Smarak.AR.VisitPlanner.k_Notice).StartsWith("Too late"), $"empty notice '{Text(Smarak.AR.VisitPlanner.k_Notice)}'");
            Expect(!Displayed(Smarak.AR.VisitPlanner.k_RouteChip) && !Displayed(Smarak.AR.VisitPlanner.k_Directions) && !Displayed(Smarak.AR.VisitPlanner.k_TipsOpen),
                "chip / Directions / Guide's tips shown on an empty route");
            Pump(root, log);
            Shot(rt, dir, "uitk_route_empty", log);
            ok &= CheckRoute(root, panelHeight, "empty", log);

            // Picking: the opaque route swallows taps on its title.
            var titleHit = root.panel.Pick(new Vector2(196f, root.Q("route-head").worldBound.center.y));
            var inRoute = titleHit;
            while (inRoute != null && inRoute != screen) inRoute = inRoute.parent;
            Expect(inRoute != null, $"a tap on the route title is not caught by the route screen (picked '{titleHit?.name}')");

            Call("UnbindRoute");
            Call("UnbindForm");
            Call("UnbindTips");
            planner.ShowPage(Smarak.AR.VisitPlanner.Page.Main);
            root.Q(Smarak.AR.HomeScreen.k_Screen).style.display = DisplayStyle.Flex;
            log.AppendLine(ok ? "route page smoke + layout OK (wired to the scene's UIDocument)" : "route page FAILED");
            return ok;
        }

        // ---- Guide's tips (Phase 6) ---------------------------------------------------------------------------

        const string k_SampleAiTips =
            "- Traffic between Agra Fort and the Taj Mahal can be heavy around late morning, so keep an auto-rickshaw waiting rather than looking for a new one.\n" +
            "- Wear slip-on shoes: you will take them off at the Taj Mahal, Itimad-ud-Daulah and Akbar's Tomb.\n" +
            "- Mehtab Bagh at 2:30 PM gives you the Taj from across the Yamuna with the sun behind you, so save some phone battery for photos.\n" +
            "- Akbar's Tomb is a long drive north, so agree the waiting time with your driver before you go in.";
        const string k_OverlongTip = "This tip is far longer than the seventy words the prompt allows for all three, so it checks that the page " +
            "scrolls instead of running under the Back to route button. Gemini can ignore a word limit, so the page must cope with whatever " +
            "comes back. The rest is padding about the river, the garden, the marble, the inlay, the dome, the minarets and the gateway.";

        static bool TipsChecks(VisualElement root, RenderTexture rt, string dir, float panelHeight, System.Text.StringBuilder log)
        {
            var planner = Object.FindAnyObjectByType<Smarak.AR.VisitPlanner>(FindObjectsInactive.Include);
            if (planner == null || planner.data == null) { log.AppendLine("FAIL: no VisitPlanner / planner data in the scene"); return false; }
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.NonPublic;
            bool Call(string m) => (typeof(Smarak.AR.VisitPlanner).GetMethod(m, inst).Invoke(planner, null) as bool?) ?? true;
            var clickedField = typeof(Clickable).GetField("clicked", BindingFlags.Instance | BindingFlags.NonPublic);
            System.Delegate Handlers(string n) => clickedField?.GetValue(root.Q<Button>(n).clickable) as System.Delegate;
            void Click(string n) => (Handlers(n) as System.Action)?.Invoke();
            var ok = true;
            void Expect(bool cond, string what) { if (!cond) { log.AppendLine("FAIL: tips smoke: " + what); ok = false; } }
            string Text(string n) => root.Q<Label>(n).text;
            bool Displayed(string n) => root.Q(n).style.display != DisplayStyle.None;
            int CardsShown() => Enumerable.Range(0, Smarak.AR.VisitPlanner.k_TipCards).Count(i => Displayed(Smarak.AR.VisitPlanner.TipCardName(i)));
            var tips = root.Q(Smarak.AR.VisitPlanner.k_TipsScreen);
            var route = root.Q(Smarak.AR.VisitPlanner.k_RouteScreen);
            var scroll = root.Q<ScrollView>(Smarak.AR.VisitPlanner.k_TipsScroll);
            if (clickedField == null) { log.AppendLine("FAIL: Clickable.clicked not found: tips taps can't be checked"); return false; }

            root.Q(Smarak.AR.HomeScreen.k_Screen).style.display = DisplayStyle.None;
            root.Q(Smarak.AR.SmarakHUD.k_Screen).style.display = DisplayStyle.None;
            planner.ShowPage(Smarak.AR.VisitPlanner.Page.Main);
            Call("BindForm");
            Call("BindRoute");
            Expect(Call("BindTips"), "BindTips returned false (m_Ui unset or no tips-screen)");
            if (!ok) return false;
            Expect(tips.style.display == DisplayStyle.None, "tips shown on the Main page");

            // TipLines: bullets stripped, blanks dropped, capped at the card count.
            var parsed = Smarak.AR.VisitPlanner.TipLines("- a\n\n-b\n- c\n- d");
            Expect(parsed.Count == Smarak.AR.VisitPlanner.k_TipCards && parsed[0] == "a" && parsed[1] == "b", $"TipLines gave [{string.Join("|", parsed)}]");

            // 8 h Saturday from Agra Cantt, made for a family visit (the longest AI tag).
            planner.SetVisitor(1);
            var demoDay = k_DemoDay;
            var startName = System.Array.Find(planner.data.starts, x => x.id == "agra_cantt").name;
            var r8 = Smarak.AR.RoutePlanner.Plan(planner.data, "agra_cantt", 480, demoDay.DayOfWeek);
            planner.Show(r8, startName, 8, demoDay);
            planner.ShowPage(Smarak.AR.VisitPlanner.Page.Route);
            Expect(!planner.tipsOpen && tips.style.display == DisplayStyle.None, "tips open on a new route");
            Click(Smarak.AR.VisitPlanner.k_TipsOpen);
            Expect(planner.tipsOpen && tips.style.display == DisplayStyle.Flex && route.style.display == DisplayStyle.None, "Guide's tips button did not open the tips page over the route");
            Expect(Text(Smarak.AR.VisitPlanner.k_TipsSub).Contains("8-hour route from " + startName), $"subtitle '{Text(Smarak.AR.VisitPlanner.k_TipsSub)}'");

            // Offline (edit mode never calls Gemini).
            var offline = r8.stops.Count(st => !string.IsNullOrWhiteSpace(st.place.tip));
            Expect(planner.tipsState == Smarak.AR.VisitPlanner.TipsState.Offline && Text(Smarak.AR.VisitPlanner.k_TipsTag) == Smarak.AR.VisitPlanner.k_TipsOfflineTag,
                $"offline tag '{Text(Smarak.AR.VisitPlanner.k_TipsTag)}'");
            Expect(CardsShown() == Mathf.Min(offline, Smarak.AR.VisitPlanner.k_TipCards) && CardsShown() > 0, $"{CardsShown()} offline cards for {offline} stop tips");
            Expect(!Displayed(Smarak.AR.VisitPlanner.k_TipsNote), "AI note shown on offline tips");
            Pump(root, log);
            Shot(rt, dir, "uitk_tips_offline", log);
            ok &= CheckTips(root, panelHeight, "offline", log);
            ok &= LogTargets(root, log);

            // Loading: one card, no "Tip 1".
            planner.SetTips(Smarak.AR.VisitPlanner.TipsState.Loading);
            Expect(CardsShown() == 1 && !Displayed(Smarak.AR.VisitPlanner.TipCardName(0) + "-num") && Text(Smarak.AR.VisitPlanner.k_TipsTag) == Smarak.AR.VisitPlanner.k_TipsLoadingTag,
                "loading state");
            Pump(root, log);
            Shot(rt, dir, "uitk_tips_loading", log);
            ok &= CheckTips(root, panelHeight, "loading", log);

            // AI: 4 lines in, 3 cards out; tag names the visitor type; note shown.
            planner.SetTips(Smarak.AR.VisitPlanner.TipsState.AI, k_SampleAiTips);
            Expect(CardsShown() == Smarak.AR.VisitPlanner.k_TipCards && Text(Smarak.AR.VisitPlanner.TipCardName(0) + "-text").StartsWith("Traffic between"),
                $"AI cards: {CardsShown()}, first '{Text(Smarak.AR.VisitPlanner.TipCardName(0) + "-text")}'");
            Expect(Text(Smarak.AR.VisitPlanner.k_TipsTag) == Smarak.AR.VisitPlanner.LongestAiTag(), $"AI tag '{Text(Smarak.AR.VisitPlanner.k_TipsTag)}' (expect the family-visit tag)");
            Expect(Displayed(Smarak.AR.VisitPlanner.k_TipsNote), "AI note hidden on AI tips");
            Pump(root, log);
            Shot(rt, dir, "uitk_tips_ai", log);
            ok &= CheckTips(root, panelHeight, "ai", log);
            ok &= LogTargets(root, log);

            // Replies are cleaned when drawn: markdown, a preamble and emoji go, bullets are normalised.
            planner.SetTips(Smarak.AR.VisitPlanner.TipsState.AI, "Here are 3 tips:\n* **Go early** \U0001F600\n2. Take water");
            Pump(root, log);
            Expect(CardsShown() == 2 && Text(Smarak.AR.VisitPlanner.TipCardName(0) + "-text") == "Go early" && Text(Smarak.AR.VisitPlanner.TipCardName(1) + "-text") == "Take water",
                $"cleaned reply: {CardsShown()} cards, '{Text(Smarak.AR.VisitPlanner.TipCardName(0) + "-text")}' / '{Text(Smarak.AR.VisitPlanner.TipCardName(1) + "-text")}'");

            // An empty AI reply falls back to the offline tips.
            planner.SetTips(Smarak.AR.VisitPlanner.TipsState.AI, "  ");
            Expect(planner.tipsState == Smarak.AR.VisitPlanner.TipsState.Offline, "empty AI reply did not fall back to offline");

            // Over-long reply: the page scrolls, the note reaches the viewport above the CTA.
            planner.SetTips(Smarak.AR.VisitPlanner.TipsState.AI, $"- {k_OverlongTip}\n- {k_OverlongTip}\n- {k_OverlongTip}");
            Pump(root, log);
            Shot(rt, dir, "uitk_tips_overlong", log);
            ok &= CheckTips(root, panelHeight, "overlong", log);
            scroll.scrollOffset = new Vector2(0f, Mathf.Max(0f, scroll.contentContainer.layout.height - scroll.contentViewport.layout.height));
            Pump(root, log);
            var view = scroll.contentViewport.worldBound;
            var note = root.Q(Smarak.AR.VisitPlanner.k_TipsNote).worldBound;
            log.AppendLine($"tips (overlong, scrolled {scroll.scrollOffset.y:0} pt): note {note.yMin:0}-{note.yMax:0}, viewport {view.yMin:0}-{view.yMax:0}");
            Expect(scroll.scrollOffset.y > 1f, "over-long reply did not make the page scroll");
            Expect(note.yMax <= view.yMax + 0.5f && note.yMin >= view.yMin - 0.5f && note.height > 1f, "end of an over-long reply can't be scrolled into view");
            Shot(rt, dir, "uitk_tips_overlong_end", log);

            // Picking: a card's text belongs to the tips screen; the CTA catches its own taps.
            scroll.scrollOffset = Vector2.zero;
            Pump(root, log);
            foreach (var (target, at) in new[] { (Smarak.AR.VisitPlanner.k_TipsScreen, root.Q(Smarak.AR.VisitPlanner.TipCardName(0) + "-text").worldBound.center),
                         (Smarak.AR.VisitPlanner.k_TipsDone, root.Q(Smarak.AR.VisitPlanner.k_TipsDone).worldBound.center),
                         (Smarak.AR.VisitPlanner.k_TipsBack, root.Q(Smarak.AR.VisitPlanner.k_TipsBack).worldBound.center) })
            {
                var hit = root.panel.Pick(at);
                var under = hit;
                while (under != null && under.name != target) under = under.parent;
                Expect(under != null, $"'{target}' does not catch taps at ({at.x:0},{at.y:0}) (picked '{hit?.name}')");
            }

            // Back and the CTA both return to the route; reopening starts at the top.
            Click(Smarak.AR.VisitPlanner.k_TipsBack);
            Expect(!planner.tipsOpen && tips.style.display == DisplayStyle.None && route.style.display == DisplayStyle.Flex, "tips Back did not return to the route");
            scroll.scrollOffset = new Vector2(0f, 120f);
            Click(Smarak.AR.VisitPlanner.k_TipsOpen);
            Expect(scroll.scrollOffset.y < 0.5f, "reopened tips did not start at the top");
            Click(Smarak.AR.VisitPlanner.k_TipsDone);
            Expect(!planner.tipsOpen && tips.style.display == DisplayStyle.None && route.style.display == DisplayStyle.Flex, "Back to route did not return to the route");

            // Home -> AR -> Home with the tips open: a Gemini reply lands while unbound, rebind draws it, one handler per button.
            Click(Smarak.AR.VisitPlanner.k_TipsOpen);
            Call("UnbindTips");
            Call("UnbindRoute");
            Expect(tips.style.display == DisplayStyle.None, "tips still shown after UnbindTips");
            planner.SetTips(Smarak.AR.VisitPlanner.TipsState.AI, k_SampleAiTips);
            Call("BindRoute");
            Expect(route.style.display == DisplayStyle.Flex, "route hidden for open tips that aren't bound (blank screen)");
            Call("BindTips");
            Expect(tips.style.display == DisplayStyle.Flex && route.style.display == DisplayStyle.None, "tips not shown on rebind while open");
            Expect(Text(Smarak.AR.VisitPlanner.TipCardName(0) + "-text").StartsWith("Traffic between") && Text(Smarak.AR.VisitPlanner.k_TipsTag) == Smarak.AR.VisitPlanner.LongestAiTag(),
                "reply set while unbound not drawn on rebind");
            foreach (var n in new[] { Smarak.AR.VisitPlanner.k_TipsBack, Smarak.AR.VisitPlanner.k_TipsDone, Smarak.AR.VisitPlanner.k_TipsOpen })
            {
                var count = Handlers(n)?.GetInvocationList().Length ?? 0;
                Expect(count == 1, $"'{n}' has {count} click handlers after rebind");
            }

            // A new route closes the tips and starts offline again.
            planner.Show(r8, startName, 8, demoDay);
            Expect(!planner.tipsOpen && planner.tipsState == Smarak.AR.VisitPlanner.TipsState.Offline && route.style.display == DisplayStyle.Flex, "new route kept the old tips open");

            planner.SetVisitor(0);
            Call("UnbindTips");
            Call("UnbindRoute");
            Call("UnbindForm");
            planner.ShowPage(Smarak.AR.VisitPlanner.Page.Main);
            root.Q(Smarak.AR.HomeScreen.k_Screen).style.display = DisplayStyle.Flex;
            log.AppendLine(ok ? "tips page smoke + layout OK (wired to the scene's UIDocument)" : "tips page FAILED");
            return ok;
        }

        /// <summary>Bar items apart, tag at most two lines, list above the CTA, CTA above the home bar, CTA label fits.</summary>
        static bool CheckTips(VisualElement root, float panelHeight, string tag, System.Text.StringBuilder log)
        {
            var ok = true;
            var back = root.Q(Smarak.AR.VisitPlanner.k_TipsBack).worldBound;
            var badge = root.Q(className: "tips-badge").worldBound;
            var tagEl = root.Q<Label>(Smarak.AR.VisitPlanner.k_TipsTag);
            var view = root.Q<ScrollView>(Smarak.AR.VisitPlanner.k_TipsScroll).worldBound;
            var cta = root.Q(Smarak.AR.VisitPlanner.k_TipsDone).worldBound;
            var bottomRoom = panelHeight - k_SafeBottomPt - cta.yMax;
            log.AppendLine($"tips ({tag}): back ends {back.xMax:0} | badge {badge.xMin:0}-{badge.xMax:0}, tag {tagEl.worldBound.height:0} pt high, " +
                           $"list {view.yMin:0}-{view.yMax:0}, CTA {cta.yMin:0}-{cta.yMax:0} ({bottomRoom:0} pt above the home bar)");
            if (badge.xMin < back.xMax + 4f || badge.xMax > 393.5f - 20f) { log.AppendLine($"FAIL: tips ({tag}) badge overlaps Back or the margin"); ok = false; }
            if (tagEl.worldBound.height > 40f) { log.AppendLine($"FAIL: tips ({tag}) tag runs past two lines: '{tagEl.text}'"); ok = false; }
            if (tagEl.worldBound.xMax > 393.5f - 20f + 0.5f) { log.AppendLine($"FAIL: tips ({tag}) tag runs past the margin"); ok = false; }
            if (view.yMax > cta.yMin + 0.5f) { log.AppendLine($"FAIL: tips ({tag}) list runs under the CTA"); ok = false; }
            if (bottomRoom < -0.5f) { log.AppendLine($"FAIL: tips ({tag}) Back to route runs into the home bar"); ok = false; }
            ok &= ButtonFits(root.Q<Button>(Smarak.AR.VisitPlanner.k_TipsDone), "tips " + tag, log);
            return ok;
        }

        /// <summary>Header items apart and inside the screen, labels inside their buttons, View in AR clear of the time.</summary>
        static bool CheckRoute(VisualElement root, float panelHeight, string tag, System.Text.StringBuilder log)
        {
            var ok = true;
            var back = root.Q(Smarak.AR.VisitPlanner.k_RouteBack).worldBound;
            var dirEl = root.Q(Smarak.AR.VisitPlanner.k_Directions);
            var tipsEl = root.Q(Smarak.AR.VisitPlanner.k_TipsOpen);
            var scroll = root.Q(Smarak.AR.VisitPlanner.k_Scroll).worldBound;
            var line = $"route ({tag}): back ends {back.xMax:0}";
            var left = back.xMax;
            foreach (var e in new[] { dirEl, tipsEl })
            {
                if (!Shown(e)) continue;
                var b = e.worldBound;
                line += $" | {e.name} {b.xMin:0}-{b.xMax:0}";
                if (b.xMin < left + 4f - 0.5f) { log.AppendLine($"FAIL: route ({tag}) header '{e.name}' overlaps the item before it"); ok = false; }
                left = b.xMax;
            }
            if (left > 393.5f - 20f) { log.AppendLine($"FAIL: route ({tag}) header runs past the margin ({left:0} pt)"); ok = false; }
            var bottomRoom = panelHeight - k_SafeBottomPt - scroll.yMax;
            line += $", list {scroll.yMin:0}-{scroll.yMax:0} ({bottomRoom:0} pt above the home bar)";
            if (bottomRoom < -0.5f) { log.AppendLine($"FAIL: route ({tag}) list runs into the home bar"); ok = false; }
            log.AppendLine(line);
            ok &= LabelsFit(root.Q("route-bar"), "route " + tag, log);
            var planner = Object.FindAnyObjectByType<Smarak.AR.VisitPlanner>(FindObjectsInactive.Include);
            for (var i = 0; i < planner.data.places.Length; i++)
            {
                var n = Smarak.AR.VisitPlanner.RouteStopName(i);
                if (!Shown(root.Q(n))) continue;
                var time = root.Q<Label>(n + "-time");
                var timeEnd = time.worldBound.xMin + time.MeasureTextSize(time.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                var ar = root.Q(n + "-ar");
                if (Shown(ar))
                {
                    ok &= ButtonFits((Button)ar, "route " + tag, log);
                    if (ar.worldBound.xMin < timeEnd + 8f) { log.AppendLine($"FAIL: route ({tag}) View in AR covers the time on stop {i}"); ok = false; }
                }
                var travel = root.Q<Label>(Smarak.AR.VisitPlanner.RouteTravelName(i) + "-text");
                if (Shown(travel) && travel.worldBound.height > 20f) { log.AppendLine($"FAIL: route ({tag}) travel line wraps: '{travel.text}'"); ok = false; }
            }
            return ok;
        }

        /// <summary>Top bar items apart, every row above the CTA, the CTA above the home bar, labels inside their buttons.</summary>
        static bool CheckForm(VisualElement root, float panelHeight, string tag, System.Text.StringBuilder log)
        {
            var ok = true;
            var back = root.Q(Smarak.AR.VisitPlanner.k_FormBack).worldBound;
            var badge = root.Q(className: "plan-badge").worldBound;
            var city = root.Q(className: "plan-city").worldBound;
            var lastRow = root.Q("plan-visitors").worldBound;
            var cta = root.Q(Smarak.AR.VisitPlanner.k_MakeRoute).worldBound;
            var days = root.Q("plan-days").worldBound;
            var ctaGap = cta.yMin - lastRow.yMax;
            var bottomRoom = panelHeight - k_SafeBottomPt - cta.yMax;
            log.AppendLine($"form ({tag}): bar {back.xMax:0} | badge {badge.xMin:0}-{badge.xMax:0} | city {city.xMin:0}-{city.xMax:0}, " +
                           $"days {days.height:0} pt, last row ends {lastRow.yMax:0}, CTA {cta.yMin:0}-{cta.yMax:0} (gap {ctaGap:0} pt, {bottomRoom:0} pt above the home bar)");
            if (back.xMax > badge.xMin - 4f || badge.xMax > city.xMin - 4f || city.xMax > 393.5f - 20f) { log.AppendLine($"FAIL: form ({tag}) top bar items overlap or overflow"); ok = false; }
            if (ctaGap < 12f) { log.AppendLine($"FAIL: form ({tag}) Visiting as row runs into Make my route ({ctaGap:0} pt)"); ok = false; }
            if (bottomRoom < -0.5f) { log.AppendLine($"FAIL: form ({tag}) Make my route runs into the home bar"); ok = false; }
            ok &= LabelsFit(root.Q("plan-hours"), "form " + tag, log);
            ok &= LabelsFit(root.Q("plan-visitors"), "form " + tag, log);
            // One-line labels must fit their own box (start names, day titles / weekdays, city).
            var names = new System.Collections.Generic.List<string> { Smarak.AR.VisitPlanner.k_City };
            for (var i = 0; i < Smarak.AR.VisitPlanner.k_StartCards; i++) names.Add(Smarak.AR.VisitPlanner.StartName(i) + "-name");
            for (var i = 0; i < Smarak.AR.VisitPlanner.k_DayCount; i++) names.Add(Smarak.AR.VisitPlanner.DayName(i) + "-sub");
            foreach (var n in names)
            {
                var l = root.Q<Label>(n);
                if (!Shown(l)) continue;
                var w = l.MeasureTextSize(l.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                if (w > l.worldBound.width + 0.5f) { log.AppendLine($"FAIL: form ({tag}) '{l.text}' needs {w:0} pt, has {l.worldBound.width:0}"); ok = false; }
            }
            foreach (var l in root.Query<Label>(className: "plan-day__closed").ToList())
                if (Shown(l) && l.worldBound.height > 20f) { log.AppendLine($"FAIL: form ({tag}) '{l.text}' wraps ({l.worldBound.height:0} pt)"); ok = false; }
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
                ok &= ButtonFits(b, tag, log);
            return ok;
        }

        static bool ButtonFits(Button b, string tag, System.Text.StringBuilder log)
        {
            var ok = true;
            if (!Shown(b)) return true; // hidden (e.g. Directions on an empty route): nothing to fit
            {
                var s = b.resolvedStyle;
                var need = s.paddingLeft + s.paddingRight + s.borderLeftWidth + s.borderRightWidth;
                foreach (var c in b.Children())
                {
                    var cs = c.resolvedStyle;
                    var w = c is TextElement t
                        ? t.MeasureTextSize(t.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x
                        : c.layout.width;
                    if (c.ClassListContains("seg__label") || c.ClassListContains("plan-seg__label")) w += 8f; // a little air around the word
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
