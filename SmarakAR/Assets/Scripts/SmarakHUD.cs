using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Samples.ARStarterAssets;
using UnityEngine.XR.Interaction.Toolkit.Transformers;
using UnityEngine.XR.Templates.AR;

namespace Smarak.AR
{
    /// <summary>
    /// Stage A demo HUD: state-driven instruction text, reconstruction slider, Reset and
    /// plane-visibility buttons. Keeps one monument at a time: tap-to-place is paused while a
    /// monument exists and comes back after Reset. Also owns the shadow-strength slider and the Lock
    /// state (see <see cref="Lock"/>).
    /// </summary>
    /// <remarks>Built and wired by Smarak > Build Demo HUD (HudBuilder); references are serialized.</remarks>
    public class SmarakHUD : MonoBehaviour
    {
        const string k_FindTable = "Point at the Smarak marker, or move over a table";
        const string k_TapToPlace = "Point at the Smarak marker, or tap the table";
        const string k_MarkerSeen = "Marker found, hold still\u2026";
        const string k_Locked = "Tap a part of the Taj to learn about it";
        const string k_Interact = "Pinch to scale · twist to rotate · drag to move";

        [SerializeField] TMP_Text m_Instruction;
        [SerializeField] Slider m_Slider;
        [SerializeField] Button m_ResetButton;
        [SerializeField] Button m_PlanesButton;
        [SerializeField] TMP_Text m_PlanesLabel;
        [SerializeField] GameObject m_ControlsPanel;
        [SerializeField] Slider m_ShadowSlider;
        [SerializeField] Button m_LockButton;
        [SerializeField] TMP_Text m_LockLabel;
        [SerializeField] GuideController m_Guide;
        [Tooltip("The scene's Directional Light (the one with LightEstimator); the Shadows slider drives its shadow strength.")]
        [SerializeField] Light m_Sun;

        [SerializeField] ARPlaneManager m_PlaneManager;
        [SerializeField] ARInteractorSpawnTrigger m_SpawnTrigger;
        [SerializeField] ARTemplateMenuManager m_MenuManager;
        [Tooltip("Drives the \"marker found\" instruction and is gated while locked.")]
        [SerializeField] MarkerPlacer m_MarkerPlacer;

        [Header("Controls panel")]
        [Tooltip("Holds both sliders; the chevron button hides it so the panel shrinks to the button row.")]
        [SerializeField] GameObject m_SliderGroup;
        [SerializeField] Button m_CollapseButton;
        [Tooltip("Chevron image: points down while the sliders show (tap to hide), up while hidden.")]
        [SerializeField] RectTransform m_CollapseIcon;
        [SerializeField] TMP_Text m_ReconstructionValue;
        [SerializeField] TMP_Text m_ShadowValue;

        const string k_CatcherName = "ShadowCatcher";
        const float k_DefaultShadow = 0.6f;
        static readonly int k_PlaneAlphaId = Shader.PropertyToID("_PlaneAlpha");
        const float k_PlaneFadeSeconds = 0.3f;

        MonumentLayers m_Monument;
        bool m_PlanesVisible = true;
        float m_PlaneAlpha = 1f;

        float m_ShadowStrength = k_DefaultShadow;
        bool m_Locked;
        bool m_SlidersCollapsed;
        LightShadows m_SunShadowType = LightShadows.Soft;

        /// <summary>True while the monument is locked (no placement, no move, hotspots tappable).</summary>
        public bool locked => m_Locked;

        void OnEnable()
        {
            m_Slider.onValueChanged.AddListener(OnSlider);
            m_ResetButton.onClick.AddListener(OnReset);
            m_PlanesButton.onClick.AddListener(OnTogglePlanes);
            m_ShadowSlider.onValueChanged.AddListener(OnShadowSlider);
            m_LockButton.onClick.AddListener(OnToggleLock);
            if (m_CollapseButton != null)
                m_CollapseButton.onClick.AddListener(OnToggleCollapse);
        }

        void OnDisable()
        {
            m_Slider.onValueChanged.RemoveListener(OnSlider);
            m_ResetButton.onClick.RemoveListener(OnReset);
            m_PlanesButton.onClick.RemoveListener(OnTogglePlanes);
            m_ShadowSlider.onValueChanged.RemoveListener(OnShadowSlider);
            m_LockButton.onClick.RemoveListener(OnToggleLock);
            if (m_CollapseButton != null)
                m_CollapseButton.onClick.RemoveListener(OnToggleCollapse);
        }

        void Start()
        {
            m_Slider.SetValueWithoutNotify(1f);
            m_ShadowSlider.SetValueWithoutNotify(m_ShadowStrength);
            if (m_Sun != null && m_Sun.shadows != LightShadows.None)
                m_SunShadowType = m_Sun.shadows; // restored when the slider leaves 0
            ApplyShadow();
            UpdatePlanesLabel();
            UpdateLockLabel();
            UpdateValueLabels();
            ApplyCollapse();
        }

