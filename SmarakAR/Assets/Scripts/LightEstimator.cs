using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace Smarak.AR
{
    /// <summary>
    /// Drives the scene's Directional Light from ARKit ambient light estimation: intensity and colour
    /// temperature only (world tracking gives no main-light direction, so the direction stays fixed).
    /// Everything is clamped to a narrow band around the authored look and smoothed, so a dim room
    /// never blacks out the monument and the light does not flicker.
    /// </summary>
    /// <remarks>
    /// Never writes the light's rotation, shadowStrength or shadow type: the HUD's Shadows slider owns the last two.
    /// Lives on the Directional Light. Added by Smarak > Build Day 5 Lighting (LightingBuilder).
    /// Estimation is requested from code in OnEnable, re-asserted in Update only if the requested flags
    /// differ, and also serialized on the ARCameraManager, because AR Foundation 6.7 has dropped
    /// serialized settings on the way to ARKit before.
    /// </remarks>
    [RequireComponent(typeof(Light))]
    public class LightEstimator : MonoBehaviour
    {
        // AR Foundation normalises lumens as lumens / 2000 (ARKit ambientIntensity is ~1000 when well
        // lit), so a normally lit room reads ~0.5. That maps to the authored intensity.
        const float k_NeutralBrightness = 0.5f;
        const float k_MinIntensityScale = 0.6f;
        const float k_MaxIntensityScale = 1.3f;
        const float k_MinAmbientScale = 0.6f;
        const float k_MaxAmbientScale = 1.3f;
        // Narrow: ARKit feeds are auto-white-balanced, so strong casts (3000 K) look wrong against the feed.
        const float k_MinKelvin = 4500f;
        const float k_MaxKelvin = 7500f;
        const float k_NeutralKelvin = 6500f;
        const float k_TimeConstant = 0.5f;
        const float k_TrilightLobe = 0.32f;

        const LightEstimation k_Requested = LightEstimation.AmbientIntensity | LightEstimation.AmbientColor;

        Light m_Light;
        ARCameraManager m_CameraManager;
        float m_BaseIntensity;
        UnityEngine.Rendering.SphericalHarmonicsL2 m_BaseProbe;
        float m_BaseKelvin;
        bool m_BaseUseKelvin;
        float m_TargetIntensityScale = 1f;
        float m_TargetAmbientScale = 1f;
        float m_TargetKelvin = k_NeutralKelvin;
        float m_Scale = 1f;
        float m_AmbientScale = 1f;
        float m_Kelvin = k_NeutralKelvin;
        bool m_HasKelvin;
        float? m_LastBrightness;
        float? m_LastKelvin;
        int m_FrameCount;

        /// <summary>Current smoothed ambient scale (TimeOfDay starts its blend from it when leaving Live).</summary>
        public float ambientScale => m_AmbientScale;

        /// <summary>How often Update had to re-assert the light-estimation request (PerfOverlay).</summary>
        public static int reassertCount { get; private set; }

        /// <summary>The request value read back just before the last re-assert (PerfOverlay).</summary>
        public static LightEstimation lastSeenRequest { get; private set; }

        /// <summary>One-line status for the HUD's debug line.</summary>
        public string debugInfo
        {
            get
            {
                if (m_CameraManager == null)
                    return "light: no ARCameraManager";
                return $"light req:{m_CameraManager.requestedLightEstimation} cur:{m_CameraManager.currentLightEstimation} " +
                       $"frames:{m_FrameCount} b:{Fmt(m_LastBrightness)} t:{Fmt(m_LastKelvin)}K " +
                       $"-> I:{(m_Light != null ? m_Light.intensity : 0f):0.00} T:{m_Kelvin:0}K";
            }
        }

        void Awake()
        {
            m_Light = GetComponent<Light>();
            m_BaseIntensity = m_Light.intensity;
            // Ambient mode is Trilight (set by LightingBuilder). The scene has no baked lighting data, so the
            // base probe is built from the ambient colours and the probe is scaled at runtime.
            m_BaseProbe = ComputeBaseProbe();
            m_BaseKelvin = m_Light.colorTemperature;
            m_BaseUseKelvin = m_Light.useColorTemperature;
        }

        /// <summary>
        /// The authored ambient as spherical harmonics. For Flat and Trilight ambient it is computed from the colours
        /// instead of trusting <c>RenderSettings.ambientProbe</c>, because a player may not have a probe baked for
        /// those modes (only Skybox ambient is baked into the scene's lighting data). Skybox/Custom use the stored probe.
        /// </summary>
        public static UnityEngine.Rendering.SphericalHarmonicsL2 ComputeBaseProbe()
        {
            var linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            Color C(Color c) => (linear ? c.linear : c) * RenderSettings.ambientIntensity;

            var probe = new UnityEngine.Rendering.SphericalHarmonicsL2();
            switch (RenderSettings.ambientMode)
            {
                case UnityEngine.Rendering.AmbientMode.Flat:
                    probe.AddAmbientLight(C(RenderSettings.ambientLight));
                    return probe;
                case UnityEngine.Rendering.AmbientMode.Trilight:
                    return TrilightProbe(RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor);
                default:
                    return RenderSettings.ambientProbe;
            }
        }

        /// <summary>
        /// Trilight ambient (gamma-space colours, as in the Lighting window) as spherical harmonics: equator everywhere,
        /// plus a lobe from above (sky - equator) and one from below (ground - equator). Also used by TimeOfDay.
        /// </summary>
        public static UnityEngine.Rendering.SphericalHarmonicsL2 TrilightProbe(Color sky, Color equator, Color ground)
        {
            var linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            Color C(Color c) => (linear ? c.linear : c) * RenderSettings.ambientIntensity;
            var probe = new UnityEngine.Rendering.SphericalHarmonicsL2();
            var eq = C(equator);
            probe.AddAmbientLight(eq);
            // A directional lobe peaks harder than Unity's own smooth trilight gradient; 0.32 matches Unity's
            // probe at up/side/down within ~0.02 (checked by ShadowRenderCheck.RunDarkWalls).
            probe.AddDirectionalLight(Vector3.up, C(sky) - eq, k_TrilightLobe);
            probe.AddDirectionalLight(Vector3.down, C(ground) - eq, k_TrilightLobe);
            return probe;
        }

        void OnEnable()
        {
            if (m_CameraManager == null)
                m_CameraManager = FindAnyObjectByType<ARCameraManager>(FindObjectsInactive.Include);
            if (m_CameraManager == null)
            {
                Debug.LogWarning("LightEstimator: no ARCameraManager in scene, light stays fixed.", this);
                return;
            }

            // Only write when it differs: TimeOfDay toggles this component, and each write reaches the ARKit subsystem.
            if (m_CameraManager.requestedLightEstimation != k_Requested)
                m_CameraManager.requestedLightEstimation = k_Requested;
            m_CameraManager.frameReceived += OnFrameReceived;

            // Restart from the authored look (TimeOfDay hands over there) and ease to the room from it.
            m_Scale = m_AmbientScale = 1f;
            m_Kelvin = k_NeutralKelvin;
        }

        void OnDisable()
        {
            if (m_CameraManager != null)
                m_CameraManager.frameReceived -= OnFrameReceived;

            // Back to the authored look.
            if (m_Light != null)
            {
                m_Light.intensity = m_BaseIntensity;
                m_Light.colorTemperature = m_BaseKelvin;
                m_Light.useColorTemperature = m_BaseUseKelvin;
            }
            RenderSettings.ambientProbe = m_BaseProbe;
        }

        void OnFrameReceived(ARCameraFrameEventArgs args)
        {
            m_FrameCount++;
            var data = args.lightEstimation;

            // Nullable: with no value keep whatever we had.
            if (data.averageBrightness.HasValue)
            {
                m_LastBrightness = data.averageBrightness.Value;
                var scale = data.averageBrightness.Value / k_NeutralBrightness;
                m_TargetIntensityScale = Mathf.Clamp(scale, k_MinIntensityScale, k_MaxIntensityScale);
                m_TargetAmbientScale = Mathf.Clamp(scale, k_MinAmbientScale, k_MaxAmbientScale);
            }

            if (data.averageColorTemperature.HasValue)
            {
                m_LastKelvin = data.averageColorTemperature.Value;
                m_TargetKelvin = Mathf.Clamp(data.averageColorTemperature.Value, k_MinKelvin, k_MaxKelvin);
                if (!m_HasKelvin)
                {
                    // First reading: jump to it instead of easing in from 6500 K.
                    m_Kelvin = m_TargetKelvin;
                    m_HasKelvin = true;
                }
            }
        }

        void Update()
        {
            // The setter only reaches the subsystem when enabled and running, and ARCameraManager
            // copies the subsystem value back into its field, so re-assert until it sticks.
            if (m_CameraManager != null && m_CameraManager.requestedLightEstimation != k_Requested)
            {
                lastSeenRequest = m_CameraManager.requestedLightEstimation;
                if (reassertCount == 0)
                    Debug.Log($"LightEstimator: request mismatch, want {k_Requested} got {lastSeenRequest}", this);
                m_CameraManager.requestedLightEstimation = k_Requested;
                reassertCount++;
            }

            // Frame-rate independent exponential smoothing.
            var t = 1f - Mathf.Exp(-Time.unscaledDeltaTime / k_TimeConstant);
            m_Scale = Mathf.Lerp(m_Scale, m_TargetIntensityScale, t);
            m_AmbientScale = Mathf.Lerp(m_AmbientScale, m_TargetAmbientScale, t);
            m_Kelvin = Mathf.Lerp(m_Kelvin, m_TargetKelvin, t);

            m_Light.intensity = m_BaseIntensity * m_Scale;
            RenderSettings.ambientProbe = m_BaseProbe * m_AmbientScale;

            if (m_HasKelvin)
            {
                m_Light.useColorTemperature = true;
                m_Light.colorTemperature = m_Kelvin;
            }
        }

        static string Fmt(float? v) => v.HasValue ? v.Value.ToString("0.00") : "-";
    }
}
