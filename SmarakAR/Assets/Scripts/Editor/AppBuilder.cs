using Smarak.AR;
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
    /// Builds and wires the app in the scene: the "Smarak HUD" host (SmarakHUD + GuideController), AppFlow, VisitPlanner,
    /// the sky tint + TimeOfDay, and (through <see cref="UiToolkitBuilder"/>) the "Smarak UI" UIDocument that draws every
    /// screen. Checks the guide content and planner data first; any failure leaves the scene unsaved. Turns off the
    /// template's greeting / coaching flow. Re-runnable: old objects (the pre-migration uGUI HUD and Home included) are replaced.
    ///
    /// Editor:    Smarak > Build App
    /// Batchmode: -executeMethod Smarak.Editor.AppBuilder.BuildBatch
    /// </summary>
    public static partial class AppBuilder
    {
        const string k_ScenePath = "Assets/Scenes/SampleScene.unity";
        const string k_HudName = "Smarak HUD";
        const string k_HomeName = "Smarak Home"; // VisitPlanner's host (a uGUI backdrop under the canvas before Phase 7)
        const string k_AppName = "Smarak App";
        const string k_TintName = "Smarak Sky Tint";
        const string k_ContentPath = "Assets/Guide/GuideContent.json";
        const string k_PrefabPath = "Assets/Prefabs/Monument.prefab";
        const int k_MaxQuestionChars = 20; // two chips share the card's row
        /// <summary>A long (50-word) Gemini answer, the most the prompt allows. UiRenderCheck sizes the card body against it.</summary>
        internal const string k_SampleAnswer = "The minarets tilt very slightly outward, a detail most visitors never notice. From the garden below they look perfectly upright, and if an earthquake ever toppled one, it would fall away from the tomb instead of onto it. The builders protected the mausoleum while keeping the whole composition beautifully balanced.";

        [MenuItem("Smarak/Build App")]
        public static void BuildMenu()
        {
            var ok = Build(out var report);
            Debug.Log(report);
            EditorUtility.DisplayDialog("App builder", ok ? "Done. See Console." : "FAILED. See Console.", "OK");
        }

        public static void BuildBatch()
        {
            var ok = Build(out var report);
            Debug.Log(report);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Build(out string report)
        {
            var log = new System.Text.StringBuilder("[App] ");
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

            // Old objects: under the template canvas (before migration Phase 7) or at the scene root (since).
            foreach (var n in new[] { k_HudName, k_HomeName, k_AppName, k_TintName })
            {
                var old = canvas.Find(n);
                if (old != null) { Object.DestroyImmediate(old.gameObject); log.Append($"scene: removed old '{n}' under the canvas\n"); }
            }
            foreach (var r in scene.GetRootGameObjects())
                if (r.name == k_HudName || r.name == k_HomeName || r.name == k_AppName || r.name == k_TintName) Object.DestroyImmediate(r);

            // Every screen is UI Toolkit (Root.uxml). "Smarak HUD" is a plain object that only hosts SmarakHUD +
            // GuideController, so AppFlow can switch both off on Home; UiRenderCheck checks the card's size against every
            // fact and answer.
            var hud = new GameObject(k_HudName);
            var ok = true;

            // Guide controller on the HUD root (its UIDocument is wired after UiToolkitBuilder.BuildUi below).
            var guide = hud.gameObject.AddComponent<GuideController>();
            var guideSo = new SerializedObject(guide);
            guideSo.FindProperty("m_Content").objectReferenceValue = contentAsset;
            guideSo.ApplyModifiedPropertiesWithoutUndo();

            // Wire the HUD script.
            var hudScript = hud.gameObject.AddComponent<SmarakHUD>();
            var so = new SerializedObject(hudScript);
            so.FindProperty("m_Guide").objectReferenceValue = guide;
            var estimator = Object.FindAnyObjectByType<LightEstimator>(FindObjectsInactive.Include);
            so.FindProperty("m_Sun").objectReferenceValue = estimator != null ? estimator.GetComponent<Light>() : null;
            so.FindProperty("m_MarkerPlacer").objectReferenceValue = placer;
            so.FindProperty("m_PlaneManager").objectReferenceValue = planes;
            so.FindProperty("m_SpawnTrigger").objectReferenceValue = trigger;
            so.FindProperty("m_MenuManager").objectReferenceValue = menu;
            so.ApplyModifiedPropertiesWithoutUndo();

            // AppFlow switches "Smarak Home" (VisitPlanner) off in AR, which unbinds and hides the planner's screens.
            var homeViews = new GameObject(k_HomeName);
            var app = new GameObject(k_AppName);
            var flow = app.AddComponent<AppFlow>();
            var appSo = new SerializedObject(flow);
            appSo.FindProperty("m_HomeViews").objectReferenceValue = homeViews;
            appSo.FindProperty("m_Hud").objectReferenceValue = hud.gameObject;
            appSo.FindProperty("m_HudScript").objectReferenceValue = hudScript;
            appSo.FindProperty("m_Guide").objectReferenceValue = guide;
            appSo.FindProperty("m_GuideContent").objectReferenceValue = contentAsset;
            appSo.FindProperty("m_MarkerPlacer").objectReferenceValue = placer;
            appSo.FindProperty("m_SpawnTrigger").objectReferenceValue = trigger;
            appSo.ApplyModifiedPropertiesWithoutUndo();
            if (!BuildPlanner(homeViews, flow, log, out var plannerSo))
            {
                report = log.Append("Scene NOT saved.").ToString();
                return false;
            }
            // UI Toolkit: theme + the "Smarak UI" UIDocument (Home, HUD, guide card, planner form, route, tips).
            var homeScreen = UiToolkitBuilder.BuildUi(scene, flow, (VisitPlanner)plannerSo.targetObject, log);
            if (homeScreen == null)
            {
                report = log.Append("Scene NOT saved.").ToString();
                return false;
            }
            var homeScreenSo = new SerializedObject(homeScreen);
            so.FindProperty("m_Ui").objectReferenceValue = homeScreen.GetComponent<UnityEngine.UIElements.UIDocument>();
            guideSo.FindProperty("m_Ui").objectReferenceValue = homeScreen.GetComponent<UnityEngine.UIElements.UIDocument>();
            guideSo.ApplyModifiedPropertiesWithoutUndo();
            plannerSo.FindProperty("m_Ui").objectReferenceValue = homeScreen.GetComponent<UnityEngine.UIElements.UIDocument>();
            plannerSo.ApplyModifiedPropertiesWithoutUndo();
            so.FindProperty("m_Flow").objectReferenceValue = flow;

            // Time of day: TimeOfDay on the sun, and a sky tint that darkens/warms only the camera feed. The tint is its
            // own camera-space canvas far behind anything placed (15 m, far clip is 20 m), so the Taj and its shadow
            // draw over it, the Taj keeps its own preset lighting, and the HUD (overlay canvas) stays untinted.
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
            var tint = new GameObject("Tint", typeof(RectTransform));
            tint.layer = tintRoot.layer;
            tint.transform.SetParent(tintRoot.transform, false);
            Stretch((RectTransform)tint.transform);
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
            todSo.ApplyModifiedPropertiesWithoutUndo();
            so.FindProperty("m_TimeOfDay").objectReferenceValue = tod;
            so.ApplyModifiedPropertiesWithoutUndo();
            log.Append($"time of day: TimeOfDay on '{estimator.name}', chips in Hud.uxml (SmarakHUD)\n");
            log.Append("home screen + AppFlow built (app opens on Home)\n");

            // Every reference must be set, on all six components (array elements included).
            foreach (var target in new[] { so, guideSo, appSo, todSo, plannerSo, homeScreenSo })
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
            AssetDatabase.SaveAssets();
            if (!UiToolkitBuilder.CheckSaved(k_ScenePath, log)) { report = log.ToString(); return false; }
            report = log.Append("built Smarak HUD + App (UI Toolkit screens), scene saved. OK").ToString();
            return true;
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

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }
    }
}
