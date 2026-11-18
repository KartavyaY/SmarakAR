using System.Collections.Generic;
using System.Linq;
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
            // Shadow fix harness: Shadows slider state and a custom camera.
            public float? lightStrength;
            public LightShadows? lightShadows;
            public Quaternion? lightRot;
            public Vector3? camTarget;
            public float camDistance, camFov;
            public Vector3 camDir;
            public System.Action extra; // adds objects after the Taj (harness only)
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

        // ---- Shadow fix harness (Shadows slider drives Light.shadowStrength) ---------------------------------

        struct Pose { public Vector3 pos; public Quaternion rot; public float fov; }

        static Pose CamPose(Vector3 target, Vector3 dir, float dist, float fov)
        {
            var pos = target + dir.normalized * dist;
            return new Pose { pos = pos, rot = Quaternion.LookRotation(target - pos, Vector3.up), fov = fov };
        }

        static Vector2 Project(Pose p, Vector3 world)
        {
            var view = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(p.pos, p.rot, Vector3.one).inverse;
            var proj = Matrix4x4.Perspective(p.fov, 1f, 0.05f, 20f);
            var clip = proj * view * new Vector4(world.x, world.y, world.z, 1f);
            return new Vector2((clip.x / clip.w * 0.5f + 0.5f) * k_Size, (clip.y / clip.w * 0.5f + 0.5f) * k_Size);
        }

        static float MaxDarkness(Texture2D lit, Texture2D shadowed, Vector2 centre, int radius)
        {
            var best = 0f;
            for (var y = -radius; y <= radius; y++)
                for (var x = -radius; x <= radius; x++)
                {
                    var px = Mathf.Clamp(Mathf.RoundToInt(centre.x) + x, 0, k_Size - 1);
                    var py = Mathf.Clamp(Mathf.RoundToInt(centre.y) + y, 0, k_Size - 1);
                    var l = Lum(lit.GetPixel(px, py)); var sh = Lum(shadowed.GetPixel(px, py));
                    if (l > 0.02f) best = Mathf.Max(best, 1f - sh / l);
                }
            return best;
        }

        /// <summary>
        /// Calibrates the catcher's fixed _ShadowStrength (k): a minaret shadow falling half on the Lit plinth top and half on
        /// the floor (catcher over a bare grey desk), measured as umbra darkness (1 - shadowed/unshadowed luminance) at
        /// slider values 0.6 and 1.0. With K_OVERRIDE unset the material's current value is used (verification);
        /// SMARAK_K=1 gives the raw ratio.
        /// </summary>
        public static void RunShadowFix()
        {
            var dir = System.Environment.GetEnvironmentVariable("SMARAK_RENDER_DIR") ?? "/private/tmp";
            Directory.CreateDirectory(dir);
            var kEnv = System.Environment.GetEnvironmentVariable("SMARAK_K");
            float? kOverride = string.IsNullOrEmpty(kEnv) ? (float?)null : float.Parse(kEnv, System.Globalization.CultureInfo.InvariantCulture);
            var log = new System.Text.StringBuilder("[ShadowFix]\n");

            EditorSceneManager.OpenScene(k_ScenePath, OpenSceneMode.Single);
            Light src = null;
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) src = l;
            var rot = src.transform.rotation; var shadows = src.shadows; var intensity = src.intensity;
            var bias = src.shadowBias; var normalBias = src.shadowNormalBias;
            log.AppendLine($"scene light euler {rot.eulerAngles} shadows {shadows} intensity {intensity} bias {bias} normalBias {normalBias}; sceneStrength {src.shadowStrength}");
            var catcherMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Shaders/ShadowCatcher.mat");
            log.AppendLine($"ShadowCatcher.mat _ShadowStrength (k) {catcherMat.GetFloat("_ShadowStrength")}; override {(kOverride.HasValue ? kOverride.Value.ToString() : "none")}");

            var originalDefault = GraphicsSettings.defaultRenderPipeline;
            var originalQuality = QualitySettings.renderPipeline;
            foreach (var g in AssetDatabase.FindAssets("URP-Performant t:RenderPipelineAsset"))
            {
                var p = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(g));
                if (p != null && p.name == "URP-Performant") { QualitySettings.renderPipeline = p; GraphicsSettings.defaultRenderPipeline = p; }
            }

            // Warm-up.
            Render(new Case { name = "w", ground = false, catcher = true, taj = true }, rot, shadows, intensity, 1f, bias, normalBias, out var warm);
            Object.DestroyImmediate(warm);

            // ---- 1. Calibration geometry: light yaw 90 so the shadow runs +x from the +x,+z minaret over the plinth edge.
            var calRot = Quaternion.Euler(75f, 90f, 0f);
            var minaret = new Vector3(54.1f, 0f, 54.0f) / 300f;
            var target = new Vector3(61f, 8f, 54f) / 300f;
            var camDir = new Vector3(0.7f, 0.8f, 0.3f);
            var pose = CamPose(target, camDir, 0.16f, 30f);
            Vector3 U(float x, float y, float z) => new Vector3(x, y, z) / 300f;
            var plinthPts = new[] { U(56.5f, 12.7f, 54f), U(57.5f, 12.7f, 54f), U(58.5f, 12.7f, 54f) };
            var floorPts = new[] { U(63f, 0f, 54f), U(65f, 0f, 54f), U(67f, 0f, 54f) };
            foreach (var strengthValue in new[] { 0.6f, 1.0f })
            {
                Case Make(bool shadowsOn) => new Case
                {
                    name = "cal", ground = false, catcher = shadowsOn, taj = true, lightStrength = strengthValue,
                    lightShadows = shadowsOn ? LightShadows.Soft : LightShadows.None, lightRot = calRot,
                    catcherStrength = kOverride, camTarget = target, camDistance = 0.16f, camFov = 30f, camDir = camDir,
                };
                Render(Make(true), rot, shadows, intensity, strengthValue, bias, normalBias, out var shadowed);
                Render(Make(false), rot, shadows, intensity, strengthValue, bias, normalBias, out var lit);
                File.WriteAllBytes(Path.Combine(dir, $"calib_s{strengthValue:0.0}.png"), shadowed.EncodeToPNG());
                var dp = plinthPts.Max(pt => MaxDarkness(lit, shadowed, Project(pose, pt), 6));
                var df = floorPts.Max(pt => MaxDarkness(lit, shadowed, Project(pose, pt), 6));
                log.AppendLine($"s={strengthValue:0.0}: plinth-top (Lit) umbra darkness {dp:0.000}, floor (catcher, k={(kOverride ?? catcherMat.GetFloat("_ShadowStrength")):0.00}) {df:0.000}, " +
                               $"diff {df - dp:+0.000;-0.000}, k needed from this sample = {(kOverride ?? catcherMat.GetFloat("_ShadowStrength")) * dp / Mathf.Max(df, 1e-4f):0.000}");
                Object.DestroyImmediate(shadowed); Object.DestroyImmediate(lit);
            }

            // ---- 2. Cases 1-3 and slider 0, at the scene's (near-overhead) light and slider 0.6.
            var s06 = 0.6f;
            var cases = new[]
            {
                new Case { name = "1_planes_visible", ground = true,  catcher = true,  planeAlpha = 1f, taj = true, lightStrength = s06, catcherStrength = kOverride },
                new Case { name = "2_planes_hidden",  ground = true,  catcher = true,  planeAlpha = 0f, taj = true, lightStrength = s06, catcherStrength = kOverride },
                new Case { name = "3_no_ground_desk", ground = false, catcher = true,  planeAlpha = 0f, taj = true, lightStrength = s06, catcherStrength = kOverride },
                // Slider 0: light.shadowStrength 0 AND shadows None, catcher renderer off.
                new Case { name = "4_slider0_planes_hidden", ground = true, catcher = false, planeAlpha = 0f, taj = true, lightStrength = 0f, lightShadows = LightShadows.None },
                new Case { name = "5_slider0_desk",          ground = false, catcher = false, planeAlpha = 0f, taj = true, lightStrength = 0f, lightShadows = LightShadows.None },
                // Slider 1.0 for contrast.
                new Case { name = "6_slider1_desk", ground = false, catcher = true, planeAlpha = 0f, taj = true, lightStrength = 1f, catcherStrength = kOverride },
            };
            foreach (var c in cases)
            {
                Render(c, rot, shadows, intensity, 1f, bias, normalBias, out var tex);
                var path = Path.Combine(dir, c.name + ".png");
                File.WriteAllBytes(path, tex.EncodeToPNG());
                log.AppendLine(path);
                Object.DestroyImmediate(tex);
            }

            // ---- 3. Bias check: close-ups of plinth and roof platform at the scene light, slider 1.0 (worst case).
            foreach (var (name, tgt, d, dist) in new[] {
                ("bias_roof_platform", new Vector3(0f, 34f, 0f) / 300f, new Vector3(0.6f, 0.9f, -0.5f), 0.32f),
                ("bias_plinth_minaret", new Vector3(45f, 10f, -45f) / 300f, new Vector3(0.2f, 0.9f, -0.6f), 0.28f) })
            {
                var c = new Case { name = name, ground = false, catcher = true, taj = true, lightStrength = 1f, catcherStrength = kOverride,
                                   camTarget = tgt, camDistance = dist, camFov = 35f, camDir = d };
                Render(c, rot, shadows, intensity, 1f, bias, normalBias, out var tex);
                var path = Path.Combine(dir, name + ".png");
                File.WriteAllBytes(path, tex.EncodeToPNG());
                log.AppendLine(path);
                Object.DestroyImmediate(tex);
            }

            GraphicsSettings.defaultRenderPipeline = originalDefault;
            QualitySettings.renderPipeline = originalQuality;
            Debug.Log(log.ToString());
            EditorApplication.Exit(0);
        }

        /// <summary>
        /// Wall brightness check at a user-like 3/4 view (1:300, camera 0.6 m, looking down ~35 degrees).
        /// SMARAK_MODE=before: the scene as it was (its baked probe); after: the scene's current RenderSettings through
        /// LightEstimator.ComputeBaseProbe (what the device uses at neutral light); diag: probe conventions.
        /// SMARAK_ROT=x,y overrides the light rotation. Brightness = mean sRGB luminance of a 9x9 patch.
        /// </summary>
        public static void RunDarkWalls()
        {
            var dir = System.Environment.GetEnvironmentVariable("SMARAK_RENDER_DIR") ?? "/private/tmp";
            Directory.CreateDirectory(dir);
            var mode = System.Environment.GetEnvironmentVariable("SMARAK_MODE") ?? "after";
            var log = new System.Text.StringBuilder($"[DarkWalls {mode}]\n");

            EditorSceneManager.OpenScene(System.Environment.GetEnvironmentVariable("SMARAK_SCENE") ?? k_ScenePath, OpenSceneMode.Single);
            Light src = null;
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) src = l;
            var rot = src.transform.rotation; var shadows = src.shadows; var intensity = src.intensity;
            var bias = src.shadowBias; var normalBias = src.shadowNormalBias;
            var envAmb = System.Environment.GetEnvironmentVariable("SMARAK_AMB"); // "sky,equator,ground" grey levels, warm tint
            if (!string.IsNullOrEmpty(envAmb))
            {
                var v = envAmb.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                Color Warm(float g) => new Color(g, g * 0.98f, g * 0.93f);
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = Warm(v[0]); RenderSettings.ambientEquatorColor = Warm(v[1]); RenderSettings.ambientGroundColor = Warm(v[2]);
            }
            var sceneProbe = RenderSettings.ambientProbe;
            var amMode = RenderSettings.ambientMode;
            var sky = RenderSettings.ambientSkyColor; var eq = RenderSettings.ambientEquatorColor; var gr = RenderSettings.ambientGroundColor;
            var flat = RenderSettings.ambientLight; var amInt = RenderSettings.ambientIntensity;
            var computed = Smarak.AR.LightEstimator.ComputeBaseProbe();
            log.AppendLine($"scene ambient mode {amMode} sky {sky} eq {eq} ground {gr} flat {flat} intensity {amInt}; light euler {rot.eulerAngles}; colour space {QualitySettings.activeColorSpace}");
            var envRot = System.Environment.GetEnvironmentVariable("SMARAK_ROT");
            if (!string.IsNullOrEmpty(envRot))
            {
                var parts = envRot.Split(',');
                rot = Quaternion.Euler(float.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), 0f);
                log.AppendLine($"light rotation override {rot.eulerAngles}");
            }

            var dirs = new[] { Vector3.up, Vector3.right, Vector3.forward, Vector3.down };
            var unityCols = new Color[4]; var mineCols = new Color[4]; var sceneCols = new Color[4];
            sceneProbe.Evaluate(dirs, sceneCols); computed.Evaluate(dirs, mineCols);
            log.AppendLine("probe at up/right/forward/down: scene " + string.Join(" ", sceneCols.Select(c => c.grayscale.ToString("0.000"))) +
                           " | computed " + string.Join(" ", mineCols.Select(c => c.grayscale.ToString("0.000"))));

            var originalDefault = GraphicsSettings.defaultRenderPipeline; var originalQuality = QualitySettings.renderPipeline;
            foreach (var g in AssetDatabase.FindAssets("URP-Performant t:RenderPipelineAsset"))
            {
                var p = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(g));
                if (p != null && p.name == "URP-Performant") { QualitySettings.renderPipeline = p; GraphicsSettings.defaultRenderPipeline = p; }
            }
            // No environment reflection: the device has no baked reflection data, so tune on diffuse ambient alone.
            var black = new Cubemap(16, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            for (var f = 0; f < 6; f++) black.SetPixels(new Color[16 * 16], (CubemapFace)f);
            black.Apply();
            void NoReflection() { RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom; RenderSettings.customReflectionTexture = black; }
            if (mode == "before") s_Ambient = () => { RenderSettings.ambientProbe = sceneProbe; NoReflection(); };
            else if (mode == "noprobe") s_Ambient = () => { RenderSettings.ambientProbe = new SphericalHarmonicsL2(); NoReflection(); }; // device hypothesis: no baked probe
            else s_Ambient = () => { RenderSettings.ambientProbe = computed; NoReflection(); };

            Render(new Case { name = "w", ground = false, catcher = true, taj = true }, rot, shadows, intensity, 1f, bias, normalBias, out var warm);
            Object.DestroyImmediate(warm);

            // User-like view from the (+x, -z) corner: sees the -z faces (sunlit by a yaw-30 light) and the +x faces (turned away).
            var target = new Vector3(0f, 0.08f, 0f);
            var camDir = new Vector3(0.6f, 0.55f, -0.8f);
            var pose = CamPose(target, camDir, 0.6f, 45f);
            Vector3 U(float x, float y, float z) => new Vector3(x, y, z) / 300f;
            var samples = new[]
            {
                ("tomb wall sunlit (-z)", U(-20f, 15f, -30.4f)), ("tomb wall away (+x)", U(30.4f, 15f, -20f)),
                ("plinth side sunlit (-z)", U(20f, 11.8f, -59.2f)), ("plinth side away (+x)", U(59.2f, 11.8f, -20f)),
                ("minaret shaft (front)", U(54.1f - 1.5f, 30f, -54.0f - 1.5f)),
            };
            foreach (var s in new[] { 0f, 0.6f, 1.0f })
            {
                var c = new Case { name = "dw", ground = false, catcher = s > 0f, taj = true, lightStrength = s,
                                   lightShadows = s > 0f ? LightShadows.Soft : LightShadows.None, lightRot = rot,
                                   camTarget = target, camDistance = 0.6f, camFov = 45f, camDir = camDir };
                Render(c, rot, shadows, intensity, s, bias, normalBias, out var tex);
                var path = Path.Combine(dir, $"{mode}_shadows{s:0.0}.png");
                File.WriteAllBytes(path, tex.EncodeToPNG());
                var line = $"shadows {s:0.0}: {path}\n   ";
                foreach (var (label, pt) in samples)
                {
                    var sp = Project(pose, pt); var sum = 0f; var n = 0;
                    for (var y = -4; y <= 4; y++) for (var x = -4; x <= 4; x++)
                    { sum += Lum(tex.GetPixel(Mathf.Clamp((int)sp.x + x, 0, k_Size - 1), Mathf.Clamp((int)sp.y + y, 0, k_Size - 1))); n++; }
                    line += $" {label}={sum / n:0.000}@({sp.x:0},{sp.y:0});";
                }
                log.AppendLine(line);
                Object.DestroyImmediate(tex);
            }
            // Clean wall test: a marble cube (Material.001), nothing else, so only N.L and ambient decide the faces.
            // Face -z is turned to the sun (yaw 30, N.L ~0.41 at 62 degrees), face +x is turned away (ambient only).
            {
                var cubeTarget = new Vector3(0f, 0.05f, 0f); var cubeDir = new Vector3(0.6f, 0.35f, -0.8f);
                var cubePose = CamPose(cubeTarget, cubeDir, 0.35f, 30f);
                var marble = AssetDatabase.LoadAssetAtPath<Material>("Assets/Models/Taj/Materials/Material.001.mat");
                var cc = new Case { name = "cube", ground = false, catcher = false, taj = false, lightStrength = 0f, lightShadows = LightShadows.None, lightRot = rot,
                                    camTarget = cubeTarget, camDistance = 0.35f, camFov = 30f, camDir = cubeDir,
                                    extra = () => { var cube = GameObject.CreatePrimitive(PrimitiveType.Cube); cube.transform.position = cubeTarget; cube.transform.localScale = Vector3.one * 0.1f; cube.GetComponent<Renderer>().sharedMaterial = marble; } };
                Render(cc, rot, shadows, intensity, 0f, bias, normalBias, out var ctex);
                File.WriteAllBytes(Path.Combine(dir, $"{mode}_cube.png"), ctex.EncodeToPNG());
                float Patch(Vector3 w) { var sp = Project(cubePose, w); var sum = 0f; var n = 0; for (var y = -5; y <= 5; y++) for (var x = -5; x <= 5; x++) { sum += Lum(ctex.GetPixel((int)sp.x + x, (int)sp.y + y)); n++; } return sum / n; }
                var sun = Patch(cubeTarget + new Vector3(0f, 0f, -0.05f)); var away = Patch(cubeTarget + new Vector3(0.05f, 0f, 0f)); var top = Patch(cubeTarget + new Vector3(0f, 0.05f, 0f));
                log.AppendLine($"CUBE faces (sRGB luminance): sunlit wall {sun:0.000}, shadow-side wall {away:0.000}, top {top:0.000}; shadow-side / sunlit = {away / sun:0.00}");
                Object.DestroyImmediate(ctex);
            }

            // Bias check at the final angle.
            foreach (var (name, tgt, d, dist) in new[] {
                ("bias_roof_platform", new Vector3(0f, 34f, 0f) / 300f, new Vector3(0.6f, 0.9f, -0.5f), 0.32f),
                ("bias_plinth_minaret", new Vector3(45f, 10f, -45f) / 300f, new Vector3(0.2f, 0.9f, -0.6f), 0.28f) })
            {
                var c = new Case { name = name, ground = false, catcher = true, taj = true, lightStrength = 1f, lightRot = rot, camTarget = tgt, camDistance = dist, camFov = 35f, camDir = d };
                Render(c, rot, shadows, intensity, 1f, bias, normalBias, out var tex);
                File.WriteAllBytes(Path.Combine(dir, $"{mode}_{name}.png"), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            s_Ambient = null;
            GraphicsSettings.defaultRenderPipeline = originalDefault; QualitySettings.renderPipeline = originalQuality;
            Debug.Log(log.ToString());
            EditorApplication.Exit(0);
        }

        static float Lum(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        static float Lum(Color32 c) => (0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b) / 255f;

        // Ambient applied after each NewScene (RunDarkWalls); null keeps the harness default (Skybox).
        static System.Action s_Ambient;

        static bool Render(Case c, Quaternion rot, LightShadows shadows, float intensity, float strength,
                           float bias, float normalBias, out Texture2D tex)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Skybox; // matches the real scene
            RenderSettings.ambientIntensity = 1f;
            s_Ambient?.Invoke();

            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = rot;
            light.shadows = shadows;
            light.intensity = intensity;
            light.shadowStrength = strength;
            light.shadowBias = bias;
            light.shadowNormalBias = normalBias;
            if (c.lightStrength.HasValue) light.shadowStrength = c.lightStrength.Value;
            if (c.lightShadows.HasValue) light.shadows = c.lightShadows.Value;
            if (c.lightRot.HasValue) light.transform.rotation = c.lightRot.Value;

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

            c.extra?.Invoke();

            var camGo = new GameObject("Camera");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.5f, 0.5f, 0.5f);
            cam.fieldOfView = 60f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 20f;
            var target = new Vector3(0f, 0.06f, 0f);
            cam.transform.position = target - Quaternion.Euler(35f, 20f, 0f) * Vector3.forward * 0.8f;
            if (c.camTarget.HasValue)
            {
                target = c.camTarget.Value;
                cam.transform.position = target + c.camDir.normalized * c.camDistance;
                cam.fieldOfView = c.camFov;
            }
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
