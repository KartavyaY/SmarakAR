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
            // Ambient mode is Skybox, where RenderSettings.ambientIntensity does not reach URP at runtime,
            // so scale the ambient probe instead.
            m_BaseProbe = RenderSettings.ambientProbe;
            m_BaseKelvin = m_Light.colorTemperature;
            m_BaseUseKelvin = m_Light.useColorTemperature;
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

            m_CameraManager.requestedLightEstimation = k_Requested;
            m_CameraManager.frameReceived += OnFrameReceived;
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
                m_CameraManager.requestedLightEstimation = k_Requested;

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
