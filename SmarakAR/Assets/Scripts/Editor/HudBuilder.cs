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
    public static class HudBuilder
    {
        const string k_ScenePath = "Assets/Scenes/SampleScene.unity";
        const string k_HudName = "Smarak HUD";
        const string k_ContentPath = "Assets/Guide/GuideContent.json";
        const string k_PrefabPath = "Assets/Prefabs/Monument.prefab";
        // The canvas is ~581.7 units wide in portrait; panels are inset 16 each side, card text 16 more.
        // The fit check uses a narrower width (540) as a safety margin.
        const float k_DesignWidth = 540f;
        const float k_CardBodyFont = 18f;
        const float k_CardBodyHeight = 106f;
        const string k_Disclaimer = "Interpretation, not a survey-accurate model";

        static readonly Color k_Panel = new Color(0f, 0f, 0f, 0.55f);
        static readonly Color k_Button = new Color(1f, 1f, 1f, 0.92f);
        static readonly Color k_ButtonText = new Color(0.12f, 0.12f, 0.12f);
        static readonly Color k_Accent = new Color(0.93f, 0.80f, 0.55f); // sandstone gold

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

            var old = canvas.Find(k_HudName);
            if (old != null) Object.DestroyImmediate(old.gameObject);

            var tmpRes = new TMP_DefaultControls.Resources
            {
                standard = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd"),
                background = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Background.psd"),
            };
            var uiRes = new DefaultControls.Resources
            {
                standard = tmpRes.standard,
                background = tmpRes.background,
                knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd"),
            };

            // Root: full screen, fitted to the safe area, drawn above the template UI.
            var hud = NewRect(k_HudName, canvas);
            Stretch(hud, Vector2.zero, Vector2.one);
            hud.gameObject.AddComponent<SafeAreaFitter>();
            hud.SetAsLastSibling();

            // Top: instruction banner.
            var banner = Panel("Instruction Panel", hud, tmpRes.standard);
            Anchor(banner, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -12), new Vector2(-32, 64));
            var instruction = Text("Instruction", banner, "Move your phone slowly over a table", 20, Color.white);
            Stretch(instruction.rectTransform, Vector2.zero, Vector2.one, 12);

            // Bottom: disclaimer, always visible.
            var disclaimer = Text("Disclaimer", hud, k_Disclaimer, 12, new Color(1, 1, 1, 0.75f));
            Anchor(disclaimer.rectTransform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 8), new Vector2(-32, 22));
            disclaimer.fontStyle = FontStyles.Italic;

            // Bottom: controls, shown once the monument is placed.
            var controls = Panel("Controls Panel", hud, tmpRes.standard);
            Anchor(controls, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 36), new Vector2(-32, 186));

            var slider = LabelledSlider(controls, uiRes, "Reconstruction", -6, 1f, 1f);
            var shadowSlider = LabelledSlider(controls, uiRes, "Shadows", -64, 0.6f, 1f);

            // Three buttons in one row: 551 wide panel, 12 padding, 8 spacing -> ~170 each, 48 tall.
            var row = NewRect("Button Row", controls);
            Anchor(row, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 10), new Vector2(-24, 48));
            var rowLayout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            rowLayout.spacing = 8;
            rowLayout.childControlWidth = rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = rowLayout.childForceExpandHeight = true;
            var reset = Button("Reset Button", row, tmpRes, "Reset", out _);
            var planesBtn = Button("Planes Button", row, tmpRes, "Hide planes", out var planesLabel);
            var lockBtn = Button("Lock Button", row, tmpRes, "Lock", out var lockLabel);
            foreach (var b in new[] { reset, planesBtn, lockBtn })
            {
                var le = b.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 48; le.preferredHeight = 48; le.minWidth = 100;
            }

            controls.gameObject.SetActive(false);

            // Bottom: guide card, replaces the controls panel while a part is open.
            var card = Panel("Guide Card", hud, tmpRes.standard);
            Anchor(card, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 36), new Vector2(-32, 274));
            var cardTitle = Text("Card Title", card, "Title", 24, k_Accent);
            cardTitle.fontStyle = FontStyles.Bold;
            Anchor(cardTitle.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -10), new Vector2(-32, 32));
            var cardBody = Text("Card Body", card, "Fact", k_CardBodyFont, Color.white);
            cardBody.alignment = TextAlignmentOptions.TopLeft;
            cardBody.overflowMode = TextOverflowModes.Overflow;
            Anchor(cardBody.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -48), new Vector2(-32, k_CardBodyHeight));

            var nav = NewRect("Card Nav Row", card);
            Anchor(nav, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -160), new Vector2(-24, 48));
            var navLayout = nav.gameObject.AddComponent<HorizontalLayoutGroup>();
            navLayout.spacing = 8;
            navLayout.childControlWidth = navLayout.childControlHeight = true;
            navLayout.childForceExpandWidth = navLayout.childForceExpandHeight = true;
            var backBtn = Button("Card Back Button", nav, tmpRes, "Back", out _);
            var pageText = Text("Card Page", nav, "1 / 1", 18, Color.white);
            var nextBtn = Button("Card Next Button", nav, tmpRes, "Next", out _);
            // Order: Back | page | Next.
            pageText.transform.SetSiblingIndex(1);
            var pageLe = pageText.gameObject.AddComponent<LayoutElement>();
            pageLe.minWidth = 90; pageLe.preferredWidth = 90; pageLe.flexibleWidth = 0;
            foreach (var b in new[] { backBtn, nextBtn })
            {
                var le = b.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 48; le.preferredHeight = 48;
            }
            var closeBtn = Button("Card Close Button", card, tmpRes, "Close", out _);
            Anchor((RectTransform)closeBtn.transform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 10), new Vector2(-24, 48));
            card.gameObject.SetActive(false);

            // Card text fit: the longest fact must fit the body box at the design width.
            var bodyWidth = k_DesignWidth - 32f - 32f;
            var preferred = cardBody.GetPreferredValues(longest, bodyWidth, 0f);
            log.Append($"card body: {k_CardBodyFont}pt, width {bodyWidth}, longest fact {longest.Length} chars -> preferred height {preferred.y:0.0} of {k_CardBodyHeight}\n");
            var ok = true;
            if (preferred.y <= 0f || preferred.y > k_CardBodyHeight)
            { log.Append($"FAIL: longest fact needs {preferred.y:0.0} units, body box is {k_CardBodyHeight}\n"); ok = false; }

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
            so.ApplyModifiedPropertiesWithoutUndo();

            // Every reference must be set, on both components.
            foreach (var target in new[] { so, guideSo })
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

        /// <summary>A label plus slider stacked inside the controls panel; <paramref name="top"/> is the label's offset from the panel top.</summary>
        static Slider LabelledSlider(Transform parent, DefaultControls.Resources uiRes, string label, float top, float value, float max)
        {
            var text = Text(label + " Label", parent, label, 16, k_Accent);
            text.alignment = TextAlignmentOptions.Left;
            Anchor(text.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, top), new Vector2(-32, 20));

            var go = DefaultControls.CreateSlider(uiRes);
            go.name = label + " Slider";
            go.layer = parent.gameObject.layer;
            var slider = go.GetComponent<Slider>();
            go.transform.SetParent(parent, false);
            Anchor((RectTransform)go.transform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, top - 22), new Vector2(-48, 30));
            slider.minValue = 0; slider.maxValue = max; slider.value = value;
            slider.fillRect.GetComponent<Image>().color = k_Accent;
            ((RectTransform)slider.handleRect).sizeDelta = new Vector2(30, 0); // bigger touch target
            return slider;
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

        static RectTransform Panel(string name, Transform parent, Sprite sprite)
        {
            var rt = NewRect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite; img.type = Image.Type.Sliced; img.color = k_Panel;
            return rt;
        }

        static TMP_Text Text(string name, Transform parent, string value, float size, Color colour)
        {
            var rt = NewRect(name, parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            t.text = value; t.fontSize = size; t.color = colour;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.raycastTarget = false;
            return t;
        }

        static Button Button(string name, Transform parent, TMP_DefaultControls.Resources res, string label, out TMP_Text text)
        {
            var go = TMP_DefaultControls.CreateButton(res);
            go.name = name;
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = k_Button;
            text = go.GetComponentInChildren<TMP_Text>();
            text.text = label; text.fontSize = 18; text.color = k_ButtonText;
            return go.GetComponent<Button>();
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
