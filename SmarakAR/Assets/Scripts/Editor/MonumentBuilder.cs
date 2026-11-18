using System.Collections.Generic;
using System.Linq;
using Smarak.AR;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Samples.StarterAssets;
using UnityEngine.XR.Interaction.Toolkit.Transformers;

namespace Smarak.Editor
{
    /// <summary>
    /// Builds Assets/Prefabs/Monument.prefab from the exported Taj FBX and puts it in the
    /// spawner's first slot. Safe to re-run after every Blender re-export: assets are
    /// overwritten in place, so their GUIDs (and the spawner reference) survive.
    ///
    /// Editor:    Smarak > Build Monument Prefab
    /// Batchmode: Unity -batchmode -quit -projectPath SmarakAR -executeMethod Smarak.Editor.MonumentBuilder.BuildBatch
    /// </summary>
    public static class MonumentBuilder
    {
        const string k_FbxPath = "Assets/Models/Taj/Tajmahal.fbx";
        const string k_MaterialDir = "Assets/Models/Taj/Materials";
        const string k_PrefabPath = "Assets/Prefabs/Monument.prefab";
        const string k_CatcherShaderPath = "Assets/Shaders/ShadowCatcher.shader";
        const string k_CatcherMaterialPath = "Assets/Shaders/ShadowCatcher.mat";
        const string k_CatcherName = "ShadowCatcher";
        // Catcher quad: 2.2x the footprint so long shadows fit. Lifted 1 model unit off the plinth
        // base (3.3 mm at 1:300, hidden inside the plinth) so AR planes a fraction of a mm above the
        // marker pose can't depth-reject it.
        const float k_CatcherSizeFactor = 2.2f;
        const float k_CatcherLift = 1.0f;
        const string k_ScenePath = "Assets/Scenes/SampleScene.unity";
        const string k_TemplatePrefab = "Assets/Samples/XR Interaction Toolkit/3.5.1/AR Starter Assets/DemoAssets/Prefabs/Cube.prefab";

        // Plan v2, Day 3: 1:150 start (~0.5 m tall), pinch range 1:400 .. 1:75.
        const float k_StartScale = 1f / 150f;
        const float k_MinScale = 1f / 400f;
        const float k_MaxScale = 1f / 75f;

        static readonly Dictionary<string, int> k_ExpectedGroups = new Dictionary<string, int>
        {
            { "Base", 5 }, { "Walls", 13 }, { "Domes", 9 }, { "Minarets", 6 }, { "Details", 20 },
        };

        // Flat colours (sRGB). Source .mtl colours, nudged towards marble / sandstone.
        static readonly Dictionary<string, Color> k_Colours = new Dictionary<string, Color>
        {
            { "Material.001", new Color(0.93f, 0.91f, 0.87f) }, // white marble (most of the model)
            { "Material.003", new Color(0.93f, 0.91f, 0.87f) }, // white marble
            { "Material",     new Color(0.62f, 0.27f, 0.20f) }, // red sandstone bands
            { "Material.005", new Color(0.80f, 0.79f, 0.80f) }, // grey-white plinth stone
            { "Material.006", new Color(0.83f, 0.82f, 0.77f) }, // plinth top
            { "Material.007", new Color(0.36f, 0.24f, 0.18f) }, // recessed arch panels
        };
        static readonly Color k_FallbackColour = new Color(0.93f, 0.91f, 0.87f);

        [MenuItem("Smarak/Build Monument Prefab")]
        public static void BuildMenu()
        {
            var ok = Build(out var report);
            Debug.Log(report);
            EditorUtility.DisplayDialog("Monument builder", ok ? "Done. See Console for details." : "FAILED. See Console.", "OK");
        }

        public static void BuildBatch()
        {
            var ok = Build(out var report);
            Debug.Log(report);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Build(out string report)
        {
            var log = new System.Text.StringBuilder("[Monument] ");
            report = null;

            // 1. Import settings + material remap.
            var importer = (ModelImporter)AssetImporter.GetAtPath(k_FbxPath);
            if (importer == null) { report = log.Append("FAIL: no FBX at " + k_FbxPath).ToString(); return false; }

            importer.importCameras = false;
            importer.importLights = false;
            importer.importAnimation = false;
            importer.animationType = ModelImporterAnimationType.None;

            var sourceMaterialNames = AssetDatabase.LoadAllAssetsAtPath(k_FbxPath)
                .OfType<Material>().Select(m => m.name).ToList();
            foreach (var kv in importer.GetExternalObjectMap())
                if (kv.Key.type == typeof(Material) && !sourceMaterialNames.Contains(kv.Key.name))
                    sourceMaterialNames.Add(kv.Key.name);
            log.Append($"FBX materials: {string.Join(", ", sourceMaterialNames)}\n");

            EnsureFolder(k_MaterialDir);
            foreach (var name in sourceMaterialNames)
            {
                var mat = GetOrCreateMaterial(name);
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), name), mat);
            }
            importer.SaveAndReimport();

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(k_FbxPath);

