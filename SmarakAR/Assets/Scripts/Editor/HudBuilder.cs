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
            Anchor(controls, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 36), new Vector2(-32, 132));

            var sliderLabel = Text("Slider Label", controls, "Reconstruction", 16, k_Accent);
            sliderLabel.alignment = TextAlignmentOptions.Left;
            Anchor(sliderLabel.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -8), new Vector2(-32, 22));

            var sliderGo = DefaultControls.CreateSlider(uiRes);
            sliderGo.name = "Reconstruction Slider";
            var slider = sliderGo.GetComponent<Slider>();
            sliderGo.transform.SetParent(controls, false);
            Anchor((RectTransform)sliderGo.transform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -38), new Vector2(-48, 30));
            slider.minValue = 0; slider.maxValue = 1; slider.value = 1;
            slider.fillRect.GetComponent<Image>().color = k_Accent;
            var handle = (RectTransform)slider.handleRect;
            handle.sizeDelta = new Vector2(30, 0); // bigger touch target

            var reset = Button("Reset Button", controls, tmpRes, "Reset", out _);
            Anchor((RectTransform)reset.transform, new Vector2(0, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 12), new Vector2(-24, 44));
            var planesBtn = Button("Planes Button", controls, tmpRes, "Hide planes", out var planesLabel);
            Anchor((RectTransform)planesBtn.transform, new Vector2(0.5f, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 12), new Vector2(-24, 44));

            controls.gameObject.SetActive(false);

            // Wire the HUD script.
            var hudScript = hud.gameObject.AddComponent<SmarakHUD>();
            var so = new SerializedObject(hudScript);
            so.FindProperty("m_Instruction").objectReferenceValue = instruction;
            so.FindProperty("m_Slider").objectReferenceValue = slider;
            so.FindProperty("m_ResetButton").objectReferenceValue = reset;
            so.FindProperty("m_PlanesButton").objectReferenceValue = planesBtn;
            so.FindProperty("m_PlanesLabel").objectReferenceValue = planesLabel;
            so.FindProperty("m_ControlsPanel").objectReferenceValue = controls.gameObject;
            so.FindProperty("m_PlaneManager").objectReferenceValue = planes;
            so.FindProperty("m_SpawnTrigger").objectReferenceValue = trigger;
            so.FindProperty("m_MenuManager").objectReferenceValue = menu;
            so.ApplyModifiedPropertiesWithoutUndo();

            // Every reference must be set.
            var it = so.GetIterator();
            var ok = true;
            for (var enter = true; it.NextVisible(enter); enter = false)
                if (it.propertyType == SerializedPropertyType.ObjectReference && it.name != "m_Script" && it.objectReferenceValue == null)
                { log.Append($"FAIL: {it.name} unset\n"); ok = false; }
            if (!ok) { report = log.Append("Scene NOT saved.").ToString(); return false; }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            report = log.Append("built Smarak HUD under '").Append(canvas.name).Append("', scene saved. OK").ToString();
            return true;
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
