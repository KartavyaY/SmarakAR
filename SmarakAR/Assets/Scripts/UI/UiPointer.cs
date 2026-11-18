using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using UnityEngine.XR.Interaction.Toolkit.Samples.ARStarterAssets;

namespace Smarak.AR
{
    /// <summary>
    /// "Is this screen point over UI?" for both uGUI (EventSystem) and UI Toolkit (panel.Pick on every registered
    /// UIDocument). Tap handlers that must not react to UI taps (spawn trigger, guide hotspots) ask this.
    /// UI Toolkit containers that only lay things out must use picking-mode Ignore, or they block the AR view.
    /// </summary>
    public static class UiPointer
    {
        static readonly List<UIDocument> s_Docs = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Init()
        {
            s_Docs.Clear();
            ARInteractorSpawnTrigger.pointerOverUIOverride = () => PickAt(CurrentPointer()) != null;
        }

        public static void Register(UIDocument doc)
        {
            if (doc != null && !s_Docs.Contains(doc)) s_Docs.Add(doc);
        }

        public static void Unregister(UIDocument doc) => s_Docs.Remove(doc);

        /// <summary>What the uGUI EventSystem thinks (UI Toolkit panels report here only if the EventSystem routes to them).</summary>
        public static bool EventSystemSaysOver() =>
            EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(-1);

        /// <summary>Topmost pickable UI Toolkit element under a screen point (pixels, origin bottom-left), or null.</summary>
        public static VisualElement PickAt(Vector2 screenPos)
        {
            for (var i = s_Docs.Count - 1; i >= 0; i--)
            {
                var doc = s_Docs[i];
                if (doc == null || !doc.isActiveAndEnabled) continue;
                var root = doc.rootVisualElement;
                var panel = root?.panel;
                if (panel == null) continue;
                var p = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screenPos.x, Screen.height - screenPos.y));
                var hit = panel.Pick(p);
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>Last known touch (or mouse) position in screen pixels.</summary>
        public static Vector2 CurrentPointer()
        {
            var touch = Touchscreen.current?.primaryTouch;
            if (touch != null && (touch.press.isPressed || touch.press.wasReleasedThisFrame || Mouse.current == null))
                return touch.position.ReadValue();
            if (Mouse.current != null) return Mouse.current.position.ReadValue();
            return touch != null ? touch.position.ReadValue() : Vector2.zero;
        }

        public static bool IsOver(Vector2 screenPos) => EventSystemSaysOver() || PickAt(screenPos) != null;
    }
}
