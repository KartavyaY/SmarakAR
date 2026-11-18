using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace Smarak.AR
{
    /// <summary>
    /// Marks a spawned object that lives under an <see cref="ARAnchor"/>, and removes that anchor
    /// when the object is destroyed so deleted objects do not leave anchors behind.
    /// </summary>
    /// <remarks>
    /// Removal goes through <see cref="ARAnchorManager.TryRemoveAnchor"/> so ARKit drops the anchor too;
    /// the manager destroys the anchor GameObject on its next update (or at once if it was still pending).
    /// <c>TryRemoveAnchor</c> throws when the manager is disabled and returns false when there is no
    /// subsystem, so those cases (and a false result) fall back to destroying the anchor GameObject.
    /// </remarks>
    public class AnchoredObject : MonoBehaviour
    {
        public ARAnchor anchor;

        ARAnchorManager m_Manager;

        void Start() => m_Manager = FindManager(anchor);

        static ARAnchorManager FindManager(ARAnchor anchor)
        {
            ARAnchorManager manager = null;
            if (anchor != null)
            {
                var origin = anchor.GetComponentInParent<XROrigin>();
                if (origin != null)
                    origin.TryGetComponent(out manager);
            }
            return manager != null ? manager : FindAnyObjectByType<ARAnchorManager>();
        }

        void OnDestroy()
        {
            if (m_Manager == null)
                m_Manager = FindManager(anchor);
            RemoveAnchor(anchor, m_Manager);
        }

        /// <summary>
        /// Removes an anchor the guarded way (see the class remarks). Safe with a null or already destroyed
        /// anchor, and when the manager is missing, disabled or has no subsystem (app quit, scene unload).
        /// Used by this component and by the placers for an anchor whose monument was deleted while it was created.
        /// </summary>
        /// <param name="anchor">The anchor to remove.</param>
        /// <param name="manager">The anchor manager if known; otherwise it is looked up.</param>
        public static void RemoveAnchor(ARAnchor anchor, ARAnchorManager manager = null)
        {
            if (anchor == null)
                return;
            if (manager == null)
                manager = FindManager(anchor);

            var removed = false;
            if (manager != null && manager.enabled && manager.subsystem != null)
            {
                try
                {
                    removed = manager.TryRemoveAnchor(anchor);
                }
                catch (System.InvalidOperationException)
                {
                    removed = false;
                }
            }

            if (!removed && anchor != null)
                Destroy(anchor.gameObject);
        }
    }
}