        void Update()
        {
            // Unity's null check also catches a monument destroyed by Reset or Delete.
            // Destroyed while locked (the template's Delete button counts as Reset): unlock and clear.
            if (m_Monument == null && m_Locked)
                Unlock();

            if (m_Monument == null)
            {
                var found = FindAnyObjectByType<MonumentLayers>();
                if (found != null)
                {
                    m_Monument = found;
                    m_Monument.SetProgress(m_Slider.value);
                    ApplyShadow();
                }
            }

            var placed = m_Monument != null;
            var hasPlanes = m_PlaneManager != null && m_PlaneManager.trackables.count > 0;

            // One monument at a time.
            if (m_SpawnTrigger != null && m_SpawnTrigger.enabled == placed)
                m_SpawnTrigger.enabled = !placed;

            // The guide card replaces the controls panel while it is open.
            m_ControlsPanel.SetActive(placed && !(m_Guide != null && m_Guide.cardOpen));
            var markerSeen = m_MarkerPlacer != null && m_MarkerPlacer.state == MarkerPlacer.State.MarkerSeen;
            m_Instruction.text = placed ? (m_Locked ? k_Locked : k_Interact) : markerSeen ? k_MarkerSeen : hasPlanes ? k_TapToPlace : k_FindTable;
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
            UpdateValueLabels();
        }

        void OnShadowSlider(float value)
        {
            m_ShadowStrength = value;
            ApplyShadow();
            UpdateValueLabels();
        }

        void UpdateValueLabels()
        {
            if (m_ReconstructionValue != null)
                m_ReconstructionValue.text = $"{Mathf.RoundToInt(m_Slider.value * 100f)}%";
            if (m_ShadowValue != null)
                m_ShadowValue.text = m_ShadowStrength > 0f ? $"{Mathf.Max(1, Mathf.RoundToInt(m_ShadowStrength * 100f))}%" : "Off";
        }

        void OnToggleCollapse()
        {
            m_SlidersCollapsed = !m_SlidersCollapsed;
            ApplyCollapse();
        }

        /// <summary>Hides or shows the slider group; the panel's ContentSizeFitter shrinks it to the button row.</summary>
        void ApplyCollapse()
        {
            if (m_SliderGroup == null)
                return;
            m_SliderGroup.SetActive(!m_SlidersCollapsed);
            if (m_CollapseIcon != null)
                m_CollapseIcon.localEulerAngles = new Vector3(0f, 0f, m_SlidersCollapsed ? 180f : 0f);
            if (m_ControlsPanel != null && m_ControlsPanel.activeInHierarchy)
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)m_ControlsPanel.transform);
        }

        /// <summary>
        /// The Shadows slider drives the Directional Light's shadow strength. URP applies it to the main-light
        /// shadow attenuation (Shadows.hlsl, _MainLightShadowParams.x), so it scales shadows on the Taj's own
        /// surfaces (Lit) and on the floor (ShadowCatcher, which blends the same attenuation) alike. At 0 the
        /// shadow map is switched off entirely (no cost) and the catcher renderer is disabled; above 0 the
        /// previous shadow type (Soft) is restored. The catcher's own _ShadowStrength is a fixed tuning value.
        /// LightEstimator never touches shadowStrength or the shadow type.
        /// </summary>
        void ApplyShadow()
        {
            if (m_Sun != null)
            {
                m_Sun.shadowStrength = m_ShadowStrength;
                m_Sun.shadows = m_ShadowStrength > 0f ? m_SunShadowType : LightShadows.None;
            }

            if (m_Monument == null)
                return;
            var catcher = m_Monument.transform.Find(k_CatcherName);
            if (catcher != null && catcher.TryGetComponent<MeshRenderer>(out var r))
                r.enabled = m_ShadowStrength > 0f;
        }

        void OnToggleLock()
        {
            if (m_Locked)
                Unlock();
            else
                Lock();
        }

        /// <summary>
        /// Locks the monument: no new placement (marker flag and spawn trigger), no drag/pinch/twist (the
        /// monument's XRGrabInteractable and ARTransformer are disabled), hotspots become tappable. AR managers
        /// are never touched, since toggling them reconfigures the ARKit session.
        /// </summary>
        void Lock()
        {
            if (m_Locked || m_Monument == null)
                return;
            m_Locked = true;
            if (m_MarkerPlacer != null)
                m_MarkerPlacer.placementLocked = true;
            if (m_SpawnTrigger != null)
                m_SpawnTrigger.enabled = false;
            SetMonumentMovable(false);
            if (m_Guide != null)
                m_Guide.SetLocked(m_Monument, true);
            UpdateLockLabel();
        }

        /// <summary>
        /// Single unlock path (Unlock button, Reset, monument destroyed while locked): re-enables grab and
        /// transformer, hides hotspots, closes the card and clears the highlight.
        /// </summary>
        void Unlock()
        {
            if (!m_Locked)
                return;
            m_Locked = false;
            if (m_Guide != null)
                m_Guide.SetLocked(null, false);
            SetMonumentMovable(true); // tolerates a destroyed monument
            if (m_MarkerPlacer != null)
                m_MarkerPlacer.placementLocked = false;
            // The spawn trigger stays off while a monument exists; Update re-enables it after Reset.
            UpdateLockLabel();
        }

        void SetMonumentMovable(bool movable)
        {
            if (m_Monument == null)
                return;
            if (m_Monument.TryGetComponent<XRGrabInteractable>(out var grab))
                grab.enabled = movable;
            if (m_Monument.TryGetComponent<ARTransformer>(out var transformer))
                transformer.enabled = movable;
        }

        void UpdateLockLabel()
        {
            m_LockLabel.text = m_Locked ? "Unlock" : "Lock";
        }

        /// <summary>
        /// Reset. While locked it unlocks first (restoring grab, transformer and placement, closing the card and
        /// clearing the highlight), then does the normal Reset.
        /// </summary>
        void OnReset()
        {
            Unlock();
            m_MenuManager.ClearAllObjects();
            m_Monument = null;
            m_Slider.SetValueWithoutNotify(1f);
            UpdateValueLabels();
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
