using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Interaction.Toolkit.Samples.ARStarterAssets;
using UnityEngine.XR.Interaction.Toolkit.Samples.StarterAssets;

namespace Smarak.AR
{
    /// <summary>
    /// Anchors every object the <see cref="ObjectSpawner"/> places to the AR plane that was tapped,
    /// so it stays put as ARKit refines its map instead of drifting with the session origin.
    /// </summary>
    /// <remarks>
    /// Lives on the same GameObject as <see cref="ObjectSpawner"/> and <see cref="ARInteractorSpawnTrigger"/>.
    /// The <see cref="ARAnchorManager"/> is fetched from (or added at runtime to) the <see cref="XROrigin"/>,
    /// so it does not appear in the scene Inspector. Spawned objects are re-parented under their anchor;
    /// <see cref="AnchoredObject"/> removes the anchor again when the object is destroyed.
    /// </remarks>
    [RequireComponent(typeof(ObjectSpawner))]
    public class SpawnAnchorer : MonoBehaviour
    {
        ObjectSpawner m_Spawner;
        ARInteractorSpawnTrigger m_Trigger;
        ARAnchorManager m_AnchorManager;

        void Awake()
        {
            m_Spawner = GetComponent<ObjectSpawner>();
            m_Trigger = GetComponent<ARInteractorSpawnTrigger>();

            var origin = FindAnyObjectByType<XROrigin>();
            if (origin == null)
            {
                Debug.LogError("SpawnAnchorer: no XROrigin in scene, anchoring disabled.", this);
                enabled = false;
                return;
            }

            if (!origin.TryGetComponent(out m_AnchorManager))
                m_AnchorManager = origin.gameObject.AddComponent<ARAnchorManager>();
        }

        void OnEnable()
        {
            if (m_Spawner != null)
                m_Spawner.objectSpawned += OnObjectSpawned;
        }

        void OnDisable()
        {
            if (m_Spawner != null)
                m_Spawner.objectSpawned -= OnObjectSpawned;
        }

        void OnObjectSpawned(GameObject spawned)
        {
            // One monument at a time: a marker placement may have won the race with this tap.
            foreach (var other in FindObjectsByType<MonumentLayers>(FindObjectsSortMode.None))
            {
                if (!other.transform.IsChildOf(spawned.transform) && !spawned.transform.IsChildOf(other.transform))
                {
                    Destroy(spawned);
                    return;
                }
            }

            var pose = new Pose(spawned.transform.position, spawned.transform.rotation);

            // The spawn trigger fires in the same frame as its raycast, so the interactor's
            // current hit is still the plane the user tapped.
            ARPlane plane = null;
            if (m_Trigger != null && m_Trigger.arInteractor != null &&
                m_Trigger.arInteractor.TryGetCurrentARRaycastHit(out var hit))
            {
                plane = hit.trackable as ARPlane;
            }

            if (plane != null)
            {
                var anchor = m_AnchorManager.AttachAnchor(plane, pose);
                if (anchor != null)
                {
                    Parent(spawned, anchor);
                    return;
                }
            }

            AddFreeAnchor(spawned, pose);
        }

        async void AddFreeAnchor(GameObject spawned, Pose pose)
        {
            var result = await m_AnchorManager.TryAddAnchorAsync(pose);

            if (!result.status.IsSuccess())
            {
                Debug.LogWarning("SpawnAnchorer: could not create anchor, object left unanchored.", spawned);
                return;
            }

            var anchor = result.value;
            if (spawned == null)
            {
                // Object was deleted while the anchor was being created.
                AnchoredObject.RemoveAnchor(anchor, m_AnchorManager);
                return;
            }

            Parent(spawned, anchor);
        }

        static void Parent(GameObject spawned, ARAnchor anchor)
        {
            spawned.transform.SetParent(anchor.transform, worldPositionStays: true);
            spawned.AddComponent<AnchoredObject>().anchor = anchor;
        }
    }
}