            // 2. Assemble from the template cube so grab / pinch / twist behaviour is identical.
            var template = AssetDatabase.LoadAssetAtPath<GameObject>(k_TemplatePrefab);
            if (template == null) { report = log.Append("FAIL: template prefab missing").ToString(); return false; }

            var root = (GameObject)PrefabUtility.InstantiatePrefab(template);
            PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            root.name = "Monument";
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            root.transform.localScale = Vector3.one;

            // Drop the cube visuals, its collider and highlight; keep AttachTransform (grab uses it).
            foreach (Transform child in root.transform.Cast<Transform>().ToList())
                if (child.name != "AttachTransform")
                    Object.DestroyImmediate(child.gameObject);

            // FBX stays a nested model prefab, so a Blender re-export flows straight through.
            var modelInstance = (GameObject)PrefabUtility.InstantiatePrefab(model, root.transform);
            modelInstance.name = "Model";
            modelInstance.transform.localPosition = Vector3.zero;

            var ok = true;

            // 3. Checks: hierarchy as Unity imported it.
            foreach (var kv in k_ExpectedGroups)
            {
                var g = modelInstance.transform.Find(kv.Key);
                if (g == null) { log.Append($"FAIL: group '{kv.Key}' missing\n"); ok = false; continue; }
                log.Append($"group {kv.Key}: {g.childCount} children (expect {kv.Value}), " +
                           $"rot {g.localEulerAngles}, scale {g.localScale}\n");
                if (g.childCount != kv.Value) ok = false;
            }
            log.Append($"model root rot {modelInstance.transform.localEulerAngles}, scale {modelInstance.transform.localScale}\n");

            // Bounds at scale 1 (expect ~73 m tall, ~120 m square).
            var renderers = modelInstance.GetComponentsInChildren<Renderer>(true);
            var bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            log.Append($"bounds size {bounds.size}, min {bounds.min}, renderers {renderers.Length}\n");
            if (Mathf.Abs(bounds.size.y - 73f) > 3f || bounds.size.x < 110f || bounds.size.x > 130f ||
                bounds.size.z < 110f || bounds.size.z > 130f || Mathf.Abs(bounds.min.y) > 0.5f)
            {
                log.Append("FAIL: bounds not ~120 x 73 x 120 standing on y=0 (axis or unit problem)\n");
                ok = false;
            }

            // Every renderer must use one of our materials.
            var stray = renderers.SelectMany(r => r.sharedMaterials.Select(m => (r, m)))
                .Where(p => p.m == null || AssetDatabase.GetAssetPath(p.m) != k_MaterialDir + "/" + Sanitize(p.m.name) + ".mat")
                .Select(p => $"{p.r.name}:{(p.m == null ? "null" : p.m.name)}").ToList();
            if (stray.Count > 0) { log.Append($"FAIL: renderers on non-Smarak materials: {string.Join(", ", stray)}\n"); ok = false; }

            if (!ok)
            {
                Object.DestroyImmediate(root);
                report = log.Append("Prefab NOT saved.").ToString();
                return false;
            }

            // 4. Collider sized from measured bounds (root is at identity, so world == local).
            var col = new GameObject("Monument_COL").AddComponent<BoxCollider>();
            col.transform.SetParent(root.transform, false);
            col.center = bounds.center;
            col.size = bounds.size;

            // Shadow catcher: sibling of Model (not inside any MonumentLayers group), no collider.
            if (!BuildShadowCatcher(root, bounds, log))
            {
                Object.DestroyImmediate(root);
                report = log.Append("Prefab NOT saved.").ToString();
                return false;
            }

            root.AddComponent<MonumentLayers>();

            var transformer = root.GetComponent<ARTransformer>();
            transformer.minScale = k_MinScale;
            transformer.maxScale = k_MaxScale;
            root.transform.localScale = Vector3.one * k_StartScale;

