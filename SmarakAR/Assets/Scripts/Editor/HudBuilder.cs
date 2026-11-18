using Smarak.AR;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Interaction.Toolkit.Samples.ARStarterAssets;
using UnityEngine.XR.Templates.AR;

namespace Smarak.Editor
{
    /// <summary>
    /// Builds the Stage A demo HUD (Day 4) under the template's UI canvas and turns off the
    /// template's greeting / coaching flow. Re-runnable: the old "Smarak HUD" is replaced.
    ///
    /// Editor:    Smarak > Build Demo HUD
    /// Batchmode: -executeMethod Smarak.Editor.HudBuilder.BuildBatch
    /// </summary>
    public static partial class HudBuilder
    {
        const string k_ScenePath = "Assets/Scenes/SampleScene.unity";
        const string k_HudName = "Smarak HUD";
        const string k_HomeName = "Smarak Home";
        const string k_AppName = "Smarak App";
        const string k_TintName = "Smarak Sky Tint";
        const string k_ContentPath = "Assets/Guide/GuideContent.json";
        const string k_PrefabPath = "Assets/Prefabs/Monument.prefab";
        // Canvas: CanvasScaler 800x600 reference, Expand -> 800 units wide on a portrait iPhone 16
        // (1 unit = 0.491 pt, so Apple's 44 pt minimum touch target is 90 units). Checked by HudRenderCheck.
        const float k_CanvasWidth = 800f;
        const float k_Margin = 24f;       // screen edge -> panel
        const float k_Pad = 20f;          // panel edge -> content
        const float k_Touch = 96f;        // button height, ~47 pt
        const float k_SliderHit = 90f;    // slider touch height, 44 pt; the visible track is thinner
        const float k_Track = 14f;
        const float k_Knob = 52f;
        const float k_ButtonFont = 30f;   // ~15 pt
        const float k_BodyFont = 32f;     // ~16 pt
        const float k_LabelFont = 28f;
        const float k_CardBodyFont = 32f;
        const int k_MaxQuestionChars = 20; // two chips share the card's row
        /// <summary>A long (50-word) Gemini answer, the most the prompt allows. Sizes the card body; rendered by HudRenderCheck.</summary>
        internal const string k_SampleAnswer = "The minarets tilt very slightly outward, a detail most visitors never notice. From the garden below they look perfectly upright, and if an earthquake ever toppled one, it would fall away from the tomb instead of onto it. The builders protected the mausoleum while keeping the whole composition beautifully balanced.";
        const string k_Disclaimer = "Interpretation, not a survey-accurate model";
        const string k_SpriteDir = "Assets/UI/Generated";

        // "Heritage Lens" tokens (UI Redesign/, Google Stitch): zinc surfaces, 1 px borders, amber accent.
        static Color Hex(string h) { ColorUtility.TryParseHtmlString(h, out var c); return c; }
        static readonly Color k_Bg = Hex("#09090B");
        static readonly Color k_Surface = Hex("#121215");
        static readonly Color k_Raised = Hex("#18181B");
        static readonly Color k_Border = Hex("#27272A");
        static readonly Color k_BorderStrong = Hex("#3F3F46");
        static readonly Color k_Accent = Hex("#F59E0B");      // amber: primary, selected, key labels
        static readonly Color k_AccentLight = Hex("#FBBF24");
        static readonly Color k_OnAccent = Hex("#09090B");
        static readonly Color k_Text = Hex("#FAFAFA");
        static readonly Color k_Muted = Hex("#A1A1AA");
        static readonly Color k_Live = Hex("#10B981");
        // Older names, kept so every screen picks up the new look.
        static readonly Color k_Panel = new Color(k_Surface.r, k_Surface.g, k_Surface.b, 0.97f); // over the camera feed
        static readonly Color k_Secondary = k_BorderStrong; // outlined sprite: this rim, 25% of it as fill
        static readonly Color k_Track_ = k_Border;
        static readonly Color k_HomeBg = k_Bg; // opaque: hides the camera feed

        static Sprite s_Rounded, s_Circle, s_Chevron, s_House, s_MapPin;
        static Sprite s_Outlined, s_Ring, s_Gradient, s_Glow, s_Knob, s_CircleRing;
        static TMP_FontAsset s_Font, s_FontSemi, s_FontBold, s_Icons;

        const string k_FontDir = "Assets/Fonts";

        /// <summary>Material Symbols Rounded code points (fonts.google.com/icons). The icon font is a fallback of Inter, so
        /// these work inside any label; <see cref="Icon"/> draws one on its own.</summary>
        internal static class Ic
        {
            public const string Home = "", Back = "", Forward = "", Close = "", Info = "",
                Map = "", Pin = "", Time = "", Day = "", Sun = "", Event = "",
                Spark = "", ViewAR = "", Star = "", Car = "", Layers = "", Touch = "",
                Hand = "", Explore = "", Family = "", Book = "", Camera = "", Fort = "",
                Train = "", Temple = "", Lightbulb = "", Lock = "", Reset = "";
        }

        [MenuItem("Smarak/Build Demo HUD")]
        public static void BuildMenu()
        {
            var ok = Build(out var report);
            Debug.Log(report);
            EditorUtility.DisplayDialog("HUD builder", ok ? "Done. See Console." : "FAILED. See Console.", "OK");
        }

