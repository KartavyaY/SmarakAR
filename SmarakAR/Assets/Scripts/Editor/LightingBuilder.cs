using Smarak.AR;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace Smarak.Editor
{
    /// <summary>
    /// Day 5 lighting setup: adds/updates LightEstimator on the scene's Directional Light, requests
    /// ambient light estimation on the ARCameraManager (scene override on the sample prefab instance),
    /// and makes the Monument's ShadowCatcher the only shadow owner by zeroing the template plane
    /// material's own shadow alpha. Re-runnable.
    ///
    /// Editor:    Smarak > Build Day 5 Lighting
    /// Batchmode: -executeMethod Smarak.Editor.LightingBuilder.BuildBatch
    /// </summary>
    public static class LightingBuilder
    {
        const string k_ScenePath = "Assets/Scenes/SampleScene.unity";
        const string k_PlaneMaterialPath = "Assets/MobileARTemplateAssets/Materials/ShadowReceiver.mat";
        const string k_PlanePrefabPath = "Assets/MobileARTemplateAssets/Prefabs/ARFeatheredOcclusionPlane.prefab";
        const string k_OcclusionMaterialName = "OcclusionMaterial";
        static readonly string[] k_ShadowAlphaNames = { "_ShadowAlpha", "_Shadow_Alpha" };
        const float k_SunElevation = 62f;
        const float k_SunYaw = 30f;
        // Neutral-warm Trilight ambient (gamma-space colours), tuned with ShadowRenderCheck.RunDarkWalls on a marble cube:
        // a wall turned from the sun reads ~0.60 of a sunlit wall in sRGB luminance (sky/equator/ground 0.62/0.50/0.36 grey).
        // Raise all three for a lighter shadow side (0.75/0.65/0.45 gives 0.71): faces turned away from the near-overhead sun must still
        // read as light marble, not charcoal. LightEstimator computes its base probe from these (a player has no baked
        // probe for this scene: there is no lighting data asset).
        static readonly Color k_AmbientSky = new Color(0.62f, 0.608f, 0.577f);
        static readonly Color k_AmbientEquator = new Color(0.50f, 0.49f, 0.465f);
        static readonly Color k_AmbientGround = new Color(0.36f, 0.353f, 0.335f);
        const LightEstimation k_Requested = LightEstimation.AmbientIntensity | LightEstimation.AmbientColor;

        [MenuItem("Smarak/Build Day 5 Lighting")]
        public static void BuildMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            var ok = Build(out var report);
            Debug.Log(report);
            EditorUtility.DisplayDialog("Lighting builder", ok ? "Done. See Console." : "FAILED. See Console.", "OK");
        }

        public static void BuildBatch()
        {
            var ok = Build(out var report);
            Debug.Log(report);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Build(out string report)
        {
            var log = new System.Text.StringBuilder("[Lighting] ");

            var scene = EditorSceneManager.OpenScene(k_ScenePath, OpenSceneMode.Single);

            // 1. Directional Light + LightEstimator.
            Light directional = null;
            var count = 0;
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (l.type == LightType.Directional) { directional = l; count++; }
            if (count != 1)
            {
                report = log.Append($"FAIL: expected exactly 1 directional light, found {count}").ToString();
                return false;
            }
            // Near-overhead sun (no direction control): short soft shadows mostly under the Taj, like ceiling lights.
            // Elevation 75 degrees (15 from vertical); the modest yaw offsets the shadow a little. Re-runnable.
            var oldRotation = directional.transform.eulerAngles;
            directional.transform.rotation = Quaternion.Euler(k_SunElevation, k_SunYaw, 0f);
            EditorUtility.SetDirty(directional.transform);
            log.Append($"sun rotation {oldRotation} -> {directional.transform.eulerAngles}; ");

            // Ambient: Trilight, brighter and neutral-warm (was Skybox with sky 0.21 / equator 0.11 / ground 0.05).
            log.Append($"ambient {RenderSettings.ambientMode} sky {RenderSettings.ambientSkyColor} -> Trilight sky {k_AmbientSky} eq {k_AmbientEquator} ground {k_AmbientGround}; ");
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = k_AmbientSky;
            RenderSettings.ambientEquatorColor = k_AmbientEquator;
            RenderSettings.ambientGroundColor = k_AmbientGround;
            RenderSettings.ambientIntensity = 1f;
            if (!directional.TryGetComponent<LightEstimator>(out _))
            {
                directional.gameObject.AddComponent<LightEstimator>();
                log.Append("added LightEstimator; ");
            }

            // 2. ARCameraManager: request ambient intensity + colour (belt and braces with the runtime request).
            var cam = Object.FindAnyObjectByType<ARCameraManager>(FindObjectsInactive.Include);
            if (cam == null)
            {
                report = log.Append("FAIL: no ARCameraManager in scene").ToString();
                return false;
            }
            var camSo = new SerializedObject(cam);
            var prop = camSo.FindProperty("m_LightEstimation");
            if (prop == null)
            {
                report = log.Append("FAIL: ARCameraManager.m_LightEstimation not found (AR Foundation changed?)").ToString();
                return false;
            }
            var previousMode = prop.intValue;
            prop.intValue = (int)k_Requested;
            camSo.ApplyModifiedPropertiesWithoutUndo();
            log.Append($"ARCameraManager.m_LightEstimation {previousMode} -> {(int)k_Requested} ({k_Requested}); ");

            // 3. Single shadow owner: the plane material must not draw a shadow of its own.
            var planeMat = AssetDatabase.LoadAssetAtPath<Material>(k_PlaneMaterialPath);
            if (planeMat == null)
            {
                report = log.Append($"FAIL: {k_PlaneMaterialPath} not found").ToString();
                return false;
            }
            var matSo = new SerializedObject(planeMat);
            var floats = matSo.FindProperty("m_SavedProperties.m_Floats");
            foreach (var name in k_ShadowAlphaNames)
            {
                var found = false;
                for (var i = 0; i < floats.arraySize; i++)
                {
                    var entry = floats.GetArrayElementAtIndex(i);
                    if (entry.FindPropertyRelative("first").stringValue != name)
                        continue;
                    var value = entry.FindPropertyRelative("second");
                    log.Append($"{name} {value.floatValue} -> 0; ");
                    value.floatValue = 0f;
                    found = true;
                }
                if (!found)
                    log.Append($"{name} not present; ");
            }
            matSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(planeMat);

            // 3b. The plane prefab's second material (PlaneOcclusionShader: ZWrite on, ColorMask 0) would
            // depth-reject the catcher and cut off the Taj's base. Keep slot 0 (ShadowReceiver) only.
            if (!RemoveOcclusionMaterial(log))
            {
                report = log.Append("FAIL: could not update plane prefab").ToString();
                return false;
            }

            // 4. Validate before saving.
            var ok = true;
            if (directional.GetComponents<LightEstimator>().Length != 1) { log.Append("FAIL: LightEstimator count != 1\n"); ok = false; }
            if (Mathf.Abs(Vector3.Angle(directional.transform.forward, Vector3.down) - (90f - k_SunElevation)) > 0.5f) { log.Append("FAIL: sun not ~15 degrees from vertical\n"); ok = false; }
            if (RenderSettings.ambientMode != UnityEngine.Rendering.AmbientMode.Trilight) { log.Append("FAIL: ambient mode not Trilight\n"); ok = false; }
            if (!UnityEngine.Rendering.GraphicsSettings.lightsUseColorTemperature) { log.Append("FAIL: GraphicsSettings.lightsUseColorTemperature is off\n"); ok = false; }
            if (new SerializedObject(cam).FindProperty("m_LightEstimation").intValue != (int)k_Requested) { log.Append("FAIL: m_LightEstimation not applied\n"); ok = false; }
            if (planeMat.HasProperty("_ShadowAlpha") && planeMat.GetFloat("_ShadowAlpha") != 0f) { log.Append("FAIL: _ShadowAlpha not 0\n"); ok = false; }
            if (!ok) { report = log.Append("Scene NOT saved.").ToString(); return false; }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            // 5. Re-open from disk: the scene override and the component must really be saved.
            scene = EditorSceneManager.OpenScene(k_ScenePath, OpenSceneMode.Single);
            var savedCam = Object.FindAnyObjectByType<ARCameraManager>(FindObjectsInactive.Include);
            var savedEstimator = Object.FindAnyObjectByType<LightEstimator>(FindObjectsInactive.Include);
            if (savedCam == null || savedEstimator == null ||
                new SerializedObject(savedCam).FindProperty("m_LightEstimation").intValue != (int)k_Requested)
            {
                report = log.Append("FAIL: light estimation setup not present in saved scene").ToString();
                return false;
            }
            var missing = 0;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    missing += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);

            report = log.Append($"LightEstimator on '{savedEstimator.name}', missing scripts in scene: {missing}, scene saved. {(missing == 0 ? "OK" : "FAIL: missing scripts")}").ToString();
            return missing == 0;
        }

        /// <summary>Idempotent: drops OcclusionMaterial from the AR plane prefab's MeshRenderer.</summary>
        static bool RemoveOcclusionMaterial(System.Text.StringBuilder log)
        {
            var contents = PrefabUtility.LoadPrefabContents(k_PlanePrefabPath);
            try
            {
                var renderer = contents.GetComponent<MeshRenderer>();
                if (renderer == null)
                {
                    log.Append("plane prefab has no MeshRenderer; ");
                    return false;
                }
                var before = renderer.sharedMaterials;
                var kept = new System.Collections.Generic.List<Material>();
                foreach (var m in before)
                    if (m != null && m.name != k_OcclusionMaterialName)
                        kept.Add(m);
                var names = string.Join(", ", System.Array.ConvertAll(before, m => m != null ? m.name : "null"));
                if (kept.Count == 0 || kept[0] != planeMaterialOrNull(before))
                {
                    log.Append("plane prefab: slot 0 would not be ShadowReceiver; ");
                    return false;
                }
                if (kept.Count != before.Length)
                {
                    renderer.sharedMaterials = kept.ToArray();
                    PrefabUtility.SaveAsPrefabAsset(contents, k_PlanePrefabPath);
                    log.Append($"plane prefab materials [{names}] -> [{string.Join(", ", kept.ConvertAll(m => m.name))}]; ");
                }
                else
                {
                    log.Append($"plane prefab materials already [{names}]; ");
                }
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        static Material planeMaterialOrNull(Material[] materials) => materials.Length > 0 ? materials[0] : null;
    }
}
