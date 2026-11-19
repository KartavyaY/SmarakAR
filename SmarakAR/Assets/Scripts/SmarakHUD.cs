using UnityEngine;
using UnityEngine.UIElements;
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
    /// monument exists and comes back after Reset. Also owns the shadow-strength slider, the Lock
    /// state (see <see cref="Lock"/>), the House button and the Time-of-day chips.
    /// </summary>
    /// <remarks>
    /// The view is the UI Toolkit "hud-screen" (Screens/Hud.uxml) in the "Smarak UI" UIDocument: shown while this
    /// component is enabled, hidden when it is disabled (AppFlow deactivates the HUD root on Home). Elements are
    /// looked up by the names below once the document's tree exists (it may not on the first OnEnable).
    /// This component stays on the uGUI "Smarak HUD" root (with GuideController, whose card is "hud-card" in Hud.uxml), so
    /// AppFlow can switch both off on Home.
    /// Built and wired by Smarak > Build Demo HUD (HudBuilder + UiToolkitBuilder); references are serialized.
    /// </remarks>
    public class SmarakHUD : MonoBehaviour
    {
        public const string k_FindTable = "Point at the Smarak marker, or move over a table";
        public const string k_TapToPlace = "Point at the Smarak marker, or tap the table";
        public const string k_MarkerSeen = "Marker found, hold still\u2026";
        public const string k_Locked = "Tap a part of the Taj to learn about it";
        public const string k_Interact = "Pinch to scale · twist to rotate · drag to move";

        // Element names in Hud.uxml (checked by UiToolkitBuilder).
        public const string k_Screen = "hud-screen", k_HomeButton = "hud-home-button", k_Instruction = "hud-instruction",
            k_Sheet = "hud-sheet", k_Sliders = "hud-sliders", k_ReconSlider = "hud-recon-slider",
            k_ReconValue = "hud-recon-value", k_ShadowSlider = "hud-shadow-slider", k_ShadowValue = "hud-shadow-value",
            k_ResetButton = "hud-reset-button", k_PlanesButton = "hud-planes-button", k_PlanesLabel = "hud-planes-label",
            k_PlanesIcon = "hud-planes-icon", k_LockButton = "hud-lock-button", k_LockLabel = "hud-lock-label",
            k_LockIcon = "hud-lock-icon", k_CollapseButton = "hud-collapse-button", k_CollapseIcon = "hud-collapse-icon",
            k_TodOnClass = "seg__item--on";

        /// <summary>Every element <see cref="Bind"/> needs, for the builder's check.</summary>
        public static readonly string[] k_Required = { k_Screen, k_HomeButton, k_Instruction, k_Sheet, k_Sliders,
            k_ReconSlider, k_ReconValue, k_ShadowSlider, k_ShadowValue, k_ResetButton, k_PlanesButton, k_PlanesLabel,
            k_PlanesIcon, k_LockButton, k_LockLabel, k_LockIcon, k_CollapseButton, k_CollapseIcon };

        /// <summary>Time-of-day chip for a preset: "tod-" + the preset name in lower case.</summary>
        public static string TodName(TimeOfDay.Preset p) => "tod-" + p.ToString().ToLowerInvariant();

        [SerializeField, Tooltip("The \"Smarak UI\" UIDocument (Root.uxml), which holds the HUD screen.")]
        UIDocument m_Ui;
        [SerializeField, Tooltip("House button: back to Home.")] AppFlow m_Flow;
        [SerializeField, Tooltip("Time-of-day chips drive this (on the Directional Light).")] TimeOfDay m_TimeOfDay;
        [SerializeField] GuideController m_Guide;
        [Tooltip("The scene's Directional Light (the one with LightEstimator); the Shadows slider drives its shadow strength.")]
        [SerializeField] Light m_Sun;

        [SerializeField] ARPlaneManager m_PlaneManager;
        [SerializeField] ARInteractorSpawnTrigger m_SpawnTrigger;
        [SerializeField] ARTemplateMenuManager m_MenuManager;
        [Tooltip("Drives the \"marker found\" instruction and is gated while locked.")]
        [SerializeField] MarkerPlacer m_MarkerPlacer;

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
        float m_Progress = 1f; // reconstruction slider value; kept here so the logic never depends on the view

        // View (null until Bind succeeds; cleared on disable).
        VisualElement m_Screen, m_Sheet, m_SliderGroup, m_CollapseIcon;
        Label m_PlanesIcon, m_LockIcon, m_Instruction, m_ReconValue, m_ShadowValue, m_PlanesLabel, m_LockLabel;
        Slider m_Slider, m_ShadowSlider;
        Button m_HomeButton, m_ResetButton, m_PlanesButton, m_LockButton, m_CollapseButton;
        Button[] m_TodChips;
        System.Action[] m_TodHandlers;
        TimeOfDay.Preset m_ShownPreset;
        bool m_BindErrorLogged;

        /// <summary>True while the monument is locked (no placement, no move, hotspots tappable).</summary>
        public bool locked => m_Locked;

        bool bound => m_Screen != null;

        void OnEnable() => Bind();

        void OnDisable() => Unbind();

        void Start()
        {
            if (m_Sun != null && m_Sun.shadows != LightShadows.None)
                m_SunShadowType = m_Sun.shadows; // restored when the slider leaves 0
            ApplyShadow();
        }

        /// <summary>Icon glyphs (private-use code points can't live in UXML). Also called by the builder and render check.</summary>
        public static void Populate(VisualElement root)
        {
            root.Q<Label>("hud-home-icon").text = Icons.Home;
            root.Q<Label>("hud-hand-icon").text = Icons.Hand;
            root.Q<Label>(k_PlanesIcon).text = Icons.Hidden;
            root.Q<Label>(k_LockIcon).text = Icons.Lock;
            root.Q<Label>(k_CollapseIcon).text = Icons.ExpandMore;
        }

        /// <summary>
        /// Finds the HUD elements, hooks them up, pushes the current state into them and shows the screen. Retried from
        /// Update until the UIDocument has built its tree (UiToolkitBuilder checks every name exists).
        /// </summary>
        bool Bind()
        {
            if (bound)
                return true;
            var root = m_Ui != null ? m_Ui.rootVisualElement : null;
            var screen = root?.Q(k_Screen);
            if (screen == null)
            {
                if (m_Ui == null && !m_BindErrorLogged)
                {
                    m_BindErrorLogged = true;
                    Debug.LogError("SmarakHUD: no UIDocument wired (run Smarak > Build Demo HUD); the HUD can't show.", this);
                }
                return false; // tree not built yet: retried from Update
            }
            foreach (var name in k_Required)
                if (root.Q(name) == null)
                {
                    if (!m_BindErrorLogged) { m_BindErrorLogged = true; Debug.LogError($"SmarakHUD: Hud.uxml has no '{name}'", this); }
                    return false; // nothing registered yet, so a retry can't double up handlers
                }

            Populate(root);
            m_Instruction = root.Q<Label>(k_Instruction);
            m_Sheet = root.Q(k_Sheet);
            m_SliderGroup = root.Q(k_Sliders);
            m_Slider = root.Q<Slider>(k_ReconSlider);
            m_ShadowSlider = root.Q<Slider>(k_ShadowSlider);
            m_ReconValue = root.Q<Label>(k_ReconValue);
            m_ShadowValue = root.Q<Label>(k_ShadowValue);
            m_HomeButton = root.Q<Button>(k_HomeButton);
            m_ResetButton = root.Q<Button>(k_ResetButton);
            m_PlanesButton = root.Q<Button>(k_PlanesButton);
            m_PlanesLabel = root.Q<Label>(k_PlanesLabel);
            m_PlanesIcon = root.Q<Label>(k_PlanesIcon);
            m_LockButton = root.Q<Button>(k_LockButton);
            m_LockLabel = root.Q<Label>(k_LockLabel);
            m_LockIcon = root.Q<Label>(k_LockIcon);
            m_CollapseButton = root.Q<Button>(k_CollapseButton);
            m_CollapseIcon = root.Q(k_CollapseIcon);

            var presets = (TimeOfDay.Preset[])System.Enum.GetValues(typeof(TimeOfDay.Preset));
            m_TodChips = new Button[presets.Length];
            m_TodHandlers = new System.Action[presets.Length];
            for (var i = 0; i < presets.Length; i++)
            {
                var p = presets[i];
                m_TodChips[i] = root.Q<Button>(TodName(p));
                m_TodHandlers[i] = () => OnTimeOfDay(p);
            }

            m_Slider.SetValueWithoutNotify(m_Progress);
            m_ShadowSlider.SetValueWithoutNotify(m_ShadowStrength);
            m_Slider.RegisterValueChangedCallback(OnSlider);
            m_ShadowSlider.RegisterValueChangedCallback(OnShadowSlider);
            m_HomeButton.clicked += OnHome;
            m_ResetButton.clicked += OnReset;
            m_PlanesButton.clicked += OnTogglePlanes;
            m_LockButton.clicked += OnToggleLock;
            m_CollapseButton.clicked += OnToggleCollapse;
            for (var i = 0; i < m_TodChips.Length; i++)
                if (m_TodChips[i] != null)
                    m_TodChips[i].clicked += m_TodHandlers[i];

            m_Screen = screen;
            m_Screen.style.display = DisplayStyle.Flex;
            UpdatePlanesLabel();
            UpdateLockLabel();
            UpdateValueLabels();
            ApplyCollapse();
            UpdateTimeChips();
            Refresh();
            return true;
        }

        void Unbind()
        {
            if (!bound)
                return;
            m_Screen.style.display = DisplayStyle.None;
            m_Slider.UnregisterValueChangedCallback(OnSlider);
            m_ShadowSlider.UnregisterValueChangedCallback(OnShadowSlider);
            m_HomeButton.clicked -= OnHome;
            m_ResetButton.clicked -= OnReset;
            m_PlanesButton.clicked -= OnTogglePlanes;
            m_LockButton.clicked -= OnToggleLock;
            m_CollapseButton.clicked -= OnToggleCollapse;
            for (var i = 0; i < m_TodChips.Length; i++)
                if (m_TodChips[i] != null)
                    m_TodChips[i].clicked -= m_TodHandlers[i];
            m_Screen = null;
        }

        void OnHome()
        {
            if (m_Flow != null)
                m_Flow.ShowHome();
        }

        void OnTimeOfDay(TimeOfDay.Preset p)
        {
            if (m_TimeOfDay != null)
                m_TimeOfDay.Select(p);
            UpdateTimeChips();
        }

        /// <summary>Amber fill on the chip of the current preset (TimeOfDay owns the preset, this only shows it).</summary>
        void UpdateTimeChips()
        {
            var current = m_TimeOfDay != null ? m_TimeOfDay.preset : TimeOfDay.Preset.Live;
            m_ShownPreset = current;
            for (var i = 0; i < m_TodChips.Length; i++)
                m_TodChips[i]?.EnableInClassList(k_TodOnClass, i == (int)current);
        }

        void Update()
        {
            Refresh();
        }

        /// <summary>Per-frame state: monument lookup, one-at-a-time spawn gate, sheet visibility and the instruction.</summary>
        void Refresh()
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
                    m_Monument.SetProgress(m_Progress);
                    ApplyShadow();
                }
            }

            var placed = m_Monument != null;
            var hasPlanes = m_PlaneManager != null && m_PlaneManager.trackables.count > 0;

            // One monument at a time.
            if (m_SpawnTrigger != null && m_SpawnTrigger.enabled == placed)
                m_SpawnTrigger.enabled = !placed;

            if (!bound && !Bind())
                return;

            // The guide card replaces the controls sheet while it is open.
            var showSheet = placed && !(m_Guide != null && m_Guide.cardOpen);
            var sheetDisplay = showSheet ? DisplayStyle.Flex : DisplayStyle.None;
            if (m_Sheet.style.display != sheetDisplay)
                m_Sheet.style.display = sheetDisplay;
            var markerSeen = m_MarkerPlacer != null && m_MarkerPlacer.state == MarkerPlacer.State.MarkerSeen;
            var text = placed ? (m_Locked ? k_Locked : k_Interact) : markerSeen ? k_MarkerSeen : hasPlanes ? k_TapToPlace : k_FindTable;
            // Diagnostics: uncomment for untethered device tests (image-tracking + light-estimation status).
            // if (m_MarkerPlacer != null)
            //     text += "\n<size=70%>" + m_MarkerPlacer.debugInfo + "</size>";
            // var lightEstimator = FindAnyObjectByType<LightEstimator>();
            // if (lightEstimator != null)
            //     text += "\n<size=70%>" + lightEstimator.debugInfo + "</size>";
            if (m_Instruction.text != text)
                m_Instruction.text = text;
            if (m_TimeOfDay != null && m_TimeOfDay.preset != m_ShownPreset)
                UpdateTimeChips();
        }

        void OnSlider(ChangeEvent<float> e)
        {
            m_Progress = e.newValue;
            if (m_Monument != null)
                m_Monument.SetProgress(m_Progress);
            UpdateValueLabels();
        }

        void OnShadowSlider(ChangeEvent<float> e)
        {
            m_ShadowStrength = e.newValue;
            ApplyShadow();
            UpdateValueLabels();
        }

        void UpdateValueLabels()
        {
            if (!bound)
                return;
            m_ReconValue.text = $"{Mathf.RoundToInt(m_Progress * 100f)}%";
            m_ShadowValue.text = m_ShadowStrength > 0f ? $"{Mathf.Max(1, Mathf.RoundToInt(m_ShadowStrength * 100f))}%" : "Off";
        }

        void OnToggleCollapse()
        {
            m_SlidersCollapsed = !m_SlidersCollapsed;
            ApplyCollapse();
        }

        /// <summary>
        /// Hides or shows the sliders and time-of-day chips; the sheet shrinks to its header and the button row. The
        /// chevron points down while they show (tap to hide), up while hidden.
        /// </summary>
        void ApplyCollapse()
        {
            if (!bound)
                return;
            m_SliderGroup.style.display = m_SlidersCollapsed ? DisplayStyle.None : DisplayStyle.Flex;
            m_CollapseIcon.style.rotate = new Rotate(m_SlidersCollapsed ? 180f : 0f);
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
            if (!bound)
                return;
            m_LockLabel.text = m_Locked ? "Unlock" : "Lock";
            m_LockIcon.text = m_Locked ? Icons.LockOpen : Icons.Lock;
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
            m_Progress = 1f;
            if (bound)
                m_Slider.SetValueWithoutNotify(m_Progress);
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
            if (!bound)
                return;
            m_PlanesLabel.text = m_PlanesVisible ? "Hide planes" : "Show planes";
            m_PlanesIcon.text = m_PlanesVisible ? Icons.Hidden : Icons.Visible;
        }
    }
}