        public static void BuildBatch()
        {
            var ok = Build(out var report);
            Debug.Log(report);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Build(out string report)
        {
            var log = new System.Text.StringBuilder("[HUD] ");
            var scene = EditorSceneManager.OpenScene(k_ScenePath, OpenSceneMode.Single);

            var menu = Object.FindAnyObjectByType<ARTemplateMenuManager>(FindObjectsInactive.Include);
            var planes = Object.FindAnyObjectByType<ARPlaneManager>(FindObjectsInactive.Include);
            var trigger = Object.FindAnyObjectByType<ARInteractorSpawnTrigger>(FindObjectsInactive.Include);
            if (menu == null || planes == null || trigger == null)
            {
                report = log.Append($"FAIL: menu={menu != null} planes={planes != null} trigger={trigger != null}").ToString();
                return false;
            }
            var placer = Object.FindAnyObjectByType<MarkerPlacer>(FindObjectsInactive.Include);
            if (placer == null)
            {
                report = log.Append("FAIL: no MarkerPlacer in scene (run Smarak > Build Marker Placement first). Scene NOT saved.").ToString();
                return false;
            }

            // Guide content: must parse, have the four parts, and every prefab hotspot part id must exist.
            var contentAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(k_ContentPath);
            var content = contentAsset != null ? GuideContent.Parse(contentAsset.text) : null;
            if (content == null || content.parts == null || content.parts.Length == 0)
            {
                report = log.Append($"FAIL: {k_ContentPath} missing or invalid. Scene NOT saved.").ToString();
                return false;
            }
            var longest = "";
            foreach (var id in new[] { "dome", "minarets", "chhatris", "pishtaq" })
            {
                var part = content.Find(id);
                if (part == null || part.facts == null || part.facts.Length == 0 || string.IsNullOrEmpty(part.title))
                {
                    report = log.Append($"FAIL: guide part '{id}' missing, untitled or without facts. Scene NOT saved.").ToString();
                    return false;
                }
                foreach (var f in part.facts)
                    if (f.Length > longest.Length) longest = f;
                if (part.questions == null || part.questions.Length != 2)
                {
                    report = log.Append($"FAIL: guide part '{id}' needs exactly 2 questions. Scene NOT saved.").ToString();
                    return false;
                }
                foreach (var q in part.questions)
                    if (q == null || string.IsNullOrWhiteSpace(q.q) || string.IsNullOrWhiteSpace(q.answer) || q.q.Length > k_MaxQuestionChars)
                    {
                        report = log.Append($"FAIL: guide part '{id}' has a question with no label, no answer or a label over {k_MaxQuestionChars} chars ('{q?.q}'). Scene NOT saved.").ToString();
                        return false;
                    }
            }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(k_PrefabPath);
            if (prefab == null)
            {
                report = log.Append($"FAIL: {k_PrefabPath} missing (run Build Monument Prefab). Scene NOT saved.").ToString();
                return false;
            }
            var hotspotIds = new System.Collections.Generic.HashSet<string>();
            foreach (var h in prefab.GetComponentsInChildren<GuideHotspot>(true))
                if (!h.isOccluder)
                    hotspotIds.Add(h.partId);
            foreach (var id in hotspotIds)
                if (content.Find(id) == null)
                {
                    report = log.Append($"FAIL: prefab hotspot part '{id}' has no entry in {k_ContentPath}. Scene NOT saved.").ToString();
                    return false;
                }
            const int maxHomeFact = 180;
            if (content.homeFacts == null || content.homeFacts.Length < 2)
            {
                report = log.Append("FAIL: guide content needs at least 2 homeFacts. Scene NOT saved.").ToString();
                return false;
            }
            foreach (var f in content.homeFacts)
                if (string.IsNullOrWhiteSpace(f) || f.Length > maxHomeFact)
                {
                    report = log.Append($"FAIL: a homeFact is empty or over {maxHomeFact} chars ('{f}'). Scene NOT saved.").ToString();
                    return false;
                }
            log.Append($"guide content: {content.parts.Length} parts, longest fact {longest.Length} chars; prefab hotspot parts: {string.Join(", ", hotspotIds)}\n");

            var canvas = menu.transform; // "UI" canvas carries the menu manager

            // Template onboarding off: our HUD replaces it.
            var goals = canvas.GetComponent<GoalManager>();
            if (goals != null) goals.enabled = false;
            foreach (var name in new[] { "Greeting Prompt", "Coaching UI" })
            {
                var t = canvas.Find(name);
                if (t != null) { t.gameObject.SetActive(false); log.Append($"{name} off; "); }
                else log.Append($"WARN {name} not found; ");
            }
            log.Append("GoalManager disabled\n");

            foreach (var n in new[] { k_HudName, k_HomeName, k_AppName, k_TintName })
            {
                var old = canvas.Find(n);
                if (old != null) Object.DestroyImmediate(old.gameObject);
            }

            LoadSprites();
            LoadFonts(log);
            var tmpRes = new TMP_DefaultControls.Resources { standard = s_Rounded, background = s_Rounded };

            // Root: full screen, fitted to the safe area, drawn above the template UI.
            var hud = NewRect(k_HudName, canvas);
            Stretch(hud, Vector2.zero, Vector2.one);
            hud.gameObject.AddComponent<SafeAreaFitter>();
            hud.SetAsLastSibling();
            var inner = k_CanvasWidth - 2 * k_Margin - 2 * k_Pad; // content width inside a panel

            // Top: instruction banner.
            var banner = Panel("Instruction Panel", hud);
            Anchor(banner, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -16), new Vector2(-2 * k_Margin, 124));
            var homeBtn = Button("Home Button", banner, tmpRes, "", false, out var homeText);
            Object.DestroyImmediate(homeText.gameObject);
            Anchor((RectTransform)homeBtn.transform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(14, 0), new Vector2(k_Touch, k_Touch));
            var house = NewRect("House", homeBtn.transform);
            Anchor(house, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(48, 48));
            var houseImg = house.gameObject.AddComponent<Image>();
            houseImg.sprite = s_House; houseImg.color = Color.white; houseImg.raycastTarget = false;
            var instruction = Text("Instruction", banner, "Move your phone slowly over a table", k_BodyFont, Color.white);
            Stretch(instruction.rectTransform, Vector2.zero, Vector2.one, k_Pad);
            instruction.rectTransform.offsetMin = new Vector2(14 + k_Touch + 12, k_Pad); // clear of the Home button

            // Bottom: disclaimer, always visible.
            var disclaimer = Text("Disclaimer", hud, k_Disclaimer, 22, new Color(1, 1, 1, 0.8f));
            Anchor(disclaimer.rectTransform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 4), new Vector2(-2 * k_Margin, 32));
            disclaimer.fontStyle = FontStyles.Italic;

            // Bottom: controls, shown once the monument is placed. Sizes itself to its content, so collapsing
            // the slider group shrinks it to the button row.
            var controls = Panel("Controls Panel", hud);
            Anchor(controls, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 40), new Vector2(-2 * k_Margin, 0));
            var vl = controls.gameObject.AddComponent<VerticalLayoutGroup>();
            vl.padding = new RectOffset((int)k_Pad, (int)k_Pad, 16, (int)k_Pad);
            vl.spacing = 8;
            vl.childControlWidth = vl.childControlHeight = true;
            vl.childForceExpandWidth = true; vl.childForceExpandHeight = false;
            var fit = controls.gameObject.AddComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var sliderGroup = NewRect("Slider Group", controls);
            var sgl = sliderGroup.gameObject.AddComponent<VerticalLayoutGroup>();
            sgl.spacing = 0;
            sgl.childControlWidth = sgl.childControlHeight = true;
            sgl.childForceExpandWidth = true; sgl.childForceExpandHeight = false;
            var slider = LabelledSlider(sliderGroup, "Reconstruction", 1f, out var reconValue);
            var shadowSlider = LabelledSlider(sliderGroup, "Shadows", 0.6f, out var shadowValue);

