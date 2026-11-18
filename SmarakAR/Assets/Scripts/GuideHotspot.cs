using UnityEngine;

namespace Smarak.AR
{
    /// <summary>
    /// A tappable volume on the monument for one instance of a guide part (for example one of the four
    /// minarets). Lives on a child of the prefab's inactive "Hotspots" object with a trigger collider.
    /// Built by MonumentBuilder; <see cref="GuideController"/> picks among these on a tap.
    /// </summary>
    public class GuideHotspot : MonoBehaviour
    {
        [SerializeField, Tooltip("Id of the part in GuideContent.json (dome, minarets, chhatris, pishtaq).")]
        string m_PartId;

        [SerializeField, Tooltip("Renderers tinted while this part's card is open. Mirrored parts list all instances.")]
        Renderer[] m_Renderers;

        [SerializeField, Tooltip("MonumentLayers group the part belongs to; a hidden group cannot be tapped.")]
        string m_Group;

        /// <summary>
        /// True for an occluder volume (tomb block, plinth): it has no part id and only blocks taps from reaching
        /// hotspots behind the building.
        /// </summary>
        public bool isOccluder => string.IsNullOrEmpty(m_PartId);

        /// <summary>Id of the guide part (empty for an occluder).</summary>
        public string partId => m_PartId;

        /// <summary>Renderers to highlight.</summary>
        public Renderer[] renderers => m_Renderers;

        /// <summary>Name of the MonumentLayers group this part belongs to.</summary>
        public string group => m_Group;
    }
}
