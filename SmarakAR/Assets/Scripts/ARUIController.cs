using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Smarak.AR
{
    public class ARUIController : MonoBehaviour
    {
        [Header("Manager References")]
        [SerializeField] private ARPlacementManager placementManager;

        [Header("UI Elements")]
        [SerializeField] private TMP_Text instructionText;
        [SerializeField] private Slider scaleSlider;
        [SerializeField] private Slider reconstructionSlider;
        [SerializeField] private Button resetButton;
        [SerializeField] private Button togglePlanesButton;
        [SerializeField] private GameObject controlsPanel;

        private bool planesVisible = true;

        private void Start()
        {
            if (scaleSlider != null)
            {
                scaleSlider.onValueChanged.AddListener(OnScaleChanged);
            }

            if (reconstructionSlider != null)
            {
                reconstructionSlider.onValueChanged.AddListener(OnReconstructionChanged);
            }

            if (resetButton != null)
            {
                resetButton.onClick.AddListener(OnResetClicked);
            }

            if (togglePlanesButton != null)
            {
                togglePlanesButton.onClick.AddListener(OnTogglePlanesClicked);
            }
        }

        private void Update()
        {
            UpdateUIState();
        }

        private void UpdateUIState()
        {
            if (placementManager == null) return;

            if (!placementManager.IsMonumentPlaced)
            {
                if (instructionText != null)
                {
                    instructionText.text = "Move device to find a surface, then tap to place Taj Mahal.";
                }

                if (controlsPanel != null)
                {
                    controlsPanel.SetActive(false);
                }
            }
            else
            {
                if (instructionText != null)
                {
                    instructionText.text = "Pinch to scale • Twist to rotate • Drag to move";
                }

                if (controlsPanel != null)
                {
                    controlsPanel.SetActive(true);
                }
            }
        }

        private void OnScaleChanged(float value)
        {
            if (placementManager != null)
            {
                placementManager.SetMonumentScale(value);
            }
        }

        private void OnReconstructionChanged(float value)
        {
            if (placementManager != null && placementManager.SpawnedMonument != null)
            {
                var layerCtrl = placementManager.SpawnedMonument.GetComponent<MonumentLayerController>();
                if (layerCtrl != null)
                {
                    layerCtrl.SetReconstructionProgress(value);
                }
            }
        }

        private void OnResetClicked()
        {
            if (placementManager != null)
            {
                placementManager.ResetPlacement();
            }

            if (scaleSlider != null) scaleSlider.value = 0.05f;
            if (reconstructionSlider != null) reconstructionSlider.value = 1.0f;
        }

        private void OnTogglePlanesClicked()
        {
            planesVisible = !planesVisible;
            if (placementManager != null)
            {
                placementManager.SetPlanesActive(planesVisible);
            }

            if (togglePlanesButton != null)
            {
                var text = togglePlanesButton.GetComponentInChildren<TMP_Text>();
                if (text != null)
                {
                    text.text = planesVisible ? "Hide Planes" : "Show Planes";
                }
            }
        }
    }
}
