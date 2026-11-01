using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Smarak.AR
{
    [RequireComponent(typeof(ARRaycastManager))]
    public class ARPlacementManager : MonoBehaviour
    {
        [Header("Placement Target")]
        [Tooltip("The monument prefab or model to instantiate when placing.")]
        [SerializeField] private GameObject monumentPrefab;

        [Header("Placement Reticle (Optional)")]
        [Tooltip("Optional visual indicator showing where the monument will be placed on a plane.")]
        [SerializeField] private GameObject placementIndicator;

        [Header("Scale Settings")]
        [Tooltip("Default scale factor for tabletop AR view (e.g., 0.05 for ~30cm model).")]
        [SerializeField] private float defaultScale = 0.05f;
        [SerializeField] private float minScale = 0.01f;
        [SerializeField] private float maxScale = 1.0f;

        private ARRaycastManager raycastManager;
        private ARPlaneManager planeManager;
        private GameObject spawnedMonument;
        private Pose currentPlacementPose;
        private bool isPoseValid = false;
        private bool isMonumentPlaced = false;

        private static readonly List<ARRaycastHit> hits = new List<ARRaycastHit>();

        // Gesture tracking
        private float initialPinchDistance;
        private Vector3 initialScale;

        public GameObject SpawnedMonument => spawnedMonument;
        public bool IsMonumentPlaced => isMonumentPlaced;

        private void Awake()
        {
            raycastManager = GetComponent<ARRaycastManager>();
            planeManager = GetComponent<ARPlaneManager>();
        }

        private void Start()
        {
            if (placementIndicator != null)
            {
                placementIndicator.SetActive(false);
            }
        }

        private void Update()
        {
            UpdatePlacementPose();
            UpdatePlacementIndicator();

            if (!isMonumentPlaced)
            {
                HandlePlacementInput();
            }
            else
            {
                HandleManipulationGestures();
            }

            // Editor testing fallback with mouse
#if UNITY_EDITOR
            HandleEditorInput();
#endif
        }

        private void UpdatePlacementPose()
        {
            var screenCenter = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

            if (raycastManager.Raycast(screenCenter, hits, TrackableType.PlaneWithinPolygon | TrackableType.PlaneEstimated))
            {
                isPoseValid = true;
                currentPlacementPose = hits[0].pose;

                // Match camera forward orientation horizontally
                Vector3 cameraForward = Camera.main != null ? Camera.main.transform.forward : Vector3.forward;
                Vector3 cameraBearing = new Vector3(cameraForward.x, 0, cameraForward.z).normalized;
                currentPlacementPose.rotation = Quaternion.LookRotation(cameraBearing);
            }
            else
            {
                isPoseValid = false;
            }
        }

        private void UpdatePlacementIndicator()
        {
            if (placementIndicator == null) return;

            if (isPoseValid && !isMonumentPlaced)
            {
                placementIndicator.SetActive(true);
                placementIndicator.transform.SetPositionAndRotation(currentPlacementPose.position, currentPlacementPose.rotation);
            }
            else
            {
                placementIndicator.SetActive(false);
            }
        }

        private void HandlePlacementInput()
        {
            if (Input.touchCount > 0)
            {
                Touch touch = Input.GetTouch(0);

                // Ignore touch if interacting with UI
                if (UnityEngine.EventSystems.EventSystem.current != null &&
                    UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject(touch.fingerId))
                {
                    return;
                }

                if (touch.phase == TouchPhase.Began && isPoseValid)
                {
                    PlaceMonument(currentPlacementPose.position, currentPlacementPose.rotation);
                }
            }
        }

        public void PlaceMonument(Vector3 position, Quaternion rotation)
        {
            if (spawnedMonument == null && monumentPrefab != null)
            {
                spawnedMonument = Instantiate(monumentPrefab, position, rotation);
                spawnedMonument.transform.localScale = Vector3.one * defaultScale;
                isMonumentPlaced = true;

                if (placementIndicator != null)
                {
                    placementIndicator.SetActive(false);
                }
            }
            else if (spawnedMonument != null)
            {
                spawnedMonument.transform.position = position;
                spawnedMonument.transform.rotation = rotation;
                spawnedMonument.SetActive(true);
                isMonumentPlaced = true;
            }
        }

        private void HandleManipulationGestures()
        {
            if (spawnedMonument == null) return;

            // Two-finger Pinch to Scale and Rotate
            if (Input.touchCount == 2)
            {
                Touch t0 = Input.GetTouch(0);
                Touch t1 = Input.GetTouch(1);

                if (UnityEngine.EventSystems.EventSystem.current != null &&
                    (UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject(t0.fingerId) ||
                     UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject(t1.fingerId)))
                {
                    return;
                }

                if (t0.phase == TouchPhase.Began || t1.phase == TouchPhase.Began)
                {
                    initialPinchDistance = Vector2.Distance(t0.position, t1.position);
                    initialScale = spawnedMonument.transform.localScale;
                }
                else if (t0.phase == TouchPhase.Moved || t1.phase == TouchPhase.Moved)
                {
                    float currentDistance = Vector2.Distance(t0.position, t1.position);
                    if (Mathf.Abs(initialPinchDistance) > 0.001f)
                    {
                        float factor = currentDistance / initialPinchDistance;
                        float newScale = Mathf.Clamp(initialScale.x * factor, minScale, maxScale);
                        spawnedMonument.transform.localScale = Vector3.one * newScale;
                    }

                    // Two finger twist rotation
                    Vector2 prevDir = (t0.position - t0.deltaPosition) - (t1.position - t1.deltaPosition);
                    Vector2 currDir = t0.position - t1.position;
                    float angleDelta = Vector2.SignedAngle(prevDir, currDir);
                    spawnedMonument.transform.Rotate(Vector3.up, -angleDelta, Space.World);
                }
            }
            // One-finger Drag to reposition across planes
            else if (Input.touchCount == 1)
            {
                Touch touch = Input.GetTouch(0);

                if (UnityEngine.EventSystems.EventSystem.current != null &&
                    UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject(touch.fingerId))
                {
                    return;
                }

                if (touch.phase == TouchPhase.Moved)
                {
                    if (raycastManager.Raycast(touch.position, hits, TrackableType.PlaneWithinPolygon))
                    {
                        spawnedMonument.transform.position = hits[0].pose.position;
                    }
                }
            }
        }

#if UNITY_EDITOR
        private void HandleEditorInput()
        {
            if (Input.GetMouseButtonDown(0))
            {
                if (UnityEngine.EventSystems.EventSystem.current != null &&
                    UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject())
                {
                    return;
                }

                Ray ray = Camera.main != null ? Camera.main.ScreenPointToRay(Input.mousePosition) : new Ray(Vector3.up * 2, Vector3.down);
                Plane groundPlane = new Plane(Vector3.up, Vector3.zero);

                if (groundPlane.Raycast(ray, out float enter))
                {
                    Vector3 hitPoint = ray.GetPoint(enter);
                    if (!isMonumentPlaced)
                    {
                        PlaceMonument(hitPoint, Quaternion.identity);
                    }
                    else
                    {
                        spawnedMonument.transform.position = hitPoint;
                    }
                }
            }
        }
#endif

        public void SetMonumentScale(float scaleFactor)
        {
            if (spawnedMonument != null)
            {
                float clamped = Mathf.Clamp(scaleFactor, minScale, maxScale);
                spawnedMonument.transform.localScale = Vector3.one * clamped;
            }
        }

        public void ResetPlacement()
        {
            if (spawnedMonument != null)
            {
                Destroy(spawnedMonument);
                spawnedMonument = null;
            }
            isMonumentPlaced = false;
        }

        public void SetPlanesActive(bool active)
        {
            if (planeManager != null)
            {
                planeManager.enabled = active;
                foreach (var plane in planeManager.trackables)
                {
                    plane.gameObject.SetActive(active);
                }
            }
        }
    }
}
