using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using UnityEngine.XR.Interaction.Toolkit.Samples.ARStarterAssets;

namespace Smarak.AR
{
    /// <summary>
    /// UI Toolkit migration Phase 0 spike (throwaway). One card over the AR view with on-screen diagnostics, so one
    /// untethered device run answers: do fonts/icons/gradient/glow render, do UI Toolkit taps stay out of the AR scene,
    /// and is the safe area right. Shown only while <see cref="AppFlow"/> is in AR.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class SpikeScreen : MonoBehaviour
    {
        // Material Symbols Rounded code points (same as HudBuilder.Ic).
        public const string IcHome = "", IcHand = "", IcExpand = "", IcCollapse = "", IcLayers = "";

        UIDocument m_Doc;
        AppFlow m_Flow;
        SafeArea m_Safe;
        ARInteractorSpawnTrigger m_Trigger;
        VisualElement m_Root, m_Body;
        Label m_Diag, m_SliderValue;
        int m_GradientClicks, m_OutlineClicks, m_FloatClicks;
        bool m_Collapsed;

        // Per-touch record: what each "over UI" check said while the finger was down.
        bool m_TouchDown, m_TouchEs, m_TouchPick;
        string m_TouchPickName = "-";
        Vector2 m_TouchPos;
        int m_Touches;

        void OnEnable()
        {
            m_Doc = GetComponent<UIDocument>();
            m_Safe = GetComponent<SafeArea>();
            m_Flow = FindAnyObjectByType<AppFlow>(FindObjectsInactive.Include);
            m_Trigger = FindAnyObjectByType<ARInteractorSpawnTrigger>(FindObjectsInactive.Include);
            UiPointer.Register(m_Doc);

            m_Root = m_Doc.rootVisualElement;
            m_Root.pickingMode = PickingMode.Ignore; // the TemplateContainer fills the screen
            Populate(m_Root);
            m_Body = m_Root.Q("spike-body");
            m_Diag = m_Root.Q<Label>("diag");
            m_SliderValue = m_Root.Q<Label>("slider-value");

            m_Root.Q<Button>("btn-gradient").clicked += () => m_GradientClicks++;
            m_Root.Q<Button>("btn-outline").clicked += () => m_OutlineClicks++;
            m_Root.Q<Button>("btn-float").clicked += () => m_FloatClicks++;
            m_Root.Q<Button>("btn-collapse").clicked += ToggleCollapsed;
            m_Root.Q<Slider>("spike-slider").RegisterValueChangedCallback(e => m_SliderValue.text = $"{Mathf.RoundToInt(e.newValue)}%");
        }

        void OnDisable() => UiPointer.Unregister(m_Doc);

        /// <summary>Glyphs and text that UXML can't hold safely (private-use code points). Also called by the render check.</summary>
        public static void Populate(VisualElement root)
        {
            root.Q<Label>("icon-home").text = IcHome;
            root.Q<Label>("icon-collapse").text = IcCollapse;
            root.Q<Label>("icon-float").text = IcLayers;
            // Inter label with an icon inside: draws only if Material Symbols is Inter's fallback.
            root.Q<Label>("inline-fallback").text = $"Inter label, fallback icon {IcHand} inline. Tap the empty gap below to place the Taj.";
            var diag = root.Q<Label>("diag");
            if (string.IsNullOrEmpty(diag.text)) diag.text = "touch: none yet";
        }

        void ToggleCollapsed()
        {
            m_Collapsed = !m_Collapsed;
            m_Body.style.display = m_Collapsed ? DisplayStyle.None : DisplayStyle.Flex;
            m_Root.Q<Label>("icon-collapse").text = m_Collapsed ? IcExpand : IcCollapse;
        }

        void Update()
        {
            var show = m_Flow == null || m_Flow.current == AppFlow.AppScreen.AR;
            m_Root.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show) return;

            TrackTouch();
            if (m_Diag != null && Time.frameCount % 6 == 0) m_Diag.text = DiagText();
        }

        void TrackTouch()
        {
            var touch = Touchscreen.current?.primaryTouch;
            var mouse = Mouse.current;
            bool pressed, down;
            Vector2 pos;
            if (touch != null && (touch.press.isPressed || touch.press.wasReleasedThisFrame))
            {
                pressed = touch.press.wasPressedThisFrame;
                down = touch.press.isPressed;
                pos = touch.position.ReadValue();
            }
            else if (mouse != null)
            {
                pressed = mouse.leftButton.wasPressedThisFrame;
                down = mouse.leftButton.isPressed;
                pos = mouse.position.ReadValue();
            }
            else return;

            if (pressed)
            {
                m_Touches++;
                m_TouchDown = true;
                m_TouchEs = m_TouchPick = false;
                m_TouchPickName = "-";
            }
            if (!m_TouchDown) return;
            m_TouchPos = pos;
            // The EventSystem may lag a frame behind the press: OR both checks while the finger is down.
            m_TouchEs |= UiPointer.EventSystemSaysOver();
            var hit = UiPointer.PickAt(pos);
            if (hit != null)
            {
                m_TouchPick = true;
                m_TouchPickName = string.IsNullOrEmpty(hit.name) ? hit.GetType().Name : hit.name;
            }
            if (!down) m_TouchDown = false;
        }

        string DiagText()
        {
            var area = Screen.safeArea;
            var pad = m_Safe != null ? m_Safe.padding : Vector4.zero;
            var panelW = m_Root.panel?.visualTree.layout.width ?? 0f;
            var panelH = m_Root.panel?.visualTree.layout.height ?? 0f;
            return $"touch #{m_Touches} at {m_TouchPos.x:0},{m_TouchPos.y:0}px  EventSystem={(m_TouchEs ? "UI" : "no")}  Pick={(m_TouchPick ? m_TouchPickName : "no")}\n" +
                   $"clicks: gradient {m_GradientClicks}, outline {m_OutlineClicks}, float {m_FloatClicks}\n" +
                   $"spawn trigger: {(m_Trigger != null && m_Trigger.isActiveAndEnabled ? "on" : "off")}, attempts {ARInteractorSpawnTrigger.spawnAttempts}, blocked as UI {ARInteractorSpawnTrigger.spawnBlockedByUI}\n" +
                   $"screen {Screen.width}x{Screen.height}px  panel {panelW:0}x{panelH:0}pt\n" +
                   $"safeArea x{area.x:0} y{area.y:0} w{area.width:0} h{area.height:0}px  pad L{pad.x:0} T{pad.y:0} R{pad.z:0} B{pad.w:0}pt";
        }
    }
}
