using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Smarak.Editor
{
    /// <summary>
    /// Headless proof that the shadow catcher works. Builds a temporary in-memory scene (the real
    /// scene's light, a ground quad on the AR plane material, the Monument at 1:300) and renders PNGs
    /// for each case. Run WITHOUT -nographics:
    /// -executeMethod Smarak.Editor.ShadowRenderCheck.Run -logFile ... (output dir via env SMARAK_RENDER_DIR)
    /// </summary>
    public static class ShadowRenderCheck
    {
        const string k_ScenePath = "Assets/Scenes/SampleScene.unity";
        const string k_PrefabPath = "Assets/Prefabs/Monument.prefab";
        const string k_PlaneMaterialPath = "Assets/MobileARTemplateAssets/Materials/ShadowReceiver.mat";
        const int k_Size = 900;
        const string k_OcclusionMaterialGuid = "b1c0a3539eb5c4008ac8cbe31431cb49";
        // Catcher sits at 1 model unit = 1/300 m at the 1:300 test scale; planes 1 mm above it.
        const float k_PlaneAboveCatcher = 1f / 300f + 0.001f;

        struct Case
        {
            public string name;
            public bool ground, catcher;
            public float planeAlpha;
            public float? shadowAlpha;
            public bool taj;
            public float? catcherStrength;
            public float groundY;
            public bool occlusion;
        }

        public static void Run()
        {
            var dir = System.Environment.GetEnvironmentVariable("SMARAK_RENDER_DIR") ?? "/private/tmp";
            Directory.CreateDirectory(dir);
            var log = new System.Text.StringBuilder("[ShadowRender]\n");

            // Pull the real light settings, then work in a throwaway scene.
            EditorSceneManager.OpenScene(k_ScenePath, OpenSceneMode.Single);
            Light src = null;
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) src = l;
            var rot = src.transform.rotation;
            var shadows = src.shadows;
            var intensity = src.intensity;
            var strength = src.shadowStrength;
            var bias = src.shadowBias;
            var normalBias = src.shadowNormalBias;
            log.AppendLine($"scene light rot {rot.eulerAngles} shadows {shadows} intensity {intensity}");

            var originalDefaultPipeline = GraphicsSettings.defaultRenderPipeline;
            var originalQualityPipeline = QualitySettings.renderPipeline;
            var pipeline = GraphicsSettings.currentRenderPipeline;
            log.AppendLine($"current pipeline: {(pipeline != null ? pipeline.name : "NONE (built-in!)")}; quality level {QualitySettings.GetQualityLevel()}");
            if (pipeline == null || pipeline.name != "URP-Performant")
            {
                var guid = AssetDatabase.FindAssets("URP-Performant t:RenderPipelineAsset");
                foreach (var g in guid)
                {
                    var p = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(g));
                    if (p != null && p.name == "URP-Performant") { QualitySettings.renderPipeline = p; GraphicsSettings.defaultRenderPipeline = p; }
                }
                pipeline = GraphicsSettings.currentRenderPipeline;
                log.AppendLine($"forced pipeline: {(pipeline != null ? pipeline.name : "NONE")}");
            }

            var cases = new[]
            {
                new Case { name = "1_planes_visible",       ground = true,  catcher = true,  planeAlpha = 1f, taj = true },
                new Case { name = "2_planes_hidden",        ground = true,  catcher = true,  planeAlpha = 0f, taj = true },
                new Case { name = "3_no_ground_desk",       ground = false, catcher = true,  planeAlpha = 0f, taj = true },
                // A/B: catcher off, plane material as saved (_ShadowAlpha 0) vs forced back to 0.85.
                new Case { name = "4_AB_catcher_off_saved", ground = true,  catcher = false, planeAlpha = 1f, taj = true },
                new Case { name = "5_AB_catcher_off_0.85",  ground = true,  catcher = false, planeAlpha = 1f, shadowAlpha = 0.85f, taj = true },
                new Case { name = "6_dbg_catcher_str0",     ground = true,  catcher = true,  planeAlpha = 1f, catcherStrength = 0f, taj = true },
                // Plane 1 mm above the catcher: with the old occlusion material (ColorMask 0, ZWrite on) the
                // catcher is depth-rejected; without it the catcher shows.
                new Case { name = "8_occlusion_BEFORE_fix",  ground = true,  catcher = true,  planeAlpha = 0f, groundY = k_PlaneAboveCatcher, occlusion = true,  taj = true },
                new Case { name = "9_occlusion_AFTER_fix",   ground = true,  catcher = true,  planeAlpha = 0f, groundY = k_PlaneAboveCatcher, occlusion = false, taj = true },
                new Case { name = "7_dbg_desk_catcher_off", ground = false, catcher = false, planeAlpha = 0f, taj = true },
            };

            // Warm-up render: the first frame in a fresh editor session can draw before assets are resident.
            Render(cases[0], rot, shadows, intensity, strength, bias, normalBias, out var warm);
            Object.DestroyImmediate(warm);

            foreach (var c in cases)
            {
                var withTaj = Render(c, rot, shadows, intensity, strength, bias, normalBias, out var texA);
                var noTajCase = c; noTajCase.taj = false;
                Render(noTajCase, rot, shadows, intensity, strength, bias, normalBias, out var texB);
                var path = Path.Combine(dir, c.name + ".png");
                File.WriteAllBytes(path, texA.EncodeToPNG());

                // Pixels that got darker than the same scene without the Taj, and are not Taj-coloured.
                int dark = 0, pink = 0, total = 0;
                var a = texA.GetPixels32(); var b = texB.GetPixels32();
                for (var i = 0; i < a.Length; i++)
                {
                    var la = Lum(a[i]); var lb = Lum(b[i]);
                    total++;
                    if (lb - la > 0.04f) dark++;
                    if (a[i].r > 200 && a[i].g < 60 && a[i].b > 200) pink++;
                }
                var samples = "";
                foreach (var pt in new[] { new Vector2Int(100, 800), new Vector2Int(215, 490), new Vector2Int(222, 310), new Vector2Int(450, 530), new Vector2Int(540, 640) })
                { var px = texA.GetPixel(pt.x, pt.y); samples += $" ({pt.x},{pt.y})={px.r:0.00},{px.g:0.00},{px.b:0.00}"; }
                log.AppendLine($"  samples:{samples}");
                log.AppendLine($"{c.name}: {path}  darkened-vs-no-taj {dark} px ({100f * dark / total:0.00}%), magenta px {pink}");
                Object.DestroyImmediate(texA); Object.DestroyImmediate(texB);
            }

            GraphicsSettings.defaultRenderPipeline = originalDefaultPipeline;
            QualitySettings.renderPipeline = originalQualityPipeline;
            Debug.Log(log.ToString());
        }

        static float Lum(Color32 c) => (0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b) / 255f;

        static bool Render(Case c, Quaternion rot, LightShadows shadows, float intensity, float strength,
                           float bias, float normalBias, out Texture2D tex)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Skybox; // matches the real scene
            RenderSettings.ambientIntensity = 1f;

            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = rot;
            light.shadows = shadows;
            light.intensity = intensity;
            light.shadowStrength = strength;
            light.shadowBias = bias;
            light.shadowNormalBias = normalBias;

            if (c.ground)
            {
                var mat = new Material(AssetDatabase.LoadAssetAtPath<Material>(k_PlaneMaterialPath));
                mat.SetFloat("_PlaneAlpha", c.planeAlpha);
                if (c.shadowAlpha.HasValue) mat.SetFloat("_ShadowAlpha", c.shadowAlpha.Value);
                var g = GameObject.CreatePrimitive(PrimitiveType.Quad);
                g.name = "Ground";
                Object.DestroyImmediate(g.GetComponent<MeshCollider>());
                g.transform.position = new Vector3(0, c.groundY, 0);
                g.transform.rotation = Quaternion.Euler(90, 0, 0);
                g.transform.localScale = new Vector3(2f, 2f, 1f);
                var gr = g.GetComponent<MeshRenderer>();
                if (c.occlusion)
                {
                    // Reproduce the pre-fix plane prefab: slot 1 re-draws the quad with the occlusion material.
                    var occ = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(k_OcclusionMaterialGuid));
                    gr.sharedMaterials = new[] { mat, occ };
                }
                else
                    gr.sharedMaterial = mat;
            }
            else
            {
                // Bare desk: mid-grey unlit, does not receive shadows, so the catcher is the only shadow.
                var desk = GameObject.CreatePrimitive(PrimitiveType.Quad);
                desk.name = "Desk";
                Object.DestroyImmediate(desk.GetComponent<MeshCollider>());
                desk.transform.position = new Vector3(0, -0.0005f, 0);
                desk.transform.rotation = Quaternion.Euler(90, 0, 0);
                desk.transform.localScale = new Vector3(2f, 2f, 1f);
                var dm = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                dm.SetColor("_BaseColor", new Color(0.5f, 0.5f, 0.5f));
                var r = desk.GetComponent<MeshRenderer>();
                r.sharedMaterial = dm;
                r.receiveShadows = false;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }

            if (c.taj)
            {
                var taj = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(k_PrefabPath));
                taj.transform.position = Vector3.zero;
                taj.transform.localScale = Vector3.one / 300f;
                foreach (var r in taj.GetComponentsInChildren<Renderer>())
                {
                    if (r.name != "ShadowCatcher") continue;
                    if (!c.catcher) r.enabled = false;
                    else if (c.catcherStrength.HasValue)
                    {
                        var m = new Material(r.sharedMaterial);
                        m.SetFloat("_ShadowStrength", c.catcherStrength.Value);
                        r.sharedMaterial = m;
                    }
                }
            }

            var camGo = new GameObject("Camera");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.5f, 0.5f, 0.5f);
            cam.fieldOfView = 60f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 20f;
            var target = new Vector3(0f, 0.06f, 0f);
            var back = Quaternion.Euler(35f, 20f, 0f) * Vector3.back; // look down 35 degrees
            cam.transform.position = target - Quaternion.Euler(35f, 20f, 0f) * Vector3.forward * 0.8f;
            cam.transform.LookAt(target);

            var rt = new RenderTexture(k_Size, k_Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            tex = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, false, false);
            tex.ReadPixels(new Rect(0, 0, k_Size, k_Size), 0, 0);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = null;
            Object.DestroyImmediate(rt);
            return true;
        }
    }
}
