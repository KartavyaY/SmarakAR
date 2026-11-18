using System.IO;
using Smarak.AR;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Smarak.Editor
{
    /// <summary>
    /// Headless renders of the Taj under each TimeOfDay preset (plus the authored "Live" look), on a warm desk-coloured
    /// backdrop, with the preset's sky tint composited over the backdrop only (where nothing was drawn), the way the
    /// far-away tint canvas sits behind the Taj on device.
    /// Light intensity, shadow settings and ambient come from the real scene's Directional Light. Never saves anything.
    ///
    /// Batchmode (needs a GPU, so no -nographics; Unity must be closed):
    ///   -executeMethod Smarak.Editor.TimeOfDayRenderCheck.Run   (output dir via env SMARAK_RENDER_DIR)
    /// </summary>
    public static class TimeOfDayRenderCheck
    {
        const string k_ScenePath = "Assets/Scenes/SampleScene.unity";
        const string k_PrefabPath = "Assets/Prefabs/Monument.prefab";
        const int k_Size = 900;
        static readonly Color k_Desk = new Color(0.62f, 0.56f, 0.47f); // same backdrop as HudRenderCheck

        public static void Run()
        {
            var dir = System.Environment.GetEnvironmentVariable("SMARAK_RENDER_DIR") ?? "/private/tmp";
            Directory.CreateDirectory(dir);
            var log = new System.Text.StringBuilder("[TimeOfDayRender]\n");
            var ok = true;
            try
            {
                EditorSceneManager.OpenScene(k_ScenePath, OpenSceneMode.Single);
                Light src = null;
                foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (l.type == LightType.Directional) src = l;
                if (src == null) throw new System.Exception("no Directional Light in scene");
                var tod = src.GetComponent<TimeOfDay>();
                log.AppendLine($"scene light: intensity {src.intensity}, rot {src.transform.eulerAngles}, TimeOfDay {(tod != null ? "present" : "MISSING")}");
                if (tod == null) ok = false;
                var baseIntensity = src.intensity;
                var baseRot = src.transform.eulerAngles;
                var baseColour = src.useColorTemperature ? Mathf.CorrelatedColorTemperatureToRGB(src.colorTemperature) * src.color : src.color;
                var bias = src.shadowBias; var normalBias = src.shadowNormalBias;
                var sky = RenderSettings.ambientSkyColor; var eq = RenderSettings.ambientEquatorColor; var gr = RenderSettings.ambientGroundColor;

                foreach (TimeOfDay.Preset p in System.Enum.GetValues(typeof(TimeOfDay.Preset)))
                {
                    Vector2 sun; Color colour, s, e, g, tint; float k;
                    if (!TimeOfDay.GetPreset(p, out sun, out colour, out k, out s, out e, out g, out tint))
                    {
                        sun = new Vector2(baseRot.x, baseRot.y); colour = baseColour; k = 1f;
                        s = sky; e = eq; g = gr; tint = Color.clear;
                    }
                    var path = Path.Combine(dir, $"tod_{(int)p}_{p}.png");
                    RenderOne(sun, colour, baseIntensity * k, bias, normalBias, s, e, g, tint, path);
                    log.AppendLine($"wrote {path} (sun {sun}, intensity x{k}, tint a {tint.a:0.00})");
                }
            }
            catch (System.Exception ex)
            {
                log.AppendLine("EXCEPTION " + ex);
                ok = false;
            }
            log.AppendLine(ok ? "OK (nothing saved)" : "FAIL");
            Debug.Log(log.ToString());
            if (Application.isBatchMode)
                EditorApplication.Exit(ok ? 0 : 1);
        }

        static void RenderOne(Vector2 sun, Color colour, float intensity, float bias, float normalBias,
                              Color sky, Color eq, Color ground, Color tint, string path)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.ambientSkyColor = sky; RenderSettings.ambientEquatorColor = eq; RenderSettings.ambientGroundColor = ground;
            RenderSettings.ambientProbe = LightEstimator.TrilightProbe(sky, eq, ground); // what the device gets at runtime
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = null;

            var light = new GameObject("Sun").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(sun.x, sun.y, 0f);
            light.color = colour;
            light.useColorTemperature = false;
            light.intensity = intensity;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.6f; // the HUD's default
            light.shadowBias = bias; light.shadowNormalBias = normalBias;

            var taj = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(k_PrefabPath));
            taj.transform.position = Vector3.zero;
            taj.transform.localScale = Vector3.one / 300f;

            var cam = new GameObject("Camera").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(k_Desk.r, k_Desk.g, k_Desk.b, 0f); // alpha 0 marks the backdrop
            cam.fieldOfView = 60f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 20f;
            var target = new Vector3(0f, 0.06f, 0f);
            cam.transform.position = target - Quaternion.Euler(35f, 20f, 0f) * Vector3.forward * 0.8f;
            cam.transform.LookAt(target);

            var rt = new RenderTexture(k_Size, k_Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, k_Size, k_Size), 0, 0);
            RenderTexture.active = null;
            cam.targetTexture = null;
            Object.DestroyImmediate(rt);

            // The sky tint: alpha blend over the backdrop only. Opaque Taj pixels have alpha 1; the shadow catcher keeps
            // the destination alpha (Blend ... Zero One), so its shadow is tinted like the floor under it, as on device.
            var px = tex.GetPixels();
            for (var i = 0; i < px.Length; i++)
            {
                var a = px[i].a;
                // Linear-space blend, as the UI does on device in this Linear project (gamma lerp would look darker).
                var c = tint.a > 0f
                    ? Color.Lerp(px[i].linear, new Color(tint.r, tint.g, tint.b).linear, tint.a * (1f - a)).gamma
                    : px[i];
                c.a = 1f;
                px[i] = c;
            }
            tex.SetPixels(px);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
    }
}
