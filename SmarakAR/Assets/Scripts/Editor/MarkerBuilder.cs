using Smarak.AR;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.ARSubsystems;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Interaction.Toolkit.Samples.StarterAssets;

namespace Smarak.Editor
{
    /// <summary>
    /// Sets up image-marker placement: the reference image library, the ARTrackedImageManager on the
    /// XR Origin and the MarkerPlacer (on the ObjectSpawner GameObject). Re-runnable.
    ///
    /// Editor:    Smarak > Build Marker Placement
    /// Batchmode: -executeMethod Smarak.Editor.MarkerBuilder.BuildBatch
    /// </summary>
    public static class MarkerBuilder
    {
        const string k_ScenePath = "Assets/Scenes/SampleScene.unity";
        const string k_TexturePath = "Assets/Markers/SmarakMarker.png";
        const string k_LibraryPath = "Assets/Markers/SmarakMarkerLibrary.asset";
        const string k_PrefabPath = "Assets/Prefabs/Monument.prefab";
        const string k_ImageName = "SmarakMarker";

        // Printed size of the marker; must match tools/marker/make_marker.swift.
        const float k_MarkerWidthMetres = 0.180f;
        const float k_MarkerHeightMetres = 0.135f;

        [MenuItem("Smarak/Build Marker Placement")]
        public static void BuildMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            var ok = Build(out var report);
            Debug.Log(report);
            EditorUtility.DisplayDialog("Marker builder", ok ? "Done. See Console." : "FAILED. See Console.", "OK");
        }

