using UnityEngine;
using UnityEngine.UIElements;

namespace Smarak.AR
{
    /// <summary>
    /// The UI Toolkit Home screen ("Smarak UI" UIDocument, Screens/Home.uxml). <see cref="AppFlow"/> owns the state
    /// (which screen, fade alpha, the "Did you know?" fact); this view polls it every frame:
    /// <list type="bullet">
    /// <item>shown while Home is up or fading, and only on the planner's main page (the form, route and tips are their
    /// own UI Toolkit screens),</item>
    /// <item>opacity follows <see cref="AppFlow.homeAlpha"/>; the screen stays pickable until it is hidden, so it swallows
    /// every touch while fading out (no tap reaches the table during the fade).</item>
    /// </list>
    /// </summary>
    /// <remarks>Built and wired by Smarak > Build App (AppBuilder calls UiToolkitBuilder).</remarks>
    [RequireComponent(typeof(UIDocument))]
    [DefaultExecutionOrder(200)] // kept from before; LateUpdate already runs after AppFlow's fade step, so no ghost frame of Home over the HUD
    public class HomeScreen : MonoBehaviour
    {
        public const string k_Screen = "home-screen", k_Fact = "home-fact", k_Plan = "plan-button",
            k_Explore = "explore-button";

        [SerializeField] AppFlow m_Flow;
        [SerializeField] VisitPlanner m_Planner;

        UIDocument m_Doc;
        VisualElement m_Screen;
        Label m_Fact;
        VisualElement m_FactCard;
        Button m_PlanButton, m_ExploreButton;
        string m_ShownFact;

        void OnEnable()
        {
            m_Doc = GetComponent<UIDocument>();
            UiPointer.Register(m_Doc);
            var root = m_Doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore; // the TemplateContainer fills the screen; the Home screen picks
            Populate(root);
            m_Screen = root.Q(k_Screen);
            m_Fact = root.Q<Label>(k_Fact);
            m_FactCard = root.Q("home-fact-card");
            m_PlanButton = root.Q<Button>(k_Plan);
            m_ExploreButton = root.Q<Button>(k_Explore);
            m_PlanButton.clicked += OnPlan;
            m_ExploreButton.clicked += OnExplore;
            m_ShownFact = "\0"; // sentinel: the first Update always applies the fact (even a null one)
        }

        void OnDisable()
        {
            UiPointer.Unregister(m_Doc);
            if (m_PlanButton != null) m_PlanButton.clicked -= OnPlan;
            if (m_ExploreButton != null) m_ExploreButton.clicked -= OnExplore;
        }

        /// <summary>Icon glyphs (private-use code points can't live in UXML). Also called by the render check.</summary>
        public static void Populate(VisualElement root)
        {
            root.Q<Label>("home-fact-icon").text = Icons.Info;
            root.Q<Label>("home-hint-icon").text = Icons.Info;
            root.Q<Label>("step-icon-1").text = Icons.Scan;
            root.Q<Label>("step-icon-2").text = Icons.Layers;
            root.Q<Label>("step-icon-3").text = Icons.Touch;
            root.Q<Label>("plan-icon").text = Icons.Map;
            root.Q<Label>("explore-icon").text = Icons.ViewAR;
        }

        void Start()
        {
            // No planner data: VisitPlanner logs it and Plan My Visit is hidden (as on the old Home).
            m_PlanButton.style.display = m_Planner != null && m_Planner.hasData ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void OnPlan()
        {
            if (m_Flow.current == AppFlow.AppScreen.Home && m_Planner != null)
                m_Planner.OpenForm();
        }

        void OnExplore() => m_Flow.ShowAR();

        // LateUpdate, not Update: a planner Back tap handled anywhere in this frame's Updates hides its (opaque) screen at
        // once, and Home must show in the same frame, or one frame of camera feed flashes through (no backdrop since Phase 7).
        void LateUpdate()
        {
            var alpha = m_Flow.homeAlpha;
            var show = alpha > 0f && (m_Planner == null || m_Planner.onMainPage);
            m_Screen.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (show)
                m_Screen.style.opacity = alpha;

            var fact = m_Flow.homeFact;
            if (!ReferenceEquals(fact, m_ShownFact))
            {
                m_ShownFact = fact;
                m_Fact.text = fact ?? "";
                m_FactCard.style.display = string.IsNullOrEmpty(fact) ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }
    }
}
