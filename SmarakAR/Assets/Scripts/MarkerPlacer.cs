using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Smarak.AR
{
    /// <summary>
    /// Places the Taj Mahal on the printed Smarak marker once the marker has been tracked steadily,
    /// gravity-aligned and facing the viewer, then locks it to an <see cref="ARAnchor"/>.
    /// Tap-to-place on a plane (ObjectSpawner) stays as a fallback; only one monument exists at a time.
    /// </summary>
    /// <remarks>
    /// Built and wired by Smarak > Build Marker Placement (MarkerBuilder); lives on the ObjectSpawner
    /// GameObject. Assumes the marker lies flat on a desk: the image's local +Y is its normal and local
    /// +Z points to its top edge. A vertical marker falls back to its local -Y projected on the floor plane.
    /// The monument is instantiated directly (not through ObjectSpawner, which would turn it to face the
    /// camera) and registered with <see cref="AnchoredObject"/> so Reset removes it like any other.
    /// </remarks>
    public class MarkerPlacer : MonoBehaviour
    {
        /// <summary>What the HUD should tell the user.</summary>
        public enum State { Searching, MarkerSeen, Placed }

        [SerializeField] ARTrackedImageManager m_ImageManager;
        [SerializeField] GameObject m_MonumentPrefab;
        [Tooltip("The ObjectSpawner's transform: Reset destroys its children, so it also catches an object whose anchor is still being created.")]
        [SerializeField] Transform m_PendingParent;
        [SerializeField] float m_Scale = 1f / 300f;
        [Tooltip("Seconds the marker must be continuously Tracking and steady before placing.")]
        [SerializeField] float m_StableSeconds = 0.5f;
        [Tooltip("Max distance the marker may move from where the stability window started.")]
        [SerializeField] float m_MaxJitterMetres = 0.01f;
        [Tooltip("Max rotation change from when the stability window started.")]
        [SerializeField] float m_MaxJitterDegrees = 3f;
        [Tooltip("Correction if the Taj faces the wrong way on device; use multiples of 90.")]
        [SerializeField] float m_YawOffsetDegrees = 0f;

        const float k_MinHorizontal = 0.3f;

        ARAnchorManager m_AnchorManager;
        ARTrackedImage m_Candidate;
        bool m_WindowOpen;
        float m_WindowStart;
        Vector3 m_WindowOrigin;
        Quaternion m_WindowRotation;
        bool m_Pending;

        /// <summary>
        /// While true no monument is placed from the marker (the HUD's Lock). A flag instead of disabling
        /// the component, so <see cref="EnsureLiveTracking"/> keeps running.
        /// </summary>
        public bool placementLocked { get; set; }

        /// <summary>
        /// While true no monument is placed from the marker because the Home screen is up (AppFlow). Separate
        /// from <see cref="placementLocked"/>, which belongs to the HUD's Lock, so neither owner clears the other.
        /// </summary>
        public bool placementPaused { get; set; }

        bool placementBlocked => placementLocked || placementPaused;

        /// <summary>Current marker state, for the HUD.</summary>
        public State state { get; private set; }

        // Diagnostics for untethered device tests (no console): shown small under the HUD banner.
        int m_AddedCount;

        /// <summary>How often <see cref="EnsureLiveTracking"/> had to re-apply max moving images (PerfOverlay).</summary>
        public static int liveTrackingReapplyCount { get; private set; }

        /// <summary>One-line image-tracking status, for the HUD's debug line.</summary>
        public string debugInfo
        {
            get
            {
                if (m_ImageManager == null)
                    return "img: no manager";
                var sub = m_ImageManager.subsystem;
                var lib = m_ImageManager.referenceLibrary;
                var cand = m_Candidate;
                var cam = Camera.main;
                var dist = cand != null && cam != null
                    ? $" {Vector3.Distance(cam.transform.position, cand.transform.position):0.00}m size {cand.size.x * 100f:0}cm"
                    : "";
                return $"img mgr:{(m_ImageManager.enabled ? "on" : "OFF")} " +
                       $"sub:{(sub == null ? "none" : sub.running ? "run" : "stopped")} " +
                       $"lib:{(lib == null ? "null" : lib.count.ToString())} " +
                       $"live:{m_ImageManager.currentMaxNumberOfMovingImages} " +
                       $"n:{m_ImageManager.trackables.count} added:{m_AddedCount} " +
                       $"{(cand == null ? "-" : cand.trackingState.ToString())}{dist}";
            }
        }

        void Awake()
        {
            var origin = FindAnyObjectByType<XROrigin>();
            if (origin == null)
            {
                Debug.LogError("MarkerPlacer: no XROrigin in scene, marker placement disabled.", this);
                enabled = false;
                return;
            }

            if (!origin.TryGetComponent(out m_AnchorManager))
                m_AnchorManager = origin.gameObject.AddComponent<ARAnchorManager>();
        }

        void OnEnable()
        {
            if (m_ImageManager != null)
                m_ImageManager.trackablesChanged.AddListener(OnTrackablesChanged);
        }

        void OnDisable()
        {
            if (m_ImageManager != null)
                m_ImageManager.trackablesChanged.RemoveListener(OnTrackablesChanged);
            ResetWindow();
            m_Candidate = null;
        }

        void OnTrackablesChanged(ARTrackablesChangedEventArgs<ARTrackedImage> args)
        {
            foreach (var image in args.added)
            {
                m_Candidate = image;
                m_AddedCount++;
            }
            foreach (var image in args.updated)
                m_Candidate = image;
            foreach (var pair in args.removed)
            {
                if (pair.Value == m_Candidate)
                {
                    m_Candidate = null;
                    ResetWindow();
                }
            }
        }

        void Update()
        {
            EnsureLiveTracking();

            // Locked (HUD) or paused (Home screen): no placement. The tracking workaround above has already run.
            if (placementBlocked)
            {
                ResetWindow();
                return;
            }

            // Same gate as SmarakHUD; also covers a tap-placed monument.
            if (m_Pending || FindAnyObjectByType<MonumentLayers>() != null)
            {
                state = State.Placed;
                ResetWindow();
                return;
            }

            // ARKit keeps an out-of-view image as Limited at its last pose: only Tracking counts.
            var image = m_Candidate;
            if (image == null || image.trackingState != TrackingState.Tracking)
            {
                state = State.Searching;
                ResetWindow();
                return;
            }

            var position = image.transform.position;
            var rotation = image.transform.rotation;
            if (!m_WindowOpen ||
                (position - m_WindowOrigin).sqrMagnitude > m_MaxJitterMetres * m_MaxJitterMetres ||
                Quaternion.Angle(rotation, m_WindowRotation) > m_MaxJitterDegrees)
            {
                m_WindowOpen = true;
                m_WindowStart = Time.unscaledTime;
                m_WindowOrigin = position;
                m_WindowRotation = rotation;
            }

            state = State.MarkerSeen;
            if (Time.unscaledTime - m_WindowStart >= m_StableSeconds)
                Place(image);
        }

        void ResetWindow() => m_WindowOpen = false;

        /// <summary>
        /// Workaround for AR Foundation 6.7.1: when the manager loads its serialized library through the new
        /// async path (ARTrackedImageManager.CreateLibraryFromSerializedAsync), it never applies
        /// Max Number Of Moving Images, so ARKit runs with maximumNumberOfTrackedImages = 0 (detect-only).
        /// Detect-only images stay Limited and never reach Tracking. Re-apply it once the library is live.
        /// </summary>
        void EnsureLiveTracking()
        {
            if (m_ImageManager == null || !m_ImageManager.enabled)
                return;
            var sub = m_ImageManager.subsystem;
            if (sub == null || !sub.running || sub.imageLibrary == null)
                return;
            if (m_ImageManager.descriptor == null || !m_ImageManager.descriptor.supportsMovingImages)
                return;
            if (sub.requestedMaxNumberOfMovingImages < 1)
            {
                m_ImageManager.requestedMaxNumberOfMovingImages = 1;
                liveTrackingReapplyCount++;
            }
        }

        void Place(ARTrackedImage image)
        {
            ResetWindow();
            if (placementBlocked || m_MonumentPrefab == null || m_AnchorManager == null)
                return;

            // A tap-spawned monument may have appeared earlier this frame.
            if (FindAnyObjectByType<MonumentLayers>() != null)
                return;

            var pose = ComputePose(image.transform);
            var monument = Instantiate(m_MonumentPrefab, m_PendingParent);
            monument.transform.SetPositionAndRotation(pose.position, pose.rotation);
            monument.transform.localScale = Vector3.one * m_Scale;

            AnchorAsync(monument, pose);
        }

        Pose ComputePose(Transform image)
        {
            // Image "top" direction on the floor plane.
            var top = Vector3.ProjectOnPlane(image.forward, Vector3.up);
            if (top.magnitude < k_MinHorizontal)
                top = Vector3.ProjectOnPlane(-image.up, Vector3.up);
            if (top.sqrMagnitude < 1e-6f)
                top = Vector3.forward;

            // The viewer stands at the bottom edge, so the Taj's front (+Z) faces away from the top.
            var rotation = Quaternion.LookRotation(-top.normalized, Vector3.up) * Quaternion.Euler(0f, m_YawOffsetDegrees, 0f);
            return new Pose(image.position, rotation);
        }

        async void AnchorAsync(GameObject monument, Pose pose)
        {
            m_Pending = true;
            try
            {
                var result = await m_AnchorManager.TryAddAnchorAsync(pose);

                if (!result.status.IsSuccess())
                {
                    Debug.LogWarning("MarkerPlacer: could not create anchor, monument left unanchored.", monument);
                    return;
                }

                var anchor = result.value;
                if (monument == null)
                {
                    // Reset or Delete destroyed it while the anchor was being created.
                    AnchoredObject.RemoveAnchor(anchor, m_AnchorManager);
                    return;
                }

                monument.transform.SetParent(anchor.transform, worldPositionStays: true);
                monument.AddComponent<AnchoredObject>().anchor = anchor;
            }
            finally
            {
                m_Pending = false;
            }
        }
    }
}