            // Time of day: one chip per TimeOfDay.Preset, in enum order. TimeOfDay colours the selected chip.
            var todLabelRow = NewRect("Time Label Row", sliderGroup);
            Fixed(todLabelRow.gameObject, 36);
            var todLabel = Text("Time Label", todLabelRow, "Time of day", k_LabelFont, k_Accent);
            todLabel.alignment = TextAlignmentOptions.MidlineLeft;
            Stretch(todLabel.rectTransform, Vector2.zero, Vector2.one);
            var chipRow = NewRect("Time Chips", sliderGroup);
            Fixed(chipRow.gameObject, k_Touch);
            var chipLayout = chipRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            chipLayout.spacing = 10;
            chipLayout.childControlWidth = chipLayout.childControlHeight = true;
            chipLayout.childForceExpandWidth = chipLayout.childForceExpandHeight = true;
            var presetNames = System.Enum.GetNames(typeof(TimeOfDay.Preset));
            var chips = new Button[presetNames.Length];
            for (var i = 0; i < presetNames.Length; i++)
            {
                chips[i] = Button($"Time {presetNames[i]} Chip", chipRow, tmpRes, presetNames[i], false, out var chipLabel);
                chips[i].image.sprite = s_Rounded; // filled amber when on, clear when off (TimeOfDay paints it; same start state here)
                chips[i].image.color = i == 0 ? k_Accent : Color.clear;
                chipLabel.color = i == 0 ? k_OnAccent : k_Muted;
                chipLabel.fontSizeMax = 26; chipLabel.fontSizeMin = 20; chipLabel.fontSize = 26;
            }

            // Button row: Reset | Hide planes | Lock (primary) | collapse chevron.
            var row = NewRect("Button Row", controls);
            Fixed(row.gameObject, k_Touch);
            var rowLayout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            rowLayout.spacing = 12;
            rowLayout.childControlWidth = rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = false; // flexibleWidth shares the row; the chevron stays square
            rowLayout.childForceExpandHeight = true;
            var reset = Button("Reset Button", row, tmpRes, "Reset", false, out _);
            var planesBtn = Button("Planes Button", row, tmpRes, "Hide planes", false, out var planesLabel);
            var lockBtn = Button("Lock Button", row, tmpRes, "Lock", true, out var lockLabel);
            var collapseBtn = Button("Collapse Button", row, tmpRes, "", false, out var collapseText);
            Object.DestroyImmediate(collapseText.gameObject);
            var chevron = NewRect("Chevron", collapseBtn.transform);
            Anchor(chevron, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(40, 40));
            var chevronImg = chevron.gameObject.AddComponent<Image>();
            chevronImg.sprite = s_Chevron; chevronImg.color = Color.white; chevronImg.raycastTarget = false;
            foreach (var b in new[] { reset, planesBtn, lockBtn })
                b.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
            var cle = collapseBtn.gameObject.AddComponent<LayoutElement>();
            cle.minWidth = cle.preferredWidth = k_Touch; cle.flexibleWidth = 0;

            controls.gameObject.SetActive(false);

