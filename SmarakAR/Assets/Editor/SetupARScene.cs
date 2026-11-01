using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Management;
using Unity.XR.CoreUtils;
using UnityEngine.InputSystem.XR;
using TMPro;

namespace Smarak.Editor
{
    public static class SetupARScene
    {
        [MenuItem("Smarak/Setup Complete AR Project")]
        public static void SetupCompleteProject()
        {
            Debug.Log("[Smarak] Starting complete AR setup...");
            ConfigureXRSettings();
            GameObject monumentPrefab = CreateMonumentPrefab();
            GameObject indicatorPrefab = CreateIndicatorPrefab();
            CreateARScene(monumentPrefab, indicatorPrefab);
            Debug.Log("[Smarak] Complete AR setup finished successfully!");
        }

        private static void ConfigureXRSettings()
        {
            Debug.Log("[Smarak] Configuring XR General Settings...");
            XRGeneralSettingsPerBuildTarget buildTargetSettings = null;
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out buildTargetSettings) || buildTargetSettings == null)
            {
                string[] guids = AssetDatabase.FindAssets("t:XRGeneralSettingsPerBuildTarget");
                if (guids.Length > 0)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[0]);
                    buildTargetSettings = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(path);
                }
            }

            if (buildTargetSettings == null)
            {
                buildTargetSettings = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                if (!Directory.Exists("Assets/XR")) Directory.CreateDirectory("Assets/XR");
                AssetDatabase.CreateAsset(buildTargetSettings, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, buildTargetSettings, true);
            }

            // Android
            ConfigureTarget(buildTargetSettings, BuildTargetGroup.Android, "UnityEngine.XR.ARCore.ARCoreLoader");

            // iOS
            ConfigureTarget(buildTargetSettings, BuildTargetGroup.iOS, "UnityEngine.XR.ARKit.ARKitLoader");

            // Standalone (Editor Simulation)
            ConfigureTarget(buildTargetSettings, BuildTargetGroup.Standalone, "UnityEngine.XR.Simulation.SimulationLoader");

            EditorUtility.SetDirty(buildTargetSettings);
            AssetDatabase.SaveAssets();
        }

        private static void ConfigureTarget(XRGeneralSettingsPerBuildTarget buildTargetSettings, BuildTargetGroup group, string loaderType)
        {
            XRGeneralSettings settings = buildTargetSettings.SettingsForBuildTarget(group);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<XRGeneralSettings>();
                buildTargetSettings.SetSettingsForBuildTarget(group, settings);
            }

            if (settings.AssignedSettings == null)
            {
                var mgr = ScriptableObject.CreateInstance<XRManagerSettings>();
                settings.AssignedSettings = mgr;
            }

            XRPackageMetadataStore.AssignLoader(settings.AssignedSettings, loaderType, group);
            settings.InitManagerOnStart = true;
        }

        private static GameObject CreateMonumentPrefab()
        {
            Debug.Log("[Smarak] Creating Taj Mahal Monument Prefab...");
            string prefabDir = "Assets/Prefabs";
            if (!Directory.Exists(prefabDir)) Directory.CreateDirectory(prefabDir);

            string objPath = "Assets/Models/Taj/Tajmahal_model.obj";
            GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(objPath);

            if (modelAsset == null)
            {
                Debug.LogError($"[Smarak] Model asset not found at {objPath}!");
                return null;
            }

            GameObject instance = Object.Instantiate(modelAsset);
            instance.name = "TajMahalMonument";

            // Add layer controller for reconstruction toggling
            var layerCtrl = instance.AddComponent<Smarak.AR.MonumentLayerController>();
            layerCtrl.AutoCategorizeChildObjects();

            string prefabPath = $"{prefabDir}/TajMahalMonument.prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
            Object.DestroyImmediate(instance);

            AssetDatabase.SaveAssets();
            Debug.Log($"[Smarak] Saved monument prefab to {prefabPath}");
            return prefab;
        }

        private static GameObject CreateIndicatorPrefab()
        {
            string prefabDir = "Assets/Prefabs";
            if (!Directory.Exists(prefabDir)) Directory.CreateDirectory(prefabDir);

            GameObject indicator = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            indicator.name = "PlacementIndicator";
            indicator.transform.localScale = new Vector3(0.3f, 0.005f, 0.3f);

            var collider = indicator.GetComponent<Collider>();
            if (collider != null) Object.DestroyImmediate(collider);

            // Create a semi-transparent material
            Material mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            mat.color = new Color(0.2f, 0.8f, 1f, 0.6f);
            mat.SetFloat("_Surface", 1); // Transparent
            string matPath = $"{prefabDir}/IndicatorMaterial.mat";
            AssetDatabase.CreateAsset(mat, matPath);

            indicator.GetComponent<MeshRenderer>().sharedMaterial = mat;

            string prefabPath = $"{prefabDir}/PlacementIndicator.prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(indicator, prefabPath);
            Object.DestroyImmediate(indicator);

            AssetDatabase.SaveAssets();
            return prefab;
        }

        private static void CreateARScene(GameObject monumentPrefab, GameObject indicatorPrefab)
        {
            Debug.Log("[Smarak] Creating AR Monument Scene...");
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 1. Directional Light (Sun)
            GameObject lightObj = new GameObject("Directional Light");
            Light sun = lightObj.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = Color.white;
            sun.intensity = 1.2f;
            lightObj.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // 2. AR Session
            GameObject sessionObj = new GameObject("AR Session");
            sessionObj.AddComponent<ARSession>();
            sessionObj.AddComponent<ARInputManager>();

            // 3. XR Origin (AR Rig)
            GameObject xrOriginObj = new GameObject("XR Origin");
            XROrigin xrOrigin = xrOriginObj.AddComponent<XROrigin>();

            GameObject cameraOffset = new GameObject("Camera Offset");
            cameraOffset.transform.SetParent(xrOriginObj.transform);
            xrOrigin.CameraFloorOffsetObject = cameraOffset;

            GameObject mainCamera = new GameObject("Main Camera");
            mainCamera.transform.SetParent(cameraOffset.transform);
            mainCamera.tag = "MainCamera";

            Camera cam = mainCamera.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 100f;

            mainCamera.AddComponent<UniversalAdditionalCameraData>();
            mainCamera.AddComponent<ARCameraManager>();
            mainCamera.AddComponent<ARCameraBackground>();
            mainCamera.AddComponent<TrackedPoseDriver>();
            xrOrigin.Camera = cam;

            // 4. AR Managers on XR Origin
            ARPlaneManager planeManager = xrOriginObj.AddComponent<ARPlaneManager>();
            planeManager.requestedDetectionMode = PlaneDetectionMode.Horizontal;

            ARRaycastManager raycastManager = xrOriginObj.AddComponent<ARRaycastManager>();

            var placementManager = xrOriginObj.AddComponent<Smarak.AR.ARPlacementManager>();

            // Set serialized fields via SerializedObject
            SerializedObject placementSO = new SerializedObject(placementManager);
            if (monumentPrefab != null)
            {
                placementSO.FindProperty("monumentPrefab").objectReferenceValue = monumentPrefab;
            }

            // Spawn indicator in scene
            GameObject indicatorInstance = null;
            if (indicatorPrefab != null)
            {
                indicatorInstance = (GameObject)PrefabUtility.InstantiatePrefab(indicatorPrefab);
                indicatorInstance.name = "PlacementIndicator";
                indicatorInstance.SetActive(false);
                placementSO.FindProperty("placementIndicator").objectReferenceValue = indicatorInstance;
            }
            placementSO.ApplyModifiedProperties();

            // 5. UI Canvas
            CreateUI(placementManager);

            // Save Scene
            string sceneDir = "Assets/Scenes";
            if (!Directory.Exists(sceneDir)) Directory.CreateDirectory(sceneDir);

            string scenePath = $"{sceneDir}/ARMonumentScene.unity";
            EditorSceneManager.SaveScene(scene, scenePath);

            // Add to Build Settings
            EditorBuildSettingsScene[] scenes = new EditorBuildSettingsScene[]
            {
                new EditorBuildSettingsScene(scenePath, true)
            };
            EditorBuildSettings.scenes = scenes;

            Debug.Log($"[Smarak] Scene saved to {scenePath} and configured in Build Settings!");
        }

        private static void CreateUI(Smarak.AR.ARPlacementManager placementManager)
        {
            GameObject canvasObj = new GameObject("AR Canvas");
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            canvasObj.AddComponent<GraphicRaycaster>();

            // Event System
            GameObject eventSystem = new GameObject("EventSystem");
            eventSystem.AddComponent<UnityEngine.EventSystems.EventSystem>();
            eventSystem.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();

            // Instruction Banner at Top
            GameObject bannerObj = new GameObject("InstructionBanner");
            bannerObj.transform.SetParent(canvasObj.transform, false);
            RectTransform bannerRect = bannerObj.AddComponent<RectTransform>();
            bannerRect.anchorMin = new Vector2(0.05f, 0.90f);
            bannerRect.anchorMax = new Vector2(0.95f, 0.98f);
            bannerRect.offsetMin = Vector2.zero;
            bannerRect.offsetMax = Vector2.zero;

            Image bannerBg = bannerObj.AddComponent<Image>();
            bannerBg.color = new Color(0, 0, 0, 0.65f);

            GameObject textObj = new GameObject("Text");
            textObj.transform.SetParent(bannerObj.transform, false);
            RectTransform textRect = textObj.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(10, 5);
            textRect.offsetMax = new Vector2(-10, -5);

            TextMeshProUGUI tmpText = textObj.AddComponent<TextMeshProUGUI>();
            tmpText.text = "Scan surfaces with camera, then tap to place Taj Mahal.";
            tmpText.fontSize = 32;
            tmpText.alignment = TextAlignmentOptions.Center;
            tmpText.color = Color.white;

            // Controls Panel at Bottom
            GameObject controlsPanel = new GameObject("ControlsPanel");
            controlsPanel.transform.SetParent(canvasObj.transform, false);
            RectTransform panelRect = controlsPanel.AddComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0.05f, 0.05f);
            panelRect.anchorMax = new Vector2(0.95f, 0.28f);
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;

            Image panelBg = controlsPanel.AddComponent<Image>();
            panelBg.color = new Color(0, 0, 0, 0.70f);

            // Add UI Controller script
            var uiCtrl = canvasObj.AddComponent<Smarak.AR.ARUIController>();
            SerializedObject uiSO = new SerializedObject(uiCtrl);
            uiSO.FindProperty("placementManager").objectReferenceValue = placementManager;
            uiSO.FindProperty("instructionText").objectReferenceValue = tmpText;
            uiSO.FindProperty("controlsPanel").objectReferenceValue = controlsPanel;
            uiSO.ApplyModifiedProperties();
        }
    }
}
