using UnityEngine;

namespace Smarak.AR
{
    /// <summary>Fits this RectTransform to <see cref="Screen.safeArea"/> (Dynamic Island, home bar).</summary>
    [RequireComponent(typeof(RectTransform))]
    public class SafeAreaFitter : MonoBehaviour
    {
        Rect m_Applied;

        void OnEnable() => Apply();

        void Update()
        {
            if (Screen.safeArea != m_Applied)
                Apply();
        }

        void Apply()
        {
            var area = Screen.safeArea;
            if (Screen.width <= 0 || Screen.height <= 0)
                return;

            var rt = (RectTransform)transform;
            rt.anchorMin = new Vector2(area.xMin / Screen.width, area.yMin / Screen.height);
            rt.anchorMax = new Vector2(area.xMax / Screen.width, area.yMax / Screen.height);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            m_Applied = area;
        }
    }
}
