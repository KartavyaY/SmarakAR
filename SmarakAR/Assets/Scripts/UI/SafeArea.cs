using UnityEngine;
using UnityEngine.UIElements;

namespace Smarak.AR
{
    /// <summary>
    /// Pads every UI Toolkit element with the <c>safe-area</c> class (or, if there is none, the root) so its content
    /// stays inside <see cref="Screen.safeArea"/> (Dynamic Island, home bar), while screen backgrounds stay full-bleed.
    /// (Replaced the uGUI SafeAreaFitter, removed in migration Phase 7.)
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class SafeArea : MonoBehaviour
    {
        public const string k_Class = "safe-area";

        UIDocument m_Doc;
        Rect m_AppliedArea;
        float m_AppliedWidth;

        /// <summary>Last padding applied, in panel units (= points): left, top, right, bottom.</summary>
        public Vector4 padding { get; private set; }

        void OnEnable()
        {
            m_Doc = GetComponent<UIDocument>();
            m_AppliedArea = default;
        }

        void LateUpdate()
        {
            var root = m_Doc != null ? m_Doc.rootVisualElement : null;
            var panelWidth = root?.panel?.visualTree.layout.width ?? 0f;
            if (root == null || float.IsNaN(panelWidth) || panelWidth <= 0f || Screen.width <= 0)
                return;
            var area = Screen.safeArea;
            if (area == m_AppliedArea && Mathf.Approximately(panelWidth, m_AppliedWidth))
                return;

            var scale = panelWidth / Screen.width; // pixels -> panel units
            var pad = new Vector4(
                area.xMin * scale,
                (Screen.height - area.yMax) * scale,
                (Screen.width - area.xMax) * scale,
                area.yMin * scale);
            ApplyAll(root, pad);
            m_AppliedArea = area;
            m_AppliedWidth = panelWidth;
        }

        /// <summary>Pads every <c>.safe-area</c> under <paramref name="root"/> (or the root itself if there is none).</summary>
        public void ApplyAll(VisualElement root, Vector4 pad)
        {
            var targets = root.Query(className: k_Class).ToList();
            if (targets.Count == 0) targets.Add(root);
            foreach (var t in targets) Apply(t, pad);
            padding = pad;
        }

        /// <summary>Sets the padding (left, top, right, bottom) in panel units. Also used by the headless render check.</summary>
        public static void Apply(VisualElement target, Vector4 pad)
        {
            target.style.paddingLeft = pad.x;
            target.style.paddingTop = pad.y;
            target.style.paddingRight = pad.z;
            target.style.paddingBottom = pad.w;
        }
    }
}
