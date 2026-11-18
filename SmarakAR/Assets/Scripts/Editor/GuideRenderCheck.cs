using System.IO;
using Smarak.AR;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Smarak.Editor
{
    /// <summary>
    /// Headless renders for the tappable guide. Run WITHOUT -nographics; output dir via env SMARAK_RENDER_DIR.
    ///   RunParts: the Monument prefab at 1:300 per part, highlighted through the runtime GuideHighlight and
    ///             with that part's hotspot volumes drawn as translucent shapes (the real prefab colliders).
    ///   RunCandidates: every Walls mesh alone (to identify the pishtaq frame), front and side.
    /// </summary>
    public static class GuideRenderCheck
    {
        const string k_FbxPath = "Assets/Models/Taj/Tajmahal.fbx";
        const int k_Size = 700;

        static string OutDir()
        {
            var dir = System.Environment.GetEnvironmentVariable("SMARAK_RENDER_DIR") ?? "/private/tmp";
            Directory.CreateDirectory(dir);
            return dir;
        }

        public static void RunCandidates()
        {
            var dir = OutDir();
            var log = new System.Text.StringBuilder("[GuideRender candidates]\n");
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(k_FbxPath);
            var walls = model.transform.Find("Walls");
            foreach (Transform t in walls)
            {
                foreach (var mode in new[] { "alone", "context" })
                foreach (var view in new[] { "front", "side" })
                {
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    SetupLight();
                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
                    var hot = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = new Color(1f, 0.1f, 0.6f) };
                    foreach (var r in inst.GetComponentsInChildren<Renderer>())
                    {
                        var isIt = r.transform.parent.name == "Walls" && r.name == t.name;
                        if (mode == "alone") r.enabled = isIt;
                        else if (isIt) r.sharedMaterial = hot;
                        else if (r.transform.parent.name != "Walls") r.enabled = false; // context = walls only
                        else
                        {
                            // Brighten dark arch infills so they show.
                            var m = new Material(r.sharedMaterial);
                            if (m.name.Contains("Material.007")) m.SetColor("_BaseColor", new Color(0.3f, 0.6f, 1f));
                            r.sharedMaterial = m;
                        }
                    }
                    if (mode == "alone")
                    {
                        var m = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = new Color(1f, 0.1f, 0.6f) };
                        foreach (var r in inst.GetComponentsInChildren<Renderer>())
                        {
                            var mats = r.sharedMaterials;
                            for (var i = 0; i < mats.Length; i++)
                                mats[i] = mats[i] != null && mats[i].name.Contains("Material.007")
                                    ? new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = new Color(0.2f, 0.6f, 1f) }
                                    : m;
                            r.sharedMaterials = mats;
                        }
                    }
                    var tex = Capture(new Vector3(0, 24, 0), view == "front" ? new Vector3(0, 0, -1) : new Vector3(-1, 0, 0), 45f, true);
                    var path = Path.Combine(dir, $"cand_{t.name}_{mode}_{view}.png");
                    File.WriteAllBytes(path, tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                    log.AppendLine(path);
                }
            }
            Debug.Log(log.ToString());
            EditorApplication.Exit(0);
        }

        const string k_PrefabPath = "Assets/Prefabs/Monument.prefab";

        public static void RunParts()
        {
            var dir = OutDir();
            var log = new System.Text.StringBuilder("[GuideRender parts]\n");
            // The first frame of a fresh editor session can draw before assets are resident: render dome once, discard.
            var first = true;
            foreach (var part in new[] { "dome", "dome", "chhatris", "minarets", "pishtaq" })
            foreach (var view in new[] { "threequarter", "front", "top" })
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                SetupLight();
                var ground = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.DestroyImmediate(ground.GetComponent<MeshCollider>());
                ground.transform.rotation = Quaternion.Euler(90, 0, 0);
                ground.transform.localScale = new Vector3(2, 2, 1);
                ground.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = new Color(0.45f, 0.45f, 0.45f) };

                var taj = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(k_PrefabPath));
                taj.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                taj.transform.localScale = Vector3.one / 300f;
                var hotspots = taj.transform.Find("Hotspots");
                hotspots.gameObject.SetActive(true); // what Lock does
                var drawn = 0;
                var glass = new Material(Shader.Find("Sprites/Default")) { color = new Color(0.1f, 0.9f, 1f, 0.35f) };
                var seen = false;
                foreach (var h in hotspots.GetComponentsInChildren<GuideHotspot>())
                {
                    if (h.partId != part) continue;
                    if (!seen) { GuideHighlight.Apply(h.renderers, 0.75f); seen = true; }
                    var c = h.GetComponent<Collider>();
                    GameObject shape;
                    if (c is BoxCollider box)
                    {
                        shape = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        shape.transform.SetPositionAndRotation(box.transform.TransformPoint(box.center), box.transform.rotation);
                        shape.transform.localScale = Vector3.Scale(box.size, box.transform.lossyScale);
                    }
                    else
                    {
                        var cap = (CapsuleCollider)c;
                        shape = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                        shape.transform.SetPositionAndRotation(cap.transform.TransformPoint(cap.center), cap.transform.rotation);
                        var k = cap.transform.lossyScale.x;
                        shape.transform.localScale = new Vector3(cap.radius * 2f * k, cap.height * k / 2f, cap.radius * 2f * k);
                    }
                    Object.DestroyImmediate(shape.GetComponent<Collider>());
                    shape.GetComponent<Renderer>().sharedMaterial = glass;
                    drawn++;
                }
                var target = new Vector3(0f, 0.11f, 0f);
                var dirVec = view == "front" ? new Vector3(0, 0.15f, -1) : view == "top" ? new Vector3(0, 1, -0.05f) : new Vector3(0.55f, 0.55f, -0.8f);
                var tex = CapturePerspective(target, dirVec, 0.75f, 40f);
                var path = Path.Combine(dir, $"part_{part}_{view}.png");
                if (first && view == "top") first = false; // end of the discarded warm-up part
                else if (first) { Object.DestroyImmediate(tex); continue; }
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                log.AppendLine($"{path} ({drawn} volumes drawn)");
            }
            Debug.Log(log.ToString());
            EditorApplication.Exit(0);
        }

        /// <summary>
        /// Picking smoke test: with Hotspots active at 1:300, cast rays (same arguments as GuideController.Pick)
        /// from camera poses at each hotspot centre and report the nearest GuideHotspot hit.
        /// </summary>
        public static void RunPickCheck()
        {
            var log = new System.Text.StringBuilder("[GuidePick]\n");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var taj = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(k_PrefabPath));
            taj.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            taj.transform.localScale = Vector3.one / 300f;
            taj.transform.Find("Hotspots").gameObject.SetActive(true);
            Physics.SyncTransforms();

            var target = new Vector3(0f, 0.11f, 0f);
            var poses = new[] { new Vector3(0.55f, 0.55f, -0.8f), new Vector3(0f, 0.15f, -1f), new Vector3(-0.8f, 0.4f, 0.4f) };
            var pass = 0; var total = 0;
            foreach (var dir in poses)
            {
                var camPos = target + dir.normalized * 0.75f;
                foreach (var h in taj.GetComponentsInChildren<GuideHotspot>())
                {
                    if (h.isOccluder) continue;
                    var c = h.GetComponent<Collider>();
                    var aim = c.bounds.center;
                    var ray = new Ray(camPos, aim - camPos);
                    var monument = taj.GetComponent<MonumentLayers>();
                    var best = GuideController.PickAlongRay(ray, monument, out var blockedHit);
                    total++;
                    var same = best != null && best.partId == h.partId;
                    if (same) pass++;
                    log.AppendLine($"cam {dir}: aim {h.name} -> {(blockedHit ? "BLOCKED(occluder)" : best != null ? best.name : "NOTHING")}{(same ? "" : "  (different part, nearest wins)")}");
                }
                // Plain building as the camera sees it: for every tomb face the camera looks at, two wall points beside
                // the pishtaq; plinth top toward the camera and near the nearest minaret. Expectation: BLOCKED.
                var monument2 = taj.GetComponent<MonumentLayers>();
                var points = new System.Collections.Generic.List<(string, Vector3)>();
                if (dir.z < 0) { points.Add(("wall -z left", new Vector3(-22f, 20f, -30.4f))); points.Add(("wall -z right", new Vector3(22f, 20f, -30.4f))); }
                if (dir.z > 0) { points.Add(("wall +z left", new Vector3(-22f, 20f, 30.4f))); points.Add(("wall +z right", new Vector3(22f, 20f, 30.4f))); }
                if (dir.x > 0) { points.Add(("wall +x left", new Vector3(30.4f, 20f, -22f))); points.Add(("wall +x right", new Vector3(30.4f, 20f, 22f))); }
                if (dir.x < 0) { points.Add(("wall -x left", new Vector3(-30.4f, 20f, -22f))); points.Add(("wall -x right", new Vector3(-30.4f, 20f, 22f))); }
                points.Add(("plinth top toward camera", new Vector3(Mathf.Sign(dir.x) * 20f, 12f, Mathf.Sign(dir.z) * 45f)));
                points.Add(("plinth top near minaret", new Vector3(Mathf.Sign(dir.x) * 42f, 12f, Mathf.Sign(dir.z) * 42f)));
                foreach (var (label, local) in points)
                {
                    var wr = new Ray(camPos, taj.transform.TransformPoint(local) - camPos);
                    var got = GuideController.PickAlongRay(wr, monument2, out var wb);
                    log.AppendLine($"cam {dir}: {label} -> {(wb ? "BLOCKED(occluder)" : got != null ? got.name : "NOTHING")}");
                }
            }
            log.AppendLine($"same-part picks: {pass}/{total}");

            // ---- Full pick (PickAt, with screen tolerance) through a real portrait camera, 3 px per point. ----
            const int sw = 1179, sh = 2556; const float px = 3f;
            var rt = new RenderTexture(sw, sh, 24);
            var cam = new GameObject("PickCam").AddComponent<Camera>();
            cam.targetTexture = rt; cam.fieldOfView = 60f; cam.nearClipPlane = 0.01f; cam.farClipPlane = 50f;
            var monumentL = taj.GetComponent<MonumentLayers>();
            var all = taj.GetComponentsInChildren<GuideHotspot>();
            int tolPass = 0, tolTotal = 0, tolSkipped = 0, wallPass = 0, wallTotal = 0;
            foreach (var scale in new[] { 1f / 400f, 1f / 300f, 1f / 150f })
            {
                taj.transform.localScale = Vector3.one * scale;
                Physics.SyncTransforms();
                var tgt = taj.transform.TransformPoint(new Vector3(0f, 35f, 0f));
                var dist = 1.0f * Mathf.Max(1f, 300f * scale);
                foreach (var dir in poses)
                {
                    cam.transform.position = tgt + dir.normalized * dist;
                    cam.transform.LookAt(tgt);
                    foreach (var m in all)
                    {
                        if (m.partId != "minarets") continue;
                        var col = m.GetComponent<Collider>();
                        if (Vector3.Distance(cam.transform.position, col.bounds.center) >= Vector3.Distance(cam.transform.position, tgt)) continue; // rear minaret
                        var sp = (Vector2)cam.WorldToScreenPoint(col.bounds.center);
                        foreach (var pts in new[] { 15f, 20f, 25f })
                        foreach (var (side, off) in new[] { ("left", Vector2.left), ("right", Vector2.right), ("up", Vector2.up) })
                        {
                            var p = sp + off * pts * px;
                            if (p.x < 0 || p.y < 0 || p.x > sw || p.y > sh) { tolSkipped++; continue; }
                            var got = GuideController.PickAt(cam, p, monumentL, all, 25f * px);
                            tolTotal++;
                            var okPick = got != null && got.partId == "minarets";
                            if (okPick) tolPass++;
                            else log.AppendLine($"  MISS 1:{1f / scale:0} cam {dir} {m.name} {pts}pt {side} -> {(got != null ? got.name : "null")}");
                        }
                    }
                    // Plain wall of faces the camera looks at (no hotspot near): full pick must stay blocked (null).
                    var wallPts = new System.Collections.Generic.List<(string, Vector3)>();
                    if (dir.z < 0) { wallPts.Add(("wall -z left", new Vector3(-22f, 20f, -30.4f))); wallPts.Add(("wall -z right", new Vector3(22f, 20f, -30.4f))); }
                    if (dir.z > 0) { wallPts.Add(("wall +z left", new Vector3(-22f, 20f, 30.4f))); }
                    if (dir.x > 0) { wallPts.Add(("wall +x left", new Vector3(30.4f, 20f, -22f))); wallPts.Add(("wall +x right", new Vector3(30.4f, 20f, 22f))); }
                    if (dir.x < 0) { wallPts.Add(("wall -x left", new Vector3(-30.4f, 20f, -22f))); wallPts.Add(("wall -x right", new Vector3(-30.4f, 20f, 22f))); }
                    wallPts.Add(("plinth top toward camera", new Vector3(Mathf.Sign(dir.x) * 20f, 12f, Mathf.Sign(dir.z) * 45f)));
                    foreach (var (label, local) in wallPts)
                    {
                        var p = (Vector2)cam.WorldToScreenPoint(taj.transform.TransformPoint(local));
                        var got = GuideController.PickAt(cam, p, monumentL, all, 25f * px);
                        wallTotal++;
                        if (got == null) wallPass++;
                        else log.AppendLine($"  WALL 1:{1f / scale:0} cam {dir} {label} -> {got.name}");
                    }
                }
            }
            log.AppendLine($"minaret near-miss picks (15/20/25 pt, left/right/up, front minarets, 3 scales x 3 poses): {tolPass}/{tolTotal} (skipped off-screen {tolSkipped})");
            log.AppendLine($"plain wall/plinth full picks staying null: {wallPass}/{wallTotal}");
            Debug.Log(log.ToString());
            EditorApplication.Exit(0);
        }

        /// <summary>Renders the occluder volumes (orange) over the Taj: scratchpad/guide/occluders.png (3/4 and front, side by side).</summary>
        public static void RunOccluders()
        {
            var dir = OutDir();
            var tiles = new System.Collections.Generic.List<Texture2D>();
            for (var pass = 0; pass < 3; pass++) // pass 0 is a discarded warm-up
            foreach (var view in new[] { "threequarter", "front" })
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                SetupLight();
                var taj = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(k_PrefabPath));
                taj.transform.localScale = Vector3.one / 300f;
                var hs = taj.transform.Find("Hotspots"); hs.gameObject.SetActive(true);
                var orange = new Material(Shader.Find("Sprites/Default")) { color = new Color(1f, 0.5f, 0.1f, 0.4f) };
                var cyan = new Material(Shader.Find("Sprites/Default")) { color = new Color(0.1f, 0.9f, 1f, 0.3f) };
                foreach (var h in hs.GetComponentsInChildren<GuideHotspot>())
                {
                    var c = h.GetComponent<Collider>();
                    GameObject shape;
                    if (c is BoxCollider box)
                    {
                        shape = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        shape.transform.SetPositionAndRotation(box.transform.TransformPoint(box.center), box.transform.rotation);
                        shape.transform.localScale = Vector3.Scale(box.size, box.transform.lossyScale);
                    }
                    else
                    {
                        var cap = (CapsuleCollider)c;
                        shape = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                        shape.transform.SetPositionAndRotation(cap.transform.TransformPoint(cap.center), cap.transform.rotation);
                        var k = cap.transform.lossyScale.x;
                        shape.transform.localScale = new Vector3(cap.radius * 2f * k, cap.height * k / 2f, cap.radius * 2f * k);
                    }
                    Object.DestroyImmediate(shape.GetComponent<Collider>());
                    shape.GetComponent<Renderer>().sharedMaterial = h.isOccluder ? orange : cyan;
                }
                var target = new Vector3(0f, 0.11f, 0f);
                var d = view == "front" ? new Vector3(0, 0.15f, -1) : new Vector3(0.55f, 0.55f, -0.8f);
                var tex = CapturePerspective(target, d, 0.75f, 40f);
                if (pass == 0) Object.DestroyImmediate(tex);
                else if (pass == 2) { tex.hideFlags = HideFlags.HideAndDontSave; tiles.Add(tex); }
                else Object.DestroyImmediate(tex);
            }
            var sheet = new Texture2D(k_Size * tiles.Count, k_Size, TextureFormat.RGBA32, false, false);
            for (var i = 0; i < tiles.Count; i++) sheet.SetPixels(i * k_Size, 0, k_Size, k_Size, tiles[i].GetPixels());
            sheet.Apply();
            var path = Path.Combine(dir, "occluders.png");
            File.WriteAllBytes(path, sheet.EncodeToPNG());
            Debug.Log("[GuideRender occluders] " + path + " (orange = occluders, cyan = part volumes)");
            EditorApplication.Exit(0);
        }

        static Texture2D CapturePerspective(Vector3 target, Vector3 dir, float distance, float fov)
        {
            var cam = new GameObject("Camera").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.25f, 0.25f, 0.28f);
            cam.nearClipPlane = 0.02f; cam.farClipPlane = 20f;
            cam.fieldOfView = fov;
            cam.transform.position = target + dir.normalized * distance;
            cam.transform.LookAt(target);
            var rt = new RenderTexture(k_Size, k_Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, false, false);
            tex.ReadPixels(new Rect(0, 0, k_Size, k_Size), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            Object.DestroyImmediate(rt);
            return tex;
        }

        static void SetupLight()
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.6f, 0.6f, 0.6f);
            var l = new GameObject("Light").AddComponent<Light>();
            l.type = LightType.Directional;
            l.transform.rotation = Quaternion.Euler(40f, -30f, 0f);
            l.intensity = 1f;
            l.shadows = LightShadows.None;
        }

        /// <summary>Renders the scene from <paramref name="lookFrom"/> direction offset at the target.</summary>
        static Texture2D Capture(Vector3 target, Vector3 camOffsetDir, float orthoOrDist, bool ortho)
        {
            var cam = new GameObject("Camera").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.25f, 0.25f, 0.28f);
            cam.nearClipPlane = 0.1f; cam.farClipPlane = 1000f;
            cam.orthographic = ortho;
            if (ortho) cam.orthographicSize = orthoOrDist;
            cam.transform.position = target + camOffsetDir.normalized * 300f;
            cam.transform.LookAt(target);
            var rt = new RenderTexture(k_Size, k_Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, false, false);
            tex.ReadPixels(new Rect(0, 0, k_Size, k_Size), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            Object.DestroyImmediate(rt);
            return tex;
        }
    }
}