        public static void BuildBatch()
        {
            var ok = Build(out var report);
            Debug.Log(report);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Build(out string report)
        {
            var log = new System.Text.StringBuilder("[Marker] ");

            // 1. Texture import settings (ARKit build processor warns about NPOT scaling).
            var importer = AssetImporter.GetAtPath(k_TexturePath) as TextureImporter;
            if (importer == null)
            {
                report = log.Append($"FAIL: {k_TexturePath} not found").ToString();
                return false;
            }
            if (importer.npotScale != TextureImporterNPOTScale.None)
            {
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.SaveAndReimport();
                log.Append("npotScale set to None; ");
            }
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(k_TexturePath);
            if (texture == null)
            {
                report = log.Append("FAIL: marker texture failed to load").ToString();
                return false;
            }

            // 2. Reference image library.
            var library = AssetDatabase.LoadAssetAtPath<XRReferenceImageLibrary>(k_LibraryPath);
            if (library == null)
            {
                library = ScriptableObject.CreateInstance<XRReferenceImageLibrary>();
                AssetDatabase.CreateAsset(library, k_LibraryPath);
                log.Append("created library; ");
            }
            if (library.count > 1)
            {
                report = log.Append($"FAIL: library already has {library.count} images (expected 0 or 1)").ToString();
                return false;
            }
            if (library.count == 0)
                library.Add();
            library.SetTexture(0, texture, keepTexture: false);
            library.SetName(0, k_ImageName);
            library.SetSpecifySize(0, true);
            library.SetSize(0, new Vector2(k_MarkerWidthMetres, k_MarkerHeightMetres));
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssets();

            // 3. Scene wiring.
            var scene = EditorSceneManager.OpenScene(k_ScenePath, OpenSceneMode.Single);
            // Opening a scene can unload unreferenced assets, so fetch the library again.
            library = AssetDatabase.LoadAssetAtPath<XRReferenceImageLibrary>(k_LibraryPath);
            if (library == null)
            {
                report = log.Append("FAIL: library asset missing after opening scene").ToString();
                return false;
            }
            var origin = Object.FindAnyObjectByType<XROrigin>(FindObjectsInactive.Include);
            var spawner = Object.FindAnyObjectByType<ObjectSpawner>(FindObjectsInactive.Include);
            var hud = Object.FindAnyObjectByType<SmarakHUD>(FindObjectsInactive.Include);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(k_PrefabPath);
            if (origin == null || spawner == null || prefab == null)
            {
                report = log.Append($"FAIL: origin={origin != null} spawner={spawner != null} prefab={prefab != null}").ToString();
                return false;
            }
            if (hud == null)
                log.Append("WARN no SmarakHUD in scene (run Smarak > Build App); ");

            if (!origin.TryGetComponent<ARTrackedImageManager>(out var imageManager))
            {
                imageManager = origin.gameObject.AddComponent<ARTrackedImageManager>();
                log.Append("added ARTrackedImageManager; ");
            }
            var imSo = new SerializedObject(imageManager);
            imSo.FindProperty("m_SerializedLibrary").objectReferenceValue = library;
            imSo.FindProperty("m_MaxNumberOfMovingImages").intValue = 1;
            imSo.FindProperty("m_TrackedImagePrefab").objectReferenceValue = null;
            imSo.ApplyModifiedPropertiesWithoutUndo();

            var placer = spawner.GetComponent<MarkerPlacer>();
            if (placer == null)
            {
                placer = spawner.gameObject.AddComponent<MarkerPlacer>();
                log.Append("added MarkerPlacer; ");
            }
            var so = new SerializedObject(placer);
            so.FindProperty("m_ImageManager").objectReferenceValue = imageManager;
            so.FindProperty("m_MonumentPrefab").objectReferenceValue = prefab;
            so.FindProperty("m_PendingParent").objectReferenceValue = spawner.transform;
            so.ApplyModifiedPropertiesWithoutUndo();

            if (hud != null)
            {
                var hudSo = new SerializedObject(hud);
                hudSo.FindProperty("m_MarkerPlacer").objectReferenceValue = placer;
                hudSo.ApplyModifiedPropertiesWithoutUndo();
            }

            // 4. Validate before saving.
            var ok = true;
            var it = so.GetIterator();
            for (var enter = true; it.NextVisible(enter); enter = false)
                if (it.propertyType == SerializedPropertyType.ObjectReference && it.name != "m_Script" && it.objectReferenceValue == null)
                { log.Append($"FAIL: MarkerPlacer.{it.name} unset\n"); ok = false; }

            if (library.count != 1)
            { log.Append($"FAIL: library has {library.count} images\n"); ok = false; }
            else
            {
                var image = library[0];
                if (image.textureGuid == System.Guid.Empty)
                { log.Append("FAIL: library image has empty texture GUID\n"); ok = false; }
                if (!image.specifySize || Vector2.Distance(image.size, new Vector2(k_MarkerWidthMetres, k_MarkerHeightMetres)) > 1e-5f)
                { log.Append($"FAIL: library image size {image.size} specifySize={image.specifySize}\n"); ok = false; }
            }
            // referenceLibrary reads the (editor-less) subsystem when present, so check the serialized field.
            if (imSo.FindProperty("m_SerializedLibrary").objectReferenceValue == null)
            { log.Append("FAIL: ARTrackedImageManager library unset\n"); ok = false; }

            if (!ok) { report = log.Append("Scene NOT saved.").ToString(); return false; }

            var originName = origin.name;
            var spawnerName = spawner.name;
            var hudWired = hud != null;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            // Re-open from disk and confirm the library reference really was saved.
            scene = EditorSceneManager.OpenScene(k_ScenePath, OpenSceneMode.Single);
            var saved = Object.FindAnyObjectByType<ARTrackedImageManager>(FindObjectsInactive.Include);
            if (saved == null || new SerializedObject(saved).FindProperty("m_SerializedLibrary").objectReferenceValue == null)
            {
                report = log.Append("FAIL: library reference not present in saved scene").ToString();
                return false;
            }
            report = log.Append($"library '{k_LibraryPath}' (1 image {k_MarkerWidthMetres} x {k_MarkerHeightMetres} m), " +
                                $"ARTrackedImageManager on '{originName}', MarkerPlacer on '{spawnerName}', " +
                                $"HUD wired={hudWired}, scene saved. OK").ToString();
            return true;
        }
    }
}
