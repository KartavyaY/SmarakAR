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
        // Fixed per-material tuning of the catcher's alpha (the HUD's Shadows slider drives Light.shadowStrength, which
        // URP already folds into the shadow attenuation the catcher samples). Calibrated with ShadowRenderCheck.RunShadowFix
        // so a floor shadow is as dark as a Lit self-shadow on the plinth top (measured on the sRGB output).
        const float k_CatcherShadowStrength = 0.8f;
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

            // Tappable guide volumes (inactive until the HUD's Lock). Built at identity scale, like the bounds.
            if (!BuildHotspots(root, modelInstance.transform, log))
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
            mat.SetFloat("_ShadowStrength", k_CatcherShadowStrength);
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

        // ---- guide hotspots ------------------------------------------------------------------------------

        const string k_HotspotsName = "Hotspots";
        // 12 mm at 1:300 = 3.6 model units: the smallest tap volume dimension.
        const float k_MinVolumeDimension = 3.6f;
        // Minarets are only ~15-25 screen points wide at 1:300, so their tap capsules are generous. The axes are at
        // about +-54; the tomb block ends at +-27 and the plinth edge is at +-59.3.
        const float k_MinaretRadius = 5.5f;

        struct PartDef
        {
            public string id, group;
            public string[] meshes; // names under Model/<group>
        }

        static readonly PartDef[] k_Parts =
        {
            new PartDef { id = "dome", group = "Domes", meshes = new[] { "Circle.006", "Circle.020", "Circle.021", "Sphere", "Circle.007", "Cylinder.009", "Cylinder.010" } },
            new PartDef { id = "chhatris", group = "Domes", meshes = new[] { "Circle.001", "Cylinder.008" } },
            new PartDef { id = "minarets", group = "Minarets", meshes = new[] { "Circle.002", "Circle.003", "Circle.004", "Circle.005", "Circle.008", "Cylinder.004" } },
            // Identified by rendering the Walls meshes alone (GuideRenderCheck): Plane.001 is the rectangular
            // pishtaq frame on all four faces, Plane.014 the arch infill inside it. Walls/Cube is the tomb itself.
            new PartDef { id = "pishtaq", group = "Walls", meshes = new[] { "Plane.001", "Plane.014" } },
        };

        static bool BuildHotspots(GameObject root, Transform model, System.Text.StringBuilder log)
        {
            var ok = true;
            var hotspots = new GameObject(k_HotspotsName).transform;
            hotspots.SetParent(root.transform, false);

            // Mesh lookup by exact path Model/<group>/<name> (names repeat across groups).
            var meshVerts = new Dictionary<string, List<Vector3>>();
            var meshRenderers = new Dictionary<string, List<Renderer>>();
            foreach (var part in k_Parts)
            {
                var verts = new List<Vector3>();
                var rends = new List<Renderer>();
                foreach (var meshName in part.meshes)
                {
                    var t = model.Find(part.group + "/" + meshName);
                    if (t == null || !t.TryGetComponent<MeshFilter>(out var mf) || mf.sharedMesh == null || !t.TryGetComponent<Renderer>(out var rend))
                    { log.Append($"FAIL: hotspot mesh Model/{part.group}/{meshName} not found\n"); ok = false; continue; }
                    foreach (var v in mf.sharedMesh.vertices)
                        verts.Add(root.transform.InverseTransformPoint(t.TransformPoint(v)));
                    rends.Add(rend);
                }
                meshVerts[part.id] = verts;
                meshRenderers[part.id] = rends;
            }
            if (!ok) return false;

            var volumes = new List<(string part, string name, Vector3 centre, Vector3 size, bool capsule, float radius, float height)>();

            // dome: one capsule around the whole dome, drum to finial, centred on the middle axis.
            {
                var b = BoundsOf(meshVerts["dome"]);
                var radius = Mathf.Max(k_MinVolumeDimension / 2f, Mathf.Min(b.extents.x, b.extents.z));
                volumes.Add(("dome", "Hotspot_dome", b.center, b.size, true, radius, b.size.y));
            }

            // chhatris: one mesh pair holds all four, so cluster by quadrant.
            var chhatriClusters = ClusterByQuadrant(meshVerts["chhatris"], out var chhatriCounts);
            // minarets likewise.
            var minaretClusters = ClusterByQuadrant(meshVerts["minarets"], out var minaretCounts);
            ok &= CheckClusters("chhatris", chhatriClusters, chhatriCounts, log);
            ok &= CheckClusters("minarets", minaretClusters, minaretCounts, log);
            for (var q = 0; q < 4 && ok; q++)
            {
                var c = chhatriClusters[q];
                volumes.Add(("chhatris", $"Hotspot_chhatri_{q}", c.center, PadMin(c.size), false, 0f, 0f));
                var m = minaretClusters[q];
                var r = k_MinaretRadius;
                volumes.Add(("minarets", $"Hotspot_minaret_{q}", m.center, m.size, true, r, m.size.y));
            }

            // pishtaq: four boxes, one per tomb face, from the frame mesh (Plane.001) vertices.
            var tomb = model.Find("Walls/Cube");
            if (tomb == null) { log.Append("FAIL: Walls/Cube missing\n"); return false; }
            var tombBounds = BoundsOf(WorldVerts(root.transform, tomb));
            var tombHalf = Mathf.Min(tombBounds.extents.x, tombBounds.extents.z);
            var frame = model.Find("Walls/Plane.001");
            var frameVerts = WorldVerts(root.transform, frame);
            var faceWidth = tombHalf * 2f;
            for (var face = 0; face < 4; face++)
            {
                // 0:+z 1:+x 2:-z 3:-x. A vertex belongs to the face its dominant horizontal axis points at.
                var normal = face == 0 ? Vector3.forward : face == 1 ? Vector3.right : face == 2 ? Vector3.back : Vector3.left;
                var mine = new List<Vector3>();
                foreach (var v in frameVerts)
                    if (Vector3.Dot(new Vector3(v.x, 0, v.z), normal) > Mathf.Abs(Vector3.Dot(new Vector3(v.x, 0, v.z), Vector3.Cross(Vector3.up, normal))) && Vector3.Dot(v, normal) > tombHalf - 3f)
                        mine.Add(v);
                if (mine.Count < 50) { log.Append($"FAIL: pishtaq face {face}: only {mine.Count} frame vertices\n"); ok = false; continue; }
                var fb = BoundsOf(mine);
                var tangent = Vector3.Cross(Vector3.up, normal); // horizontal along the face
                var width = Mathf.Abs(Vector3.Dot(fb.size, tangent));
                if (width < 0.30f * faceWidth || width > 0.50f * faceWidth)
                { log.Append($"FAIL: pishtaq face {face} width {width:0.0} is {100f * width / faceWidth:0}% of the face (expect ~40%)\n"); ok = false; }
                var outer = Mathf.Max(Vector3.Dot(fb.min, normal), Vector3.Dot(fb.max, normal));
                var inner = tombHalf - 3f;
                var depth = outer + 3f - inner;
                var centreAlong = (outer + 3f + inner) / 2f;
                var tangentCentre = Vector3.Dot(fb.center, tangent);
                var yMin = tombBounds.min.y; var yMax = fb.max.y;
                var centre = normal * centreAlong + tangent * tangentCentre + Vector3.up * ((yMin + yMax) / 2f);
                // Box size in world axes: swap tangent/normal extents per face orientation.
                var size = face % 2 == 0 ? new Vector3(width, yMax - yMin, depth) : new Vector3(depth, yMax - yMin, width);
                volumes.Add(("pishtaq", $"Hotspot_pishtaq_{face}", centre, PadMin(size), false, 0f, 0f));
                log.Append($"pishtaq face {face}: {mine.Count} frame verts, width {width:0.0} ({100f * width / faceWidth:0}% of face), y {yMin:0.0}..{yMax:0.0}\n");
            }
            if (!ok) return false;

            // Occluders (no part id): solid stand-ins for the building so a tap on plain wall or plinth cannot
            // reach a part behind it. They only block; the picker returns nothing when one is the nearest hit.
            // Tomb block: inset 3.3 so it stays clear of the pishtaq boxes (which start 3 inside the face).
            {
                var inset = 3.3f;
                var size = new Vector3(tombBounds.size.x - 2f * inset, tombBounds.size.y, tombBounds.size.z - 2f * inset);
                volumes.Add(("", "Occluder_tomb", tombBounds.center, size, false, 0f, 0f));
                // Plinth: thin slab under the tomb and minarets, the top 3.6 units of Base/Cylinder.006.
                var plinth = model.Find("Base/Cylinder.006");
                if (plinth == null) { log.Append("FAIL: Base/Cylinder.006 missing (plinth occluder)\n"); return false; }
                var pb = BoundsOf(WorldVerts(root.transform, plinth));
                var slab = new Vector3(pb.size.x, k_MinVolumeDimension, pb.size.z);
                volumes.Add(("", "Occluder_plinth", new Vector3(pb.center.x, pb.max.y - slab.y / 2f, pb.center.z), slab, false, 0f, 0f));
                log.Append($"occluders: tomb {size:F1} inset {inset}, plinth slab {slab:F1} top y {pb.max.y:0.0}\n");
            }

            // Create the objects.
            foreach (var vol in volumes)
            {
                var go = new GameObject(vol.name);
                go.transform.SetParent(hotspots, false);
                go.transform.localPosition = vol.centre;
                Collider col;
                if (vol.capsule)
                {
                    var cap = go.AddComponent<CapsuleCollider>();
                    cap.direction = 1;
                    cap.radius = vol.radius;
                    cap.height = Mathf.Max(vol.height, vol.radius * 2f);
                    col = cap;
                }
                else
                {
                    var box = go.AddComponent<BoxCollider>();
                    box.size = vol.size;
                    col = box;
                }
                col.isTrigger = true;

                var def = System.Array.Find(k_Parts, p => p.id == vol.part);
                var isOccluder = vol.part == "";
                var group = isOccluder ? (vol.name.Contains("plinth") ? "Base" : "Walls") : def.group;
                var hs = go.AddComponent<GuideHotspot>();
                var so = new SerializedObject(hs);
                so.FindProperty("m_PartId").stringValue = vol.part;
                so.FindProperty("m_Group").stringValue = group;
                var arr = so.FindProperty("m_Renderers");
                var rs = isOccluder ? new List<Renderer>() : meshRenderers[vol.part];
                arr.arraySize = rs.Count;
                for (var i = 0; i < rs.Count; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = rs[i];
                so.ApplyModifiedPropertiesWithoutUndo();
                log.Append($"hotspot {vol.name} [{group}] centre {vol.centre:F1} " +
                           (vol.capsule ? $"capsule r {vol.radius:0.0} h {Mathf.Max(vol.height, vol.radius * 2f):0.0}" : $"box {vol.size:F1}") + "\n");
            }

            // Checks.
            foreach (var part in k_Parts)
            {
                var n = hotspots.GetComponentsInChildren<GuideHotspot>(true).Count(h => h.partId == part.id);
                var expect = part.id == "dome" ? 1 : 4;
                if (n != expect) { log.Append($"FAIL: part {part.id} has {n} hotspot volumes, expected {expect}\n"); ok = false; }
            }
            foreach (var h in hotspots.GetComponentsInChildren<GuideHotspot>(true))
            {
                var c = h.GetComponent<Collider>();
                if (c == null || !c.isTrigger) { log.Append($"FAIL: {h.name} has no trigger collider\n"); ok = false; continue; }
                var size = c.bounds.size;
                if (Mathf.Min(size.x, size.y, size.z) < k_MinVolumeDimension - 0.01f)
                { log.Append($"FAIL: {h.name} smallest dimension {Mathf.Min(size.x, size.y, size.z):0.00} < {k_MinVolumeDimension}\n"); ok = false; }
                if (!h.isOccluder && (h.renderers == null || h.renderers.Length == 0)) { log.Append($"FAIL: {h.name} has no renderers\n"); ok = false; }
            }
            // Minaret capsules must stay clear of the tomb block (inner edge beyond the tomb half-width).
            foreach (var h in hotspots.GetComponentsInChildren<GuideHotspot>(true).Where(h => h.partId == "minarets"))
            {
                var cap = h.GetComponent<CapsuleCollider>();
                var inner = Mathf.Min(Mathf.Abs(h.transform.position.x), Mathf.Abs(h.transform.position.z)) - cap.radius;
                if (inner <= tombHalf + 1f) { log.Append($"FAIL: {h.name} capsule reaches the tomb block (inner edge {inner:0.0})\n"); ok = false; }
            }

            // Occluders: exactly two, never overlapping a pishtaq box (they would swallow it).
            var occluders = hotspots.GetComponentsInChildren<GuideHotspot>(true).Where(h => h.isOccluder).ToList();
            if (occluders.Count != 2) { log.Append($"FAIL: expected 2 occluders, found {occluders.Count}\n"); ok = false; }
            foreach (var o in occluders.Where(o => o.name.Contains("tomb")))
                foreach (var p in hotspots.GetComponentsInChildren<GuideHotspot>(true).Where(h => h.partId == "pishtaq"))
                    if (o.GetComponent<Collider>().bounds.Intersects(p.GetComponent<Collider>().bounds))
                    { log.Append($"FAIL: tomb occluder overlaps {p.name}\n"); ok = false; }

            // The dome volume must not swallow a chhatri: no chhatri centre inside the dome capsule.
            var dome = hotspots.Find("Hotspot_dome").GetComponent<CapsuleCollider>();
            foreach (var h in hotspots.GetComponentsInChildren<GuideHotspot>(true).Where(h => h.partId == "chhatris"))
            {
                var p = h.transform.position;
                var horizontal = new Vector2(p.x - dome.transform.position.x, p.z - dome.transform.position.z).magnitude;
                if (horizontal < dome.radius) { log.Append($"FAIL: {h.name} centre lies inside the dome volume (horizontal {horizontal:0.0} < r {dome.radius:0.0})\n"); ok = false; }
            }

            hotspots.gameObject.SetActive(false);
            if (hotspots.gameObject.activeSelf) { log.Append("FAIL: Hotspots is active\n"); ok = false; }
            if (ok) log.Append($"Hotspots: {volumes.Count} volumes, inactive, trigger colliders, min dimension >= {k_MinVolumeDimension}\n");
            return ok;
        }

        static List<Vector3> WorldVerts(Transform space, Transform t)
        {
            var list = new List<Vector3>();
            foreach (var v in t.GetComponent<MeshFilter>().sharedMesh.vertices)
                list.Add(space.InverseTransformPoint(t.TransformPoint(v)));
            return list;
        }

        static Bounds BoundsOf(List<Vector3> pts)
        {
            var b = new Bounds(pts[0], Vector3.zero);
            foreach (var p in pts) b.Encapsulate(p);
            return b;
        }

        static Vector3 PadMin(Vector3 size) =>
            new Vector3(Mathf.Max(size.x, k_MinVolumeDimension), Mathf.Max(size.y, k_MinVolumeDimension), Mathf.Max(size.z, k_MinVolumeDimension));

        /// <summary>Splits vertices into four quadrant clusters by the sign of x and z (index = x>=0 ? 1 : 0, + z>=0 ? 2 : 0).</summary>
        static Bounds[] ClusterByQuadrant(List<Vector3> verts, out int[] counts)
        {
            var lists = new List<Vector3>[4];
            for (var i = 0; i < 4; i++) lists[i] = new List<Vector3>();
            foreach (var v in verts)
                lists[(v.x >= 0 ? 1 : 0) + (v.z >= 0 ? 2 : 0)].Add(v);
            counts = new int[4];
            var result = new Bounds[4];
            for (var i = 0; i < 4; i++)
            {
                counts[i] = lists[i].Count;
                result[i] = counts[i] > 0 ? BoundsOf(lists[i]) : new Bounds();
            }
            return result;
        }

        static bool CheckClusters(string name, Bounds[] clusters, int[] counts, System.Text.StringBuilder log)
        {
            var ok = true;
            var min = counts.Min();
            var max = counts.Max();
            log.Append($"{name} clusters (verts): {string.Join(", ", counts)}; centres " +
                       string.Join(" ", clusters.Select(c => c.center.ToString("F1"))) + "\n");
            if (min < 50 || max > min * 1.25f)
            { log.Append($"FAIL: {name} clusters not four similar groups ({string.Join("/", counts)} vertices)\n"); ok = false; }
            foreach (var c in clusters)
                if (Mathf.Abs(c.center.x) < 5f || Mathf.Abs(c.center.z) < 5f)
                { log.Append($"FAIL: {name} cluster centre {c.center:F1} too close to an axis (mesh crosses quadrants?)\n"); ok = false; }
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
