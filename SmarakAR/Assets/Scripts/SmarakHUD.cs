using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Interaction.Toolkit.Samples.ARStarterAssets;
using UnityEngine.XR.Templates.AR;

namespace Smarak.AR
{
    /// <summary>
    /// Stage A demo HUD: state-driven instruction text, reconstruction slider, Reset and
    /// plane-visibility buttons. Keeps one monument at a time: tap-to-place is paused while a
    /// monument exists and comes back after Reset.
    /// </summary>
    /// <remarks>Built and wired by Smarak > Build Demo HUD (HudBuilder); references are serialized.</remarks>
    public class SmarakHUD : MonoBehaviour
    {
        const string k_FindTable = "Point at the Smarak marker, or move over a table";
        const string k_TapToPlace = "Point at the Smarak marker, or tap the table";
        const string k_MarkerSeen = "Marker found, hold still\u2026";
        const string k_Interact = "Pinch to scale · twist to rotate · drag to move";

        [SerializeField] TMP_Text m_Instruction;
        [SerializeField] Slider m_Slider;
        [SerializeField] Button m_ResetButton;
        [SerializeField] Button m_PlanesButton;
        [SerializeField] TMP_Text m_PlanesLabel;
        [SerializeField] GameObject m_ControlsPanel;

        [SerializeField] ARPlaneManager m_PlaneManager;
        [SerializeField] ARInteractorSpawnTrigger m_SpawnTrigger;
        [SerializeField] ARTemplateMenuManager m_MenuManager;
        [Tooltip("Optional: drives the \"marker found\" instruction.")]
        [SerializeField] MarkerPlacer m_MarkerPlacer;

        static readonly int k_PlaneAlphaId = Shader.PropertyToID("_PlaneAlpha");
        const float k_PlaneFadeSeconds = 0.3f;

        MonumentLayers m_Monument;
        bool m_PlanesVisible = true;
        float m_PlaneAlpha = 1f;

        void OnEnable()
        {
            m_Slider.onValueChanged.AddListener(OnSlider);
            m_ResetButton.onClick.AddListener(OnReset);
            m_PlanesButton.onClick.AddListener(OnTogglePlanes);
        }

        void OnDisable()
        {
            m_Slider.onValueChanged.RemoveListener(OnSlider);
            m_ResetButton.onClick.RemoveListener(OnReset);
            m_PlanesButton.onClick.RemoveListener(OnTogglePlanes);
        }

        void Start()
        {
            m_Slider.SetValueWithoutNotify(1f);
            UpdatePlanesLabel();
        }

        void Update()
        {
            // Unity's null check also catches a monument destroyed by Reset or Delete.
            if (m_Monument == null)
            {
                var found = FindAnyObjectByType<MonumentLayers>();
                if (found != null)
                {
                    m_Monument = found;
                    m_Monument.SetProgress(m_Slider.value);
                }
            }

            var placed = m_Monument != null;
            var hasPlanes = m_PlaneManager != null && m_PlaneManager.trackables.count > 0;

            // One monument at a time.
            if (m_SpawnTrigger != null && m_SpawnTrigger.enabled == placed)
                m_SpawnTrigger.enabled = !placed;

            m_ControlsPanel.SetActive(placed);
            var markerSeen = m_MarkerPlacer != null && m_MarkerPlacer.state == MarkerPlacer.State.MarkerSeen;
            m_Instruction.text = placed ? k_Interact : markerSeen ? k_MarkerSeen : hasPlanes ? k_TapToPlace : k_FindTable;
            // Diagnostics: uncomment for untethered device tests (image-tracking + light-estimation status).
            // if (m_MarkerPlacer != null)
            //     m_Instruction.text += "\n<size=55%>" + m_MarkerPlacer.debugInfo + "</size>";
            // var lightEstimator = FindAnyObjectByType<LightEstimator>();
            // if (lightEstimator != null)
            //     m_Instruction.text += "\n<size=55%>" + lightEstimator.debugInfo + "</size>";
        }

        void OnSlider(float value)
        {
            if (m_Monument != null)
                m_Monument.SetProgress(value);
        }

        void OnReset()
        {
            m_MenuManager.ClearAllObjects();
            m_Monument = null;
            m_Slider.SetValueWithoutNotify(1f);
        }

        void OnTogglePlanes()
        {
            m_PlanesVisible = !m_PlanesVisible;
            UpdatePlanesLabel();
        }

        void LateUpdate()
        {
            // The template's ARPlaneMeshVisualizerFader (deprecated XRI tween) never got its alpha
            // onto the plane material on device, and it writes _PlaneAlpha every Update. So the HUD
            // owns plane visibility: fade our own value and write it after the fader, every frame,
            // on every plane (new planes included). _PlaneAlpha = 0 hides plane and dots. Planes draw
            // no shadow of their own (ShadowReceiver _ShadowAlpha = 0); the monument's ShadowCatcher
            // owns the shadow, so it stays visible when planes are hidden.
            var target = m_PlanesVisible ? 1f : 0f;
            m_PlaneAlpha = Mathf.MoveTowards(m_PlaneAlpha, target, Time.unscaledDeltaTime / k_PlaneFadeSeconds);

            if (m_PlaneManager == null)
                return;
            foreach (var plane in m_PlaneManager.trackables)
            {
                if (plane.TryGetComponent<MeshRenderer>(out var r))
                    r.material.SetFloat(k_PlaneAlphaId, m_PlaneAlpha);
            }
        }

        void UpdatePlanesLabel()
        {
            m_PlanesLabel.text = m_PlanesVisible ? "Hide planes" : "Show planes";
        }
    }
}