            EnsureFolder("Assets/Prefabs");
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, k_PrefabPath, out var saved);
            Object.DestroyImmediate(root);
            if (!saved) { report = log.Append("FAIL: could not save prefab").ToString(); return false; }
            log.Append($"saved {k_PrefabPath} at scale 1:{1f / k_StartScale:0} ({bounds.size.y * k_StartScale:0.00} m tall), " +
                       $"pinch 1:{1f / k_MaxScale:0}..1:{1f / k_MinScale:0}\n");

            // 5. Spawner: Monument in slot 0, face the camera without a random twist.
            var scene = EditorSceneManager.OpenScene(k_ScenePath, OpenSceneMode.Single);
            var spawner = Object.FindAnyObjectByType<ObjectSpawner>();
            if (spawner == null) { report = log.Append("FAIL: no ObjectSpawner in scene").ToString(); return false; }

            var so = new SerializedObject(spawner);
            var list = so.FindProperty("m_ObjectPrefabs");
            if (list.arraySize == 0) list.arraySize = 1;
            var previous = list.GetArrayElementAtIndex(0).objectReferenceValue;
            list.GetArrayElementAtIndex(0).objectReferenceValue = prefab;
            so.FindProperty("m_SpawnOptionIndex").intValue = 0;
            so.FindProperty("m_ApplyRandomAngleAtSpawn").boolValue = false;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            log.Append($"spawner slot 0: {(previous != null ? previous.name : "empty")} -> {prefab.name}; random angle off\n");

            AssetDatabase.SaveAssets();
            report = log.Append("OK").ToString();
            return true;
        }

        static bool BuildShadowCatcher(GameObject root, Bounds bounds, System.Text.StringBuilder log)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(k_CatcherShaderPath);
            if (shader == null || ShaderUtil.ShaderHasError(shader))
            {
                log.Append($"FAIL: {k_CatcherShaderPath} missing or has compile errors\n");
                return false;
            }

            var mat = AssetDatabase.LoadAssetAtPath<Material>(k_CatcherMaterialPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, k_CatcherMaterialPath);
                log.Append("created ShadowCatcher.mat\n");
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);

            // Built-in quad faces -Z; rotating 90 degrees about X makes it lie flat facing +Y.
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = k_CatcherName;
            Object.DestroyImmediate(go.GetComponent<MeshCollider>());
            go.transform.SetParent(root.transform, false);
            var size = Mathf.Max(bounds.size.x, bounds.size.z) * k_CatcherSizeFactor;
            go.transform.localPosition = new Vector3(bounds.center.x, bounds.min.y + k_CatcherLift, bounds.center.z);
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            go.transform.localScale = new Vector3(size, size, 1f);

            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = true;

            // Check before saving: exists, no collider, right material, not under a layer group.
            var ok = true;
            var found = root.transform.Find(k_CatcherName);
            if (found == null) { log.Append("FAIL: ShadowCatcher missing\n"); ok = false; }
            else
            {
                if (found.GetComponentInChildren<Collider>(true) != null) { log.Append("FAIL: ShadowCatcher has a collider\n"); ok = false; }
                var r = found.GetComponent<MeshRenderer>();
                if (r == null || r.sharedMaterial != mat || r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off || !r.receiveShadows)
                { log.Append("FAIL: ShadowCatcher renderer misconfigured\n"); ok = false; }
                var layers = new[] { "Base", "Walls", "Domes", "Details", "Minarets" };
                for (var p = found.parent; p != null; p = p.parent)
                    if (System.Array.IndexOf(layers, p.name) >= 0) { log.Append("FAIL: ShadowCatcher under a layer group\n"); ok = false; }
                if (found.parent != root.transform) { log.Append("FAIL: ShadowCatcher not a direct child of the root\n"); ok = false; }
            }
            if (ok)
                log.Append($"ShadowCatcher: {size:0.0} m quad at y={bounds.min.y + k_CatcherLift:0.00}, no collider, casting off\n");
            return ok;
        }

        static Material GetOrCreateMaterial(string sourceName)
        {
            var path = k_MaterialDir + "/" + Sanitize(sourceName) + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            var created = mat == null;
            if (created)
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));

            var colour = k_Colours.TryGetValue(sourceName, out var c) ? c : k_FallbackColour;
            mat.SetColor("_BaseColor", colour);
            mat.SetFloat("_Smoothness", 0.35f);
            mat.SetFloat("_Metallic", 0f);

            if (created) AssetDatabase.CreateAsset(mat, path);
            else EditorUtility.SetDirty(mat);
            return mat;
        }

        static string Sanitize(string name)
        {
            foreach (var bad in System.IO.Path.GetInvalidFileNameChars())
                name = name.Replace(bad, '_');
            return name;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}
