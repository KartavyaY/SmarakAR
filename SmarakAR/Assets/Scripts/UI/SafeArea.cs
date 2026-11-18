using UnityEngine;
using UnityEngine.UIElements;

namespace Smarak.AR
{
    /// <summary>
    /// Pads a UI Toolkit element (default name "safe-area") so its content stays inside <see cref="Screen.safeArea"/>
    /// (Dynamic Island, home bar). UI Toolkit replacement for <see cref="SafeAreaFitter"/>.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class SafeArea : MonoBehaviour
    {
        [SerializeField] string m_ElementName = "safe-area";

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

            var target = root.Q(m_ElementName) ?? root;
            var scale = panelWidth / Screen.width; // pixels -> panel units
            Apply(target, new Vector4(
                area.xMin * scale,
                (Screen.height - area.yMax) * scale,
                (Screen.width - area.xMax) * scale,
                area.yMin * scale));
            m_AppliedArea = area;
            m_AppliedWidth = panelWidth;
        }

        /// <summary>Sets the padding (left, top, right, bottom) in panel units. Also used by the headless render check.</summary>
        public void Apply(VisualElement target, Vector4 pad)
        {
            target.style.paddingLeft = pad.x;
            target.style.paddingTop = pad.y;
            target.style.paddingRight = pad.z;
            target.style.paddingBottom = pad.w;
            padding = pad;
        }
    }
}
