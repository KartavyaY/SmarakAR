using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace Smarak.AR
{
    /// <summary>
    /// Marks a spawned object that lives under an <see cref="ARAnchor"/>, and destroys that anchor
    /// when the object is destroyed so deleted objects do not leave anchors behind.
    /// </summary>
    public class AnchoredObject : MonoBehaviour
    {
        public ARAnchor anchor;

        void OnDestroy()
        {
            // Anchor may already be gone (session reset or scene unload).
            if (anchor != null)
                Destroy(anchor.gameObject);
        }
    }
}
