using System;
using System.Collections.Generic;
using UnityEngine;

namespace Smarak.AR
{
    public class MonumentLayerController : MonoBehaviour
    {
        [System.Serializable]
        public class SubObjectGroup
        {
            public string groupName;
            public List<GameObject> objects = new List<GameObject>();
            [Range(0f, 1f)] public float minReconstructionLevel = 0f;
        }

        [Header("Reconstruction Phase (0 = Ruin/Base, 1 = Full Glory)")]
        [Range(0f, 1f)]
        [SerializeField] private float reconstructionProgress = 1.0f;

        [Header("Categorized Groups")]
        [SerializeField] private SubObjectGroup basePlinthGroup = new SubObjectGroup { groupName = "Base & Plinth", minReconstructionLevel = 0.0f };
        [SerializeField] private SubObjectGroup wallsArchesGroup = new SubObjectGroup { groupName = "Walls & Arches", minReconstructionLevel = 0.3f };
        [SerializeField] private SubObjectGroup mainDomeGroup = new SubObjectGroup { groupName = "Domes", minReconstructionLevel = 0.6f };
        [SerializeField] private SubObjectGroup minaretsGroup = new SubObjectGroup { groupName = "Minarets", minReconstructionLevel = 0.8f };

        private readonly List<SubObjectGroup> allGroups = new List<SubObjectGroup>();

        private void Awake()
        {
            AutoCategorizeChildObjects();
            allGroups.Clear();
            allGroups.Add(basePlinthGroup);
            allGroups.Add(wallsArchesGroup);
            allGroups.Add(mainDomeGroup);
            allGroups.Add(minaretsGroup);
            ApplyReconstructionProgress(reconstructionProgress);
        }

        /// <summary>
        /// Automatically parses the 54 sub-objects in the Taj Mahal model
        /// by name patterns and categorizes them into appropriate groups.
        /// </summary>
        public void AutoCategorizeChildObjects()
        {
            basePlinthGroup.objects.Clear();
            wallsArchesGroup.objects.Clear();
            mainDomeGroup.objects.Clear();
            minaretsGroup.objects.Clear();

            Transform[] children = GetComponentsInChildren<Transform>(true);

            foreach (Transform child in children)
            {
                if (child == transform) continue;

                string n = child.name.ToLower();

                // Domes & Spheres
                if (n.Contains("sphere") || (n.Contains("circle") && !n.Contains("circle.009") && !n.Contains("circle.010") && !n.Contains("circle.011")))
                {
                    mainDomeGroup.objects.Add(child.gameObject);
                }
                // Minarets (Cylinders and specific circles)
                else if (n.Contains("cylinder") || n.Contains("circle.009") || n.Contains("circle.010") || n.Contains("circle.011") || n.Contains("circle.012"))
                {
                    minaretsGroup.objects.Add(child.gameObject);
                }
                // Base & Floor Plinths
                else if (n.Contains("plane") && (n.Contains("plane.001") || n == "plane" || n.Contains("plane.006") || n.Contains("plane.008")))
                {
                    basePlinthGroup.objects.Add(child.gameObject);
                }
                // Walls, Arches, and Cubes
                else
                {
                    wallsArchesGroup.objects.Add(child.gameObject);
                }
            }
        }

        public void SetReconstructionProgress(float value)
        {
            reconstructionProgress = Mathf.Clamp01(value);
            ApplyReconstructionProgress(reconstructionProgress);
        }

        private void ApplyReconstructionProgress(float progress)
        {
            foreach (var group in allGroups)
            {
                bool isVisible = progress >= group.minReconstructionLevel;
                foreach (var obj in group.objects)
                {
                    if (obj != null)
                    {
                        obj.SetActive(isVisible);
                    }
                }
            }
        }

        public void ToggleMinarets(bool show)
        {
            foreach (var obj in minaretsGroup.objects)
            {
                if (obj != null) obj.SetActive(show);
            }
        }

        public void ToggleDomes(bool show)
        {
            foreach (var obj in mainDomeGroup.objects)
            {
                if (obj != null) obj.SetActive(show);
            }
        }

        public void ToggleWalls(bool show)
        {
            foreach (var obj in wallsArchesGroup.objects)
            {
                if (obj != null) obj.SetActive(show);
            }
        }

        public void ToggleBase(bool show)
        {
            foreach (var obj in basePlinthGroup.objects)
            {
                if (obj != null) obj.SetActive(show);
            }
        }
    }
}
