using UnityEngine;

namespace Smarak.AR
{
    /// <summary>
    /// Reveals the monument group by group for the "reconstruction" slider.
    /// Progress 0 hides every group, 1 shows all of them; in between, groups switch on in
    /// <see cref="layerOrder"/> order. Groups are found by their exact names (the empties made in
    /// Blender), never by guessing from mesh names.
    /// </summary>
    public class MonumentLayers : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("Group names in reveal order. Must match the empties in the model exactly.")]
        string[] m_LayerOrder = { "Base", "Walls", "Domes", "Details", "Minarets" };

        [SerializeField, Range(0f, 1f)]
        [Tooltip("0 = nothing shown, 1 = whole monument.")]
        float m_Progress = 1f;

        GameObject[] m_Layers;

        public string[] layerOrder => m_LayerOrder;

        /// <summary>Reveal progress, 0 to 1. Hook a UI Slider's On Value Changed to <see cref="SetProgress"/>.</summary>
        public float progress
        {
            get => m_Progress;
            set => SetProgress(value);
        }

        void Awake()
        {
            ResolveLayers();
            Apply();
        }

        public void SetProgress(float value)
        {
            m_Progress = Mathf.Clamp01(value);
            Apply();
        }

        /// <summary>
        /// True when the named group is currently revealed by the slider (its GameObject is active).
        /// Used by the guide so hidden parts cannot be tapped. Unknown names count as not visible.
        /// </summary>
        public bool IsGroupVisible(string groupName)
        {
            if (m_Layers == null)
                ResolveLayers();
            var i = System.Array.IndexOf(m_LayerOrder, groupName);
            return i >= 0 && m_Layers[i] != null && m_Layers[i].activeInHierarchy;
        }

        /// <summary>Number of groups shown for a given progress value.</summary>
        public static int VisibleCount(float progress, int layerCount)
        {
            // Small epsilon so 0.4 of 5 layers shows exactly 2, not 3 from float error.
            return Mathf.Clamp(Mathf.CeilToInt(Mathf.Clamp01(progress) * layerCount - 1e-4f), 0, layerCount);
        }

        void ResolveLayers()
        {
            m_Layers = new GameObject[m_LayerOrder.Length];
            for (var i = 0; i < m_LayerOrder.Length; i++)
            {
                var found = FindDeep(transform, m_LayerOrder[i]);
                if (found == null)
                    Debug.LogWarning($"MonumentLayers: no child named '{m_LayerOrder[i]}'.", this);
                else
                    m_Layers[i] = found.gameObject;
            }
        }

        void Apply()
        {
            if (m_Layers == null)
                return;

            var visible = VisibleCount(m_Progress, m_Layers.Length);
            for (var i = 0; i < m_Layers.Length; i++)
            {
                if (m_Layers[i] != null)
                    m_Layers[i].SetActive(i < visible);
            }
        }

        static Transform FindDeep(Transform parent, string childName)
        {
            foreach (Transform child in parent)
            {
                if (child.name == childName)
                    return child;
                var deeper = FindDeep(child, childName);
                if (deeper != null)
                    return deeper;
            }
            return null;
        }
    }
}