            // Bottom: guide card, replaces the controls panel while a part is open.
            // Body height comes from the longest fact at the real width, so nothing is hard-coded.
            var card = Panel("Guide Card", hud);
            var cardTitle = Text("Card Title", card, "Title", 40, k_Accent);
            cardTitle.fontStyle = FontStyles.Bold;
            cardTitle.alignment = TextAlignmentOptions.MidlineLeft;
            Anchor(cardTitle.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, 1), new Vector2(k_Pad, -12), new Vector2(-2 * k_Pad - k_Touch - 8, k_Touch));
            var closeBtn = Button("Card Close Button", card, tmpRes, "\u00d7", false, out var closeLabel);
            closeLabel.enableAutoSizing = false;
            closeLabel.fontSize = 64; closeLabel.fontStyle = FontStyles.Normal;
            Anchor((RectTransform)closeBtn.transform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(1, 1), new Vector2(-k_Pad + 8, -12), new Vector2(k_Touch, k_Touch));

            var cardBody = Text("Card Body", card, "Fact", k_CardBodyFont, Color.white);
            cardBody.alignment = TextAlignmentOptions.TopLeft;
            cardBody.overflowMode = TextOverflowModes.Ellipsis; // a Gemini answer longer than asked for is cut, never spills
            // Tallest rendered fact or answer (offline ones, and the longest question with a 50-word Gemini answer),
            // not the most characters: long words can wrap to more lines.
            var tallest = 0f;
            var longestQ = "";
            foreach (var part in content.parts)
            {
                foreach (var f in part.facts)
                    tallest = Mathf.Max(tallest, cardBody.GetPreferredValues(f, inner, 0f).y);
                foreach (var q in part.questions)
                {
                    tallest = Mathf.Max(tallest, cardBody.GetPreferredValues(GuideController.AnswerText(q.q, q.answer), inner, 0f).y);
                    if (q.q.Length > longestQ.Length) longestQ = q.q;
                }
            }
            tallest = Mathf.Max(tallest, cardBody.GetPreferredValues(GuideController.AnswerText(longestQ, k_SampleAnswer), inner, 0f).y);
            var bodyHeight = Mathf.Ceil(tallest) + 8f;
            var bodyTop = 12 + k_Touch + 4;
            Anchor(cardBody.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -bodyTop), new Vector2(-2 * k_Pad, bodyHeight));

            // Question chips: two secondary buttons above the nav row; labels are set per part at runtime.
            var qRow = NewRect("Card Question Row", card);
            Anchor(qRow, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, k_Pad + k_Touch + 12), new Vector2(-2 * k_Pad, k_Touch));
            var qLayout = qRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            qLayout.spacing = 12;
            qLayout.childControlWidth = qLayout.childControlHeight = true;
            qLayout.childForceExpandWidth = qLayout.childForceExpandHeight = true;
            var questionChips = new Button[2];
            for (var i = 0; i < questionChips.Length; i++)
            {
                questionChips[i] = Button($"Card Question {i + 1}", qRow, tmpRes, content.parts[0].questions[i].q, false, out var qLabel);
                qLabel.fontSizeMax = 28; qLabel.fontSize = 28; qLabel.fontSizeMin = 20;
            }

            var nav = NewRect("Card Nav Row", card);
            Anchor(nav, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, k_Pad), new Vector2(-2 * k_Pad, k_Touch));
            var navLayout = nav.gameObject.AddComponent<HorizontalLayoutGroup>();
            navLayout.spacing = 12;
            navLayout.childControlWidth = navLayout.childControlHeight = true;
            navLayout.childForceExpandWidth = false; // Back/Next flex, the page label keeps its 120
            navLayout.childForceExpandHeight = true;
            var backBtn = Button("Card Back Button", nav, tmpRes, "Back", false, out _);
            var pageText = Text("Card Page", nav, "1 / 1", k_LabelFont, new Color(1, 1, 1, 0.8f));
            var nextBtn = Button("Card Next Button", nav, tmpRes, "Next", true, out _);
            pageText.transform.SetSiblingIndex(1);
            pageText.textWrappingMode = TextWrappingModes.NoWrap; // "Guide AI" / "Offline" while an answer shows
            pageText.enableAutoSizing = true; pageText.fontSizeMin = 20; pageText.fontSizeMax = k_LabelFont;
            var pageLe = pageText.gameObject.AddComponent<LayoutElement>();
            pageLe.minWidth = 120; pageLe.preferredWidth = 120; pageLe.flexibleWidth = 0;
            foreach (var b in new[] { backBtn, nextBtn })
                b.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;

            var cardHeight = bodyTop + bodyHeight + 16 + k_Touch + 12 + k_Touch + k_Pad;
            Anchor(card, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 40), new Vector2(-2 * k_Margin, cardHeight));
            card.gameObject.SetActive(false);
            log.Append($"card: body {k_CardBodyFont} units at width {inner}, longest fact {longest.Length} chars, answers incl. 50-word sample -> body {bodyHeight}, card {cardHeight} units\n");
            var ok = true;
            if (bodyHeight <= 8f)
            { log.Append("FAIL: could not measure the card body\n"); ok = false; }

            // Guide controller on the HUD root.
            var guide = hud.gameObject.AddComponent<GuideController>();
            var guideSo = new SerializedObject(guide);
            guideSo.FindProperty("m_Content").objectReferenceValue = contentAsset;
            guideSo.FindProperty("m_CardPanel").objectReferenceValue = card.gameObject;
            guideSo.FindProperty("m_Title").objectReferenceValue = cardTitle;
            guideSo.FindProperty("m_Body").objectReferenceValue = cardBody;
            guideSo.FindProperty("m_Page").objectReferenceValue = pageText;
            guideSo.FindProperty("m_NextButton").objectReferenceValue = nextBtn;
            guideSo.FindProperty("m_BackButton").objectReferenceValue = backBtn;
            guideSo.FindProperty("m_CloseButton").objectReferenceValue = closeBtn;
            var qChipsProp = guideSo.FindProperty("m_QuestionChips");
            qChipsProp.arraySize = questionChips.Length;
            for (var i = 0; i < questionChips.Length; i++)
                qChipsProp.GetArrayElementAtIndex(i).objectReferenceValue = questionChips[i];
            guideSo.ApplyModifiedPropertiesWithoutUndo();

            // Wire the HUD script.
            var hudScript = hud.gameObject.AddComponent<SmarakHUD>();
            var so = new SerializedObject(hudScript);
            so.FindProperty("m_Instruction").objectReferenceValue = instruction;
            so.FindProperty("m_Slider").objectReferenceValue = slider;
            so.FindProperty("m_ResetButton").objectReferenceValue = reset;
            so.FindProperty("m_PlanesButton").objectReferenceValue = planesBtn;
            so.FindProperty("m_PlanesLabel").objectReferenceValue = planesLabel;
            so.FindProperty("m_ControlsPanel").objectReferenceValue = controls.gameObject;
            so.FindProperty("m_ShadowSlider").objectReferenceValue = shadowSlider;
            so.FindProperty("m_LockButton").objectReferenceValue = lockBtn;
            so.FindProperty("m_LockLabel").objectReferenceValue = lockLabel;
            so.FindProperty("m_Guide").objectReferenceValue = guide;
            var estimator = Object.FindAnyObjectByType<LightEstimator>(FindObjectsInactive.Include);
            so.FindProperty("m_Sun").objectReferenceValue = estimator != null ? estimator.GetComponent<Light>() : null;
            so.FindProperty("m_MarkerPlacer").objectReferenceValue = placer;
            so.FindProperty("m_PlaneManager").objectReferenceValue = planes;
            so.FindProperty("m_SpawnTrigger").objectReferenceValue = trigger;
            so.FindProperty("m_MenuManager").objectReferenceValue = menu;
            so.FindProperty("m_SliderGroup").objectReferenceValue = sliderGroup.gameObject;
            so.FindProperty("m_CollapseButton").objectReferenceValue = collapseBtn;
            so.FindProperty("m_CollapseIcon").objectReferenceValue = chevron;
            so.FindProperty("m_ReconstructionValue").objectReferenceValue = reconValue;
            so.FindProperty("m_ShadowValue").objectReferenceValue = shadowValue;
            so.ApplyModifiedPropertiesWithoutUndo();

            var home = BuildHome(canvas, tmpRes, content, out var exploreBtn, out var planBtn, out var homeSafe, out var homeMain, out var homeFact);
            var app = NewRect(k_AppName, canvas);
            var flow = app.gameObject.AddComponent<AppFlow>();
            var appSo = new SerializedObject(flow);
            appSo.FindProperty("m_Home").objectReferenceValue = home;
            appSo.FindProperty("m_ExploreButton").objectReferenceValue = exploreBtn;
            appSo.FindProperty("m_HomeButton").objectReferenceValue = homeBtn;
            appSo.FindProperty("m_Hud").objectReferenceValue = hud.gameObject;
            appSo.FindProperty("m_HudScript").objectReferenceValue = hudScript;
            appSo.FindProperty("m_Guide").objectReferenceValue = guide;
            appSo.FindProperty("m_GuideContent").objectReferenceValue = contentAsset;
            appSo.FindProperty("m_HomeFact").objectReferenceValue = homeFact;
            appSo.FindProperty("m_MarkerPlacer").objectReferenceValue = placer;
            appSo.FindProperty("m_SpawnTrigger").objectReferenceValue = trigger;
            appSo.ApplyModifiedPropertiesWithoutUndo();
            if (!BuildPlanner((RectTransform)home.transform, homeSafe, homeMain, planBtn, flow, tmpRes, log, out var plannerSo))
            {
                report = log.Append("Scene NOT saved.").ToString();
                return false;
            }
            home.transform.SetAsLastSibling(); // above the HUD and the template UI

            // Time of day: TimeOfDay on the sun, and a sky tint that darkens/warms only the camera feed. The tint is its
            // own camera-space canvas far behind anything placed (15 m, far clip is 20 m), so the Taj and its shadow
            // draw over it, the Taj keeps its own preset lighting, and the HUD (overlay canvas) stays untinted.
            foreach (var r in scene.GetRootGameObjects())
                if (r.name == k_TintName) Object.DestroyImmediate(r);
            var arCam = Object.FindAnyObjectByType<ARCameraManager>(FindObjectsInactive.Include);
            var arCamera = arCam != null ? arCam.GetComponent<Camera>() : null;
            if (arCamera == null)
            {
                report = log.Append("FAIL: no AR camera (ARCameraManager + Camera). Scene NOT saved.").ToString();
                return false;
            }
            var tintRoot = new GameObject(k_TintName, typeof(RectTransform));
            tintRoot.layer = canvas.gameObject.layer;
            var tintCanvas = tintRoot.AddComponent<Canvas>();
            tintCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            tintCanvas.worldCamera = arCamera;
            tintCanvas.planeDistance = 15f;
            tintCanvas.sortingOrder = -100;
            var tint = NewRect("Tint", tintRoot.transform);
            Stretch(tint, Vector2.zero, Vector2.one);
            var tintImg = tint.gameObject.AddComponent<Image>();
            tintImg.color = Color.clear; tintImg.raycastTarget = false; tintImg.enabled = false;
            log.Append($"sky tint canvas at {tintCanvas.planeDistance} m on '{arCamera.name}' (far clip {arCamera.farClipPlane} m)\n");
            if (arCamera.farClipPlane <= tintCanvas.planeDistance)
            { log.Append("FAIL: tint canvas beyond the far clip plane\n"); ok = false; }
            if (estimator == null)
            {
                report = log.Append("FAIL: no LightEstimator (run Smarak > Build Day 5 Lighting first). Scene NOT saved.").ToString();
                return false;
            }
            var tod = estimator.GetComponent<TimeOfDay>();
            if (tod == null) tod = estimator.gameObject.AddComponent<TimeOfDay>();
            var todSo = new SerializedObject(tod);
            todSo.FindProperty("m_Estimator").objectReferenceValue = estimator;
            todSo.FindProperty("m_Tint").objectReferenceValue = tintImg;
            var chipsProp = todSo.FindProperty("m_Chips");
            chipsProp.arraySize = chips.Length;
            for (var i = 0; i < chips.Length; i++)
                chipsProp.GetArrayElementAtIndex(i).objectReferenceValue = chips[i];
            todSo.FindProperty("m_ChipOn").colorValue = k_Accent;   // segmented control: amber fill on,
            todSo.FindProperty("m_ChipOff").colorValue = Color.clear; // nothing off (the track shows through)
            todSo.FindProperty("m_TextOn").colorValue = k_OnAccent;
            todSo.FindProperty("m_TextOff").colorValue = k_Muted;
            todSo.ApplyModifiedPropertiesWithoutUndo();
            log.Append($"time of day: {chips.Length} chips, TimeOfDay on '{estimator.name}'\n");
            log.Append("home screen + AppFlow built (app opens on Home)\n");

            // Every reference must be set, on all five components (array elements included).
            for (var i = 0; i < chips.Length; i++)
                if (chips[i] == null) { log.Append($"FAIL: time chip {i} missing\n"); ok = false; }
            foreach (var target in new[] { so, guideSo, appSo, todSo, plannerSo })
            {
                var it = target.GetIterator();
                for (var enter = true; it.NextVisible(enter); enter = false)
                    if (it.propertyType == SerializedPropertyType.ObjectReference && it.name != "m_Script" && it.objectReferenceValue == null)
                    { log.Append($"FAIL: {target.targetObject.GetType().Name}.{it.name} unset\n"); ok = false; }
            }
            if (!ok) { report = log.Append("Scene NOT saved.").ToString(); return false; }

            LockPortrait(log);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            report = log.Append("built Smarak HUD under '").Append(canvas.name).Append("', scene saved. OK").ToString();
            return true;
        }

        /// <summary>
        /// One slider block: a label row (name left, value right) above a slider whose touch area is the full
        /// 44 pt row while the visible track stays thin. A transparent image on the slider root catches touches.
        /// </summary>
        static Slider LabelledSlider(Transform parent, string label, float value, out TMP_Text valueText)
        {
            var labelRow = NewRect(label + " Label Row", parent);
            Fixed(labelRow.gameObject, 36);
            var name = Text(label + " Label", labelRow, label, k_LabelFont, k_Accent);
            name.alignment = TextAlignmentOptions.MidlineLeft;
            Stretch(name.rectTransform, Vector2.zero, Vector2.one);
            valueText = Text(label + " Value", labelRow, "", k_LabelFont, Color.white);
            valueText.alignment = TextAlignmentOptions.MidlineRight;
            Stretch(valueText.rectTransform, Vector2.zero, Vector2.one);

            var root = NewRect(label + " Slider", parent);
            Fixed(root.gameObject, k_SliderHit);
            var hit = root.gameObject.AddComponent<Image>();
            hit.color = new Color(0, 0, 0, 0); // invisible touch area

            var bg = NewRect("Background", root);
            Anchor(bg, new Vector2(0, 0.5f), new Vector2(1, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-k_Knob, k_Track));
            var bgImg = bg.gameObject.AddComponent<Image>();
            bgImg.sprite = s_Rounded; bgImg.type = Image.Type.Sliced; bgImg.pixelsPerUnitMultiplier = 4f;
            bgImg.color = k_Track_; bgImg.raycastTarget = false;

            var fillArea = NewRect("Fill Area", root);
            Anchor(fillArea, new Vector2(0, 0.5f), new Vector2(1, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-k_Knob, k_Track));
            var fill = NewRect("Fill", fillArea);
            Stretch(fill, Vector2.zero, new Vector2(0, 1));
            var fillImg = fill.gameObject.AddComponent<Image>();
            fillImg.sprite = s_Rounded; fillImg.type = Image.Type.Sliced; fillImg.pixelsPerUnitMultiplier = 4f;
            fillImg.sprite = s_Gradient; fillImg.color = Color.white; fillImg.raycastTarget = false;

            var handleArea = NewRect("Handle Slide Area", root);
            Stretch(handleArea, Vector2.zero, Vector2.one);
            handleArea.offsetMin = new Vector2(k_Knob / 2, 0); handleArea.offsetMax = new Vector2(-k_Knob / 2, 0);
            var handle = NewRect("Handle", handleArea);
            // The Slider stretches the handle to the slide area's height (anchors y 0..1), so the size is an offset.
            Anchor(handle, new Vector2(0, 0), new Vector2(0, 1), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(k_Knob, k_Knob - k_SliderHit));
            var handleImg = handle.gameObject.AddComponent<Image>();
            handleImg.sprite = s_Knob; handleImg.color = Color.white; handleImg.raycastTarget = false;

            var slider = root.gameObject.AddComponent<Slider>();
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = handleImg;
            slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            slider.minValue = 0; slider.maxValue = 1; slider.value = value;
            var colors = slider.colors; colors.pressedColor = new Color(0.9f, 0.9f, 0.9f); slider.colors = colors;
            return slider;
        }

        static void Fixed(GameObject go, float height)
        {
            var le = go.AddComponent<LayoutElement>();
            le.minHeight = le.preferredHeight = height; le.flexibleHeight = 0;
        }

        /// <summary>
        /// Generated UI sprites (rounded rect, circle, chevron), written once into <see cref="k_SpriteDir"/>.
        /// Anti-aliased by 4x4 supersampling. The rounded rect is 9-sliced with a 32 px border.
        /// </summary>
        static void LoadSprites()
        {
            s_Rounded = MakeSprite("RoundedRect", 96, 32, (x, y) => RoundedRect(x, y, 96, 32));
            s_Circle = MakeSprite("Circle", 128, 0, (x, y) => Circle(x, y, 64f, 64f, 62f) ? 1f : 0f);
            s_Chevron = MakeSprite("Chevron", 64, 0, (x, y) => Chevron(x, y));
            s_House = MakeSprite("House", 64, 0, (x, y) => House(x, y));
            s_MapPin = MakeSprite("MapPin", 64, 0, (x, y) => MapPin(x, y));
            // Redesign: tint decides the colour. Outlined = 2 px rim + 25% fill (chips, cards, secondary buttons);
            // Ring = rim only (panel borders); Gradient = amber, baked colour (primary buttons, tint white).
            s_Outlined = MakeSprite("Outlined", 96, 32, (x, y) => Outline(RoundedSdf(x, y, 96, 32), 2f, 0.25f));
            s_Ring = MakeSprite("Ring", 96, 32, (x, y) => Outline(RoundedSdf(x, y, 96, 32), 2f, 0f));
            s_Gradient = MakeSprite("AmberGradient", 96, 32, (x, y) => RoundedRect(x, y, 96, 32),
                                    (x, y) => Color.Lerp(k_AccentLight, k_Accent, x / 96f));
            // Soft halo around a rounded rect inset 40 px (the "heritage glow"); 9-sliced so it fits any button.
            s_Glow = MakeSprite("Glow", 128, 60, (x, y) =>
            {
                var d = RoundedSdf(x - 40f, y - 40f, 48, 20);
                return d <= 0f ? 1f : Mathf.Pow(Mathf.Clamp01(1f - d / 40f), 2f);
            });
            // Slider knob: white disc with an amber rim (colour baked, tint white).
            s_Knob = MakeSprite("Knob", 128, 0, (x, y) => Circle(x, y, 64f, 64f, 62f) ? 1f : 0f,
                                (x, y) => (x - 64f) * (x - 64f) + (y - 64f) * (y - 64f) > 50f * 50f ? k_Accent : Color.white);
            s_CircleRing = MakeSprite("CircleRing", 128, 0, (x, y) =>
            {
                var d = Mathf.Sqrt((x - 64f) * (x - 64f) + (y - 64f) * (y - 64f)) - 62f;
                return Outline(d, 5f, 0.14f);
            });
        }

        /// <summary>Signed distance to a rounded square of side <paramref name="size"/> at the origin (negative inside).</summary>
        static float RoundedSdf(float x, float y, float size, float r)
        {
            var h = size / 2f;
            var qx = Mathf.Abs(x - h) - (h - r); var qy = Mathf.Abs(y - h) - (h - r);
            var ox = Mathf.Max(qx, 0f); var oy = Mathf.Max(qy, 0f);
            return Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
        }

        /// <summary>Coverage for an outlined shape: 1 within <paramref name="rim"/> of the edge, <paramref name="fill"/> inside.</summary>
        static float Outline(float d, float rim, float fill) => d > 0f ? 0f : d > -rim ? 1f : fill;

        /// <summary>
        /// Inter (body, SemiBold and Bold through TMP's weight table, so FontStyles.Bold is the real bold) and the
        /// Material Symbols icon font as Inter's fallback. Dynamic SDF assets, made once into Fonts/Generated.
        /// </summary>
        static void LoadFonts(System.Text.StringBuilder log)
        {
            const string ascii = " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~·•–—‘’“”…›‹×°";
            s_Font = FontAsset("Inter-Regular.ttf", "Inter Regular SDF", ascii);
            s_FontSemi = FontAsset("Inter-SemiBold.ttf", "Inter SemiBold SDF", ascii);
            s_FontBold = FontAsset("Inter-Bold.ttf", "Inter Bold SDF", ascii);
            var icons = typeof(Ic).GetFields();
            var glyphs = new System.Text.StringBuilder();
            foreach (var f in icons) glyphs.Append((string)f.GetValue(null));
            s_Icons = FontAsset("MaterialSymbolsRounded.ttf", "Material Symbols SDF", glyphs.ToString());
            foreach (var f in icons)
                if (!s_Icons.HasCharacter(((string)f.GetValue(null))[0], false, true))
                    log.Append($"WARN icon {f.Name} not in Material Symbols\n");

            var fallbacks = new System.Collections.Generic.List<TMP_FontAsset> { s_Icons };
            if (TMP_Settings.defaultFontAsset != null) fallbacks.Add(TMP_Settings.defaultFontAsset); // odd characters
            foreach (var fa in new[] { s_Font, s_FontSemi, s_FontBold })
            {
                fa.fallbackFontAssetTable = new System.Collections.Generic.List<TMP_FontAsset>(fallbacks);
                var table = fa.fontWeightTable;
                table[6].regularTypeface = s_FontSemi;
                table[7].regularTypeface = s_FontBold;
                EditorUtility.SetDirty(fa);
            }
            AssetDatabase.SaveAssets();
            log.Append("fonts: Inter Regular/SemiBold/Bold + Material Symbols fallback\n");
        }

        static TMP_FontAsset FontAsset(string ttf, string name, string preload)
        {
            var dir = $"{k_FontDir}/Generated";
            var path = $"{dir}/{name}.asset";
            var fa = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            if (fa == null)
            {
                System.IO.Directory.CreateDirectory(dir);
                var font = AssetDatabase.LoadAssetAtPath<Font>($"{k_FontDir}/{ttf}");
                if (font == null) throw new System.Exception($"font {k_FontDir}/{ttf} missing");
                fa = TMP_FontAsset.CreateFontAsset(font, 90, 9, UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA, 1024, 1024);
                fa.name = name;
                AssetDatabase.CreateAsset(fa, path);
                fa.atlasTextures[0].name = name + " Atlas";
                AssetDatabase.AddObjectToAsset(fa.atlasTextures[0], fa);
                fa.material.name = name + " Material";
                AssetDatabase.AddObjectToAsset(fa.material, fa);
            }
            fa.TryAddCharacters(preload, out _);
            EditorUtility.SetDirty(fa);
            return fa;
        }

        /// <summary>Map pin: a filled teardrop (round head, point at the bottom) with a round hole. Texture y is up.</summary>
        static float MapPin(float x, float y)
        {
            const float cx = 32f, cy = 40f, r = 19f, tipY = 4f;
            if (Circle(x, y, cx, cy, 7.5f)) return 0f; // the hole
            if (Circle(x, y, cx, cy, r)) return 1f;   // the head
            // Body: narrows linearly from nearly the head's width at its centre to a point at the tip.
            if (y < tipY || y > cy) return 0f;
            var half = r * 0.92f * (y - tipY) / (cy - tipY);
            return Mathf.Abs(x - cx) <= half ? 1f : 0f;
        }

        /// <summary>House outline for the Home button: roof strokes plus walls, door gap at the bottom. Texture y is up.</summary>
        static float House(float x, float y)
        {
            const float w = 3.5f; // half stroke, 7 px lines like the chevron
            var roof = SegDist(x, y, 6, 30, 32, 56) <= w || SegDist(x, y, 32, 56, 58, 30) <= w;
            var walls = SegDist(x, y, 14, 36, 14, 8) <= w || SegDist(x, y, 50, 36, 50, 8) <= w ||
                        SegDist(x, y, 14, 8, 26, 8) <= w || SegDist(x, y, 38, 8, 50, 8) <= w;
            var door = SegDist(x, y, 26, 8, 26, 24) <= w || SegDist(x, y, 26, 24, 38, 24) <= w || SegDist(x, y, 38, 24, 38, 8) <= w;
            return roof || walls || door ? 1f : 0f;
        }

        /// <summary>
        /// The Home screen: opaque full-bleed background (the AR camera keeps running behind it), content in the
        /// safe area. Title block at the top, a three-step "how it works" panel in the middle, the Explore button
        /// and disclaimer at the bottom. Returns its CanvasGroup (AppFlow fades it).
        /// </summary>
        static CanvasGroup BuildHome(Transform canvas, TMP_DefaultControls.Resources res, GuideContent content, out Button explore, out Button plan, out RectTransform safe, out RectTransform main, out TMP_Text fact)
        {
            var root = NewRect(k_HomeName, canvas);
            Stretch(root, Vector2.zero, Vector2.one);
            var bg = root.gameObject.AddComponent<Image>();
            bg.color = k_HomeBg; // raycast target on: swallows every touch while Home is up
            var group = root.gameObject.AddComponent<CanvasGroup>();

            safe = NewRect("Home Safe Area", root);
            Stretch(safe, Vector2.zero, Vector2.one);
            safe.gameObject.AddComponent<SafeAreaFitter>();
            // Main page; the planner's Form and Route pages are siblings (VisitPlanner switches them).
            main = NewRect("Home Main", safe);
            Stretch(main, Vector2.zero, Vector2.one);

            // Title block, from the top.
            var eyebrow = Text("Home Eyebrow", main, "AR HERITAGE GUIDE", 26, k_Accent);
            eyebrow.characterSpacing = 18; eyebrow.fontStyle = FontStyles.Bold;
            Anchor(eyebrow.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -110), new Vector2(-2 * k_Margin, 40));
            var title = Text("Home Title", main, "Smarak", 132, Color.white);
            title.fontStyle = FontStyles.Bold;
            Anchor(title.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -160), new Vector2(-2 * k_Margin, 160));
            var tagline = Text("Home Tagline", main, "See the Taj Mahal rebuilt\non your table", 38, new Color(1, 1, 1, 0.82f));
            Anchor(tagline.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -330), new Vector2(-2 * k_Margin, 110));
            var rule = NewRect("Home Rule", main);
            Anchor(rule, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -470), new Vector2(120, 4));
            var ruleImg = rule.gameObject.AddComponent<Image>();
            ruleImg.color = k_Accent; ruleImg.raycastTarget = false;

            // "Did you know?" in the band between the rule and the steps; AppFlow picks a fact each time Home shows.
            var factLabel = Text("Home Fact Label", main, "DID YOU KNOW?", 24, k_Accent);
            factLabel.characterSpacing = 12; factLabel.fontStyle = FontStyles.Bold;
            Anchor(factLabel.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -515), new Vector2(-2 * k_Margin, 36));
            var longestHome = "";
            foreach (var f in content.homeFacts)
                if (f.Length > longestHome.Length) longestHome = f;
            fact = Text("Home Fact", main, longestHome, 30, new Color(1, 1, 1, 0.9f));
            fact.alignment = TextAlignmentOptions.Top;
            fact.overflowMode = TextOverflowModes.Ellipsis;
            Anchor(fact.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -559), new Vector2(-2 * k_Margin - 2 * k_Pad, 150));

            // How it works: three numbered steps, panel sized to its content, centred a little below the middle.
            var steps = Panel("Home Steps", main);
            Anchor(steps, new Vector2(0, 0.5f), new Vector2(1, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -120), new Vector2(-2 * k_Margin, 0));
            steps.GetComponent<Image>().raycastTarget = false;
            var sl = steps.gameObject.AddComponent<VerticalLayoutGroup>();
            sl.padding = new RectOffset(28, 28, 28, 28);
            sl.spacing = 24;
            sl.childControlWidth = sl.childControlHeight = true;
            sl.childForceExpandWidth = true; sl.childForceExpandHeight = false;
            var sf = steps.gameObject.AddComponent<ContentSizeFitter>();
            sf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var stepTexts = new[]
            {
                "Point at the printed Smarak marker",
                "Rebuild it layer by layer",
                "Lock it, then tap any part to learn its story",
            };
            for (var i = 0; i < stepTexts.Length; i++)
            {
                var rowRt = NewRect($"Step {i + 1}", steps);
                Fixed(rowRt.gameObject, 72);
                var badge = NewRect("Badge", rowRt);
                Anchor(badge, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, 0.5f), Vector2.zero, new Vector2(60, 60));
                var badgeImg = badge.gameObject.AddComponent<Image>();
                badgeImg.sprite = s_Circle; badgeImg.color = k_Accent; badgeImg.raycastTarget = false;
                var num = Text("Number", badge, (i + 1).ToString(), 30, k_OnAccent);
                num.fontStyle = FontStyles.Bold;
                Stretch(num.rectTransform, Vector2.zero, Vector2.one);
                var label = Text("Label", rowRt, stepTexts[i], k_BodyFont, Color.white);
                label.alignment = TextAlignmentOptions.MidlineLeft;
                Stretch(label.rectTransform, Vector2.zero, Vector2.one);
                label.rectTransform.offsetMin = new Vector2(84, 0);
            }

            // Bottom: disclaimer, then the primary button above it.
            var disclaimer = Text("Home Disclaimer", main, k_Disclaimer, 22, new Color(1, 1, 1, 0.6f));
            disclaimer.fontStyle = FontStyles.Italic;
            Anchor(disclaimer.rectTransform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 4), new Vector2(-2 * k_Margin, 32));
            var hint = Text("Home Hint", main, "Keep the Smarak marker handy", k_LabelFont, new Color(1, 1, 1, 0.7f));
            Anchor(hint.rectTransform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 300), new Vector2(-2 * k_Margin, 40));
            explore = Button("Explore Button", main, res, "Explore in AR", true, out var exploreLabel);
            exploreLabel.fontSizeMax = 36; exploreLabel.fontSize = 36;
            Anchor((RectTransform)explore.transform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 48), new Vector2(-2 * k_Margin, 112));
            plan = Button("Plan Button", main, res, "Plan My Visit", false, out var planLabel);
            planLabel.fontSizeMax = 34; planLabel.fontSize = 34;
            Anchor((RectTransform)plan.transform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 172), new Vector2(-2 * k_Margin, 112));
            return group;
        }

        static float RoundedRect(float x, float y, float size, float r)
        {
            var cx = Mathf.Clamp(x, r, size - r); var cy = Mathf.Clamp(y, r, size - r);
            return (x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r ? 1f : 0f;
        }

        static bool Circle(float x, float y, float cx, float cy, float r) => (x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r;

        /// <summary>Downward chevron (expanded = "tap to hide"); the HUD flips it when collapsed.</summary>
        static float Chevron(float x, float y)
        {
            // Two strokes from (10,42) to (32,20) and (32,20) to (54,42), 7 px thick. Texture y is up.
            return SegDist(x, y, 10, 42, 32, 20) <= 3.5f || SegDist(x, y, 32, 20, 54, 42) <= 3.5f ? 1f : 0f;
        }

        static float SegDist(float px, float py, float ax, float ay, float bx, float by)
        {
            var abx = bx - ax; var aby = by - ay;
            var t = Mathf.Clamp01(((px - ax) * abx + (py - ay) * aby) / (abx * abx + aby * aby));
            var dx = px - (ax + t * abx); var dy = py - (ay + t * aby);
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        static Sprite MakeSprite(string name, int size, int border, System.Func<float, float, float> coverage,
                                 System.Func<float, float, Color> colour = null)
        {
            var path = $"{k_SpriteDir}/{name}.png";
            System.IO.Directory.CreateDirectory(k_SpriteDir);
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            const int ss = 4;
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var a = 0f;
                    for (var sy = 0; sy < ss; sy++)
                        for (var sx = 0; sx < ss; sx++)
                            a += coverage(x + (sx + 0.5f) / ss, y + (sy + 0.5f) / ss);
                    var c = colour != null ? colour(x + 0.5f, y + 0.5f) : Color.white;
                    tex.SetPixel(x, y, new Color(c.r, c.g, c.b, a / (ss * ss)));
                }
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.spritePixelsPerUnit = 100;
            importer.spriteBorder = new Vector4(border, border, border, border);
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect; // required for clean 9-slicing
            importer.SetTextureSettings(settings);
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        /// <summary>The HUD is tuned for portrait only: fixed portrait, autorotation off.</summary>
        static void LockPortrait(System.Text.StringBuilder log)
        {
            log.Append($"orientation: default {PlayerSettings.defaultInterfaceOrientation}, autorotate P/PUD/LR/LL " +
                       $"{PlayerSettings.allowedAutorotateToPortrait}/{PlayerSettings.allowedAutorotateToPortraitUpsideDown}/" +
                       $"{PlayerSettings.allowedAutorotateToLandscapeRight}/{PlayerSettings.allowedAutorotateToLandscapeLeft} -> ");
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeRight = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = false;
            AssetDatabase.SaveAssets();
            log.Append("Portrait, all autorotate off\n");
        }

        static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        /// <summary>Card / sheet: zinc fill with a 1 px border ("Border" child, outside any layout).</summary>
        static RectTransform Panel(string name, Transform parent) => Panel(name, parent, k_Panel, 1f);

        static RectTransform Panel(string name, Transform parent, Color fill, float corner)
        {
            var rt = NewRect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = s_Rounded; img.type = Image.Type.Sliced; img.color = fill;
            img.pixelsPerUnitMultiplier = corner; // 1 = 32-unit corners (~16 pt)
            Border(rt, k_Border, corner);
            return rt;
        }

        static Image Border(RectTransform parent, Color colour, float corner)
        {
            var b = NewRect("Border", parent);
            Stretch(b, Vector2.zero, Vector2.one);
            b.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var img = b.gameObject.AddComponent<Image>();
            img.sprite = s_Ring; img.type = Image.Type.Sliced; img.pixelsPerUnitMultiplier = corner;
            img.color = colour; img.raycastTarget = false;
            return img;
        }

        /// <summary>
        /// Soft amber halo behind an anchored (not laid-out) primary button: a sibling just before it with the same
        /// rect, grown by 36 units, so it draws underneath. Call after the button is positioned.
        /// </summary>
        static void Glow(Transform button, float alpha = 0.3f)
        {
            var brt = (RectTransform)button;
            var g = NewRect(button.name + " Glow", button.parent);
            g.SetSiblingIndex(button.GetSiblingIndex());
            g.anchorMin = brt.anchorMin; g.anchorMax = brt.anchorMax; g.pivot = brt.pivot;
            g.anchoredPosition = brt.anchoredPosition; g.sizeDelta = brt.sizeDelta + new Vector2(72f, 72f);
            g.anchoredPosition += (brt.pivot - new Vector2(0.5f, 0.5f)) * 72f; // grow evenly around the button
            var img = g.gameObject.AddComponent<Image>();
            img.sprite = s_Glow; img.type = Image.Type.Sliced; img.pixelsPerUnitMultiplier = 1f;
            img.color = new Color(k_Accent.r, k_Accent.g, k_Accent.b, alpha); img.raycastTarget = false;
        }

        /// <summary>Small rounded label pill (eyebrows, tags): outlined in <paramref name="colour"/>, text in it too.</summary>
        static RectTransform Pill(string name, Transform parent, string label, Color colour, float fontSize, out TMP_Text text)
        {
            var rt = NewRect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = s_Outlined; img.type = Image.Type.Sliced; img.pixelsPerUnitMultiplier = 0.9f;
            img.color = new Color(colour.r, colour.g, colour.b, 0.55f); img.raycastTarget = false;
            text = Text(name + " Text", rt, label, fontSize, colour);
            text.fontWeight = FontWeight.Bold; text.characterSpacing = 10;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            Stretch(text.rectTransform, Vector2.zero, Vector2.one);
            return rt;
        }

        /// <summary>One Material Symbols glyph (see <see cref="Ic"/>).</summary>
        static TMP_Text Icon(string name, Transform parent, string glyph, float size, Color colour)
        {
            var t = Text(name, parent, glyph, size, colour);
            t.font = s_Icons;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            return t;
        }

        static TMP_Text Text(string name, Transform parent, string value, float size, Color colour)
        {
            var rt = NewRect(name, parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (s_Font != null) t.font = s_Font;
            t.text = value; t.fontSize = size; t.color = colour;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.raycastTarget = false;
            return t;
        }

        /// <summary>
        /// Pill button. Primary: amber gradient, dark text. Secondary: outlined zinc (rim + faint fill), white text.
        /// Chip groups recolour <c>image.color</c> at runtime, which tints the outlined sprite.
        /// </summary>
        static Button Button(string name, Transform parent, TMP_DefaultControls.Resources res, string label, bool primary, out TMP_Text text)
        {
            var go = TMP_DefaultControls.CreateButton(res);
            go.name = name;
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = primary ? s_Gradient : s_Outlined; img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 0.67f; // 48-unit corners: a full pill at the 96-unit button height
            img.color = primary ? Color.white : k_Secondary;
            var button = go.GetComponent<Button>();
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = Color.white; // touch screens: no hover state
            colors.selectedColor = Color.white;    // or the last tapped button stays tinted
            colors.pressedColor = new Color(0.75f, 0.75f, 0.75f);
            button.colors = colors;
            text = go.GetComponentInChildren<TMP_Text>();
            if (s_Font != null) text.font = s_Font;
            text.text = label; text.fontSize = k_ButtonFont; text.fontStyle = FontStyles.Normal;
            text.fontWeight = FontWeight.SemiBold;
            text.color = primary ? k_OnAccent : k_Text;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.enableAutoSizing = true; text.fontSizeMin = 22; text.fontSizeMax = k_ButtonFont;
            return button;
        }

        static void Stretch(RectTransform rt, Vector2 min, Vector2 max, float inset = 0)
        {
            rt.anchorMin = min; rt.anchorMax = max;
            rt.offsetMin = new Vector2(inset, inset); rt.offsetMax = new Vector2(-inset, -inset);
        }

        static void Anchor(RectTransform rt, Vector2 min, Vector2 max, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = min; rt.anchorMax = max; rt.pivot = pivot;
            rt.anchoredPosition = pos; rt.sizeDelta = size;
        }
    }
}
