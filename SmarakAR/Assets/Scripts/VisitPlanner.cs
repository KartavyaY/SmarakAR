using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UIElements;       // for the Q<> extension methods (form, route and tips)
using UIE = UnityEngine.UIElements;

namespace Smarak.AR
{
    /// <summary>
    /// "Plan My Visit": three pages (<see cref="Page"/>) that this component switches between. Main: the UI Toolkit
    /// <see cref="HomeScreen"/> draws Home, and its Plan My Visit button calls <see cref="OpenForm"/>. Form: the UI Toolkit
    /// "plan-form-screen" (Screens/PlannerForm.uxml), bound by name like SmarakHUD (on enable, retried from Update,
    /// unbound on disable); it picks a start point, the time available, the day (Today / Tomorrow, with the weekday and
    /// any closure from <see cref="PlannerData.Place.closedOn"/>) and who is visiting. Route: the UI Toolkit "route-screen"
    /// (Screens/Route.uxml), bound the same way; a scrolling timeline of the stops <see cref="RoutePlanner"/> picks, with
    /// arrival times, time to spend and travel between them. A stop with an AR reconstruction (the Taj) gets "View in AR",
    /// which goes to AR via AppFlow. "Directions" opens Google Maps with the whole route. Tapping a stop card opens it
    /// (one at a time) to show a short fact and a map-pin button that opens that place in Google Maps.
    /// Guide's tips: the UI Toolkit "tips-screen" (Screens/Tips.uxml), a sub-state of the Route page (the route hides
    /// while it is open), bound the same way: one card per tip line, from Gemini or the offline tips.
    /// AppFlow deactivates this object in AR, which unbinds every screen; the route and tips on show are kept in fields
    /// and drawn again on rebind, so they are still there when you come back (a Gemini reply may land meanwhile).
    /// </summary>
    /// <remarks>Built and wired by Smarak > Build Demo HUD (HudBuilder + UiToolkitBuilder); references are serialized.</remarks>
    public class VisitPlanner : MonoBehaviour
    {
        static readonly int[] k_Hours = { 2, 4, 6, 8 };

        /// <summary>"Visiting as" chip labels, in chip order. Index 0 (Anyone) adds nothing to the tips prompt.</summary>
        public static readonly string[] k_Visitors = { "Anyone", "Family", "History fan", "Photos" };
        // Per visitor type: the sentence added to the Gemini prompt, and how the AI tag names the visit.
        static readonly string[] k_VisitorPrompt =
        {
            null,
            "The visitor is travelling with family, including children and older relatives; tailor the tips to them (pace, rest, keeping children interested).",
            "The visitor loves history; tailor the tips to the history, builders and architecture they will see.",
            "The visitor wants to take photographs; tailor the tips to the best light, angles and viewpoints at these times.",
        };
        static readonly string[] k_VisitorTag = { "this route", "a family visit", "a history fan", "a photo trip" };
        /// <summary>True when the visitor arrays line up and Anyone adds nothing. The builder fails the build otherwise.</summary>
        public static bool VisitorTablesValid =>
            k_VisitorPrompt.Length == k_Visitors.Length && k_VisitorTag.Length == k_Visitors.Length && k_VisitorPrompt[0] == null;
        /// <summary>Hint under a stop's time, closed / open. Public so the builder checks the font has the glyphs.</summary>
        public const string k_More = "More \u203A", k_Less = "Less \u2039";

        public enum Page { Main, Form, Route } // Main = 0: edit-mode render checks never run Awake

        // Form element names in PlannerForm.uxml (checked by UiToolkitBuilder). Per-item names: see StartName etc.
        public const string k_FormScreen = "plan-form-screen", k_FormBack = "plan-form-back", k_City = "plan-city",
            k_MakeRoute = "plan-make-route", k_OnClass = "plan-on";
        /// <summary>Start cards in PlannerForm.uxml; data with fewer starts hides the rest, more fails the build.</summary>
        public const int k_StartCards = 3, k_DayCount = 2;
        public static int hourCount => k_Hours.Length;
        /// <summary>Label of hour option <paramref name="i"/>: "2 h" ... and "Full day" for 8 h.</summary>
        public static string HourLabel(int i) => k_Hours[i] >= 8 ? "Full day" : $"{k_Hours[i]} h";
        public static string StartName(int i) => "plan-start-" + i;      // + "-name", "-icon"
        public static string HourName(int i) => "plan-hour-" + i;
        public static string DayName(int i) => "plan-day-" + i;          // + "-sub", "-closed", "-icon"
        public static string VisitorName(int i) => "plan-visitor-" + i;

        /// <summary>Every form element <see cref="BindForm"/> needs, for the builder's check and Bind's own.</summary>
        static readonly string[] k_FormIcons = { "plan-back-icon", "plan-city-icon", "plan-start-head-icon",
            "plan-time-head-icon", "plan-day-head-icon", "plan-visitor-head-icon", "plan-make-icon" };

        /// <summary>Buttons and labels by type: a wrong type must stop Bind before any handler is registered.</summary>
        static bool FormTypesOk(UIE.VisualElement root, out string bad)
        {
            bad = null;
            foreach (var n in new[] { k_FormBack, k_MakeRoute }) if (!(root.Q(n) is UIE.Button)) { bad = n; return false; }
            for (var i = 0; i < k_StartCards; i++) if (!(root.Q(StartName(i)) is UIE.Button)) { bad = StartName(i); return false; }
            for (var i = 0; i < k_Hours.Length; i++) if (!(root.Q(HourName(i)) is UIE.Button)) { bad = HourName(i); return false; }
            for (var i = 0; i < k_DayCount; i++) if (!(root.Q(DayName(i)) is UIE.Button)) { bad = DayName(i); return false; }
            for (var i = 0; i < k_Visitors.Length; i++) if (!(root.Q(VisitorName(i)) is UIE.Button)) { bad = VisitorName(i); return false; }
            foreach (var n in k_FormIcons) if (!(root.Q(n) is UIE.Label)) { bad = n; return false; }
            if (!(root.Q(k_City) is UIE.Label)) { bad = k_City; return false; }
            return true;
        }

        // Route element names in Route.uxml (checked by UiToolkitBuilder). Stop slots are built in C#: see BuildRouteSlots.
        public const string k_RouteScreen = "route-screen", k_RouteBack = "route-back", k_Directions = "route-directions",
            k_TipsOpen = "route-tips", k_RouteTitle = "route-title", k_RouteSub = "route-sub", k_RouteChip = "route-chip",
            k_RouteChipLabel = "route-chip-label", k_Notice = "route-notice", k_RouteList = "route-list",
            k_RouteLine = "route-line", k_Footnote = "route-footnote", k_Scroll = "route-scroll";
        static readonly string[] k_RouteIcons = { "route-back-icon", "route-dir-icon", "route-tips-icon", "route-sub-icon" };
        public static string RouteStopName(int i) => "route-stop-" + i;     // + "-open", "-ar", "-map", "-details", "-time", ...
        public static string RouteTravelName(int i) => "route-travel-" + i; // + "-text"

        public static IEnumerable<string> RouteRequired()
        {
            foreach (var n in new[] { k_RouteScreen, k_RouteBack, k_Directions, k_TipsOpen, k_RouteTitle, k_RouteSub, k_RouteChip,
                         k_RouteChipLabel, k_Notice, k_RouteList, k_RouteLine, k_Footnote, k_Scroll })
                yield return n;
            foreach (var n in k_RouteIcons) yield return n;
        }

        static bool RouteTypesOk(UIE.VisualElement root, out string bad)
        {
            bad = null;
            foreach (var n in new[] { k_RouteBack, k_Directions, k_TipsOpen }) if (!(root.Q(n) is UIE.Button)) { bad = n; return false; }
            foreach (var n in new[] { k_RouteTitle, k_RouteSub, k_RouteChipLabel, k_Notice, k_Footnote }) if (!(root.Q(n) is UIE.Label)) { bad = n; return false; }
            foreach (var n in k_RouteIcons) if (!(root.Q(n) is UIE.Label)) { bad = n; return false; }
            if (!(root.Q(k_Scroll) is UIE.ScrollView)) { bad = k_Scroll; return false; }
            return true;
        }

        // Tips element names in Tips.uxml (checked by UiToolkitBuilder). Cards: TipCardName(i) + "-num", "-text".
        public const string k_TipsScreen = "tips-screen", k_TipsBack = "tips-back", k_TipsDone = "tips-done",
            k_TipsTag = "tips-tag", k_TipsSub = "tips-sub", k_TipsNote = "tips-note", k_TipsScroll = "tips-scroll",
            k_TipLoadingClass = "tips-card--loading";
        /// <summary>Tip cards in Tips.uxml: the most tip lines shown (Gemini's reply and the offline tips are cut to this).</summary>
        public const int k_TipCards = 3;
        public static string TipCardName(int i) => "tips-card-" + i;
        static readonly string[] k_TipsIcons = { "tips-back-icon", "tips-tag-icon", "tips-done-icon" };
        public const string k_TipsLoadingTag = "Asking Gemini…", k_TipsOfflineTag = "Offline tips";
        const string k_TipsLoadingText = "Your guide is writing tips for this route.";
        const string k_TipsAiNote = "Written by AI, so it can be wrong. Check anything important on site.";
        /// <summary>The tag on AI tips for visitor type <paramref name="visitor"/> (index into <see cref="k_Visitors"/>).</summary>
        public static string AiTag(int visitor) => $"Written by Gemini AI for {k_VisitorTag[Mathf.Clamp(visitor, 0, k_VisitorTag.Length - 1)]}";
        /// <summary>The longest AI tag, for the render check's fit test.</summary>
        public static string LongestAiTag()
        {
            var best = "";
            for (var i = 0; i < k_VisitorTag.Length; i++) if (AiTag(i).Length > best.Length) best = AiTag(i);
            return best;
        }

        public static IEnumerable<string> TipsRequired()
        {
            foreach (var n in new[] { k_TipsScreen, k_TipsBack, k_TipsDone, k_TipsTag, k_TipsSub, k_TipsNote, k_TipsScroll })
                yield return n;
            foreach (var n in k_TipsIcons) yield return n;
            for (var i = 0; i < k_TipCards; i++) { yield return TipCardName(i); yield return TipCardName(i) + "-num"; yield return TipCardName(i) + "-text"; }
        }

        static bool TipsTypesOk(UIE.VisualElement root, out string bad)
        {
            bad = null;
            foreach (var n in new[] { k_TipsBack, k_TipsDone }) if (!(root.Q(n) is UIE.Button)) { bad = n; return false; }
            foreach (var n in new[] { k_TipsTag, k_TipsSub, k_TipsNote }) if (!(root.Q(n) is UIE.Label)) { bad = n; return false; }
            foreach (var n in k_TipsIcons) if (!(root.Q(n) is UIE.Label)) { bad = n; return false; }
            for (var i = 0; i < k_TipCards; i++)
                foreach (var s in new[] { "-num", "-text" }) if (!(root.Q(TipCardName(i) + s) is UIE.Label)) { bad = TipCardName(i) + s; return false; }
            if (!(root.Q(k_TipsScroll) is UIE.ScrollView)) { bad = k_TipsScroll; return false; }
            return true;
        }

        public static IEnumerable<string> FormRequired()
        {
            yield return k_FormScreen; yield return k_FormBack; yield return k_City; yield return k_MakeRoute;
            foreach (var icon in k_FormIcons) yield return icon;
            for (var i = 0; i < k_StartCards; i++) { yield return StartName(i); yield return StartName(i) + "-name"; yield return StartName(i) + "-icon"; }
            for (var i = 0; i < k_Hours.Length; i++) yield return HourName(i);
            for (var i = 0; i < k_DayCount; i++) { yield return DayName(i); yield return DayName(i) + "-sub"; yield return DayName(i) + "-closed"; yield return DayName(i) + "-icon"; }
            for (var i = 0; i < k_Visitors.Length; i++) yield return VisitorName(i);
        }

        [SerializeField] TextAsset m_Data;
        [SerializeField] AppFlow m_Flow;
        [SerializeField, Tooltip("The \"Smarak UI\" UIDocument (Root.uxml), which holds the planner form.")]
        UIE.UIDocument m_Ui;

        [Header("uGUI, inside the Home canvas")]
        [SerializeField] GameObject m_MainPage;

        public PlannerData data => m_Parsed ??= m_Data != null ? PlannerData.Parse(m_Data.text) : null;
        /// <summary>False when the planner data is missing or invalid: Home hides Plan My Visit.</summary>
        public bool hasData => data != null;
        public Page page => m_Page;
        /// <summary>True on the main page, i.e. no planner page is up and the (UI Toolkit) Home shows.</summary>
        public bool onMainPage => m_Page == Page.Main;

        PlannerData m_Parsed;
        Page m_Page;
        int m_Start;
        int m_Hour = 1; // 4 h
        int m_Day;      // 0 = today, 1 = tomorrow
        int m_Visitor;  // index into k_Visitors, chosen on the form
        int m_RouteVisitor; // the visitor type the route on show (and its tips) was made for
        int m_TipsRequest;      // bumped per route: a late reply for an older route is dropped
        string m_OfflineTips;
        string m_RouteUrl;      // Google Maps directions for the route on show; null when it has no stops
        bool m_TipsOpen;

        // The route on show (kept while unbound, drawn by RenderRoute).
        RoutePlanner.Route m_Route;
        string m_RouteTitleText, m_RouteSubText, m_NoticeText, m_FootnoteText;
        int m_OpenStop = -1;    // the stop card showing its details, or -1

        public enum TipsState { Loading, AI, Offline }
        // The tips on show (kept while unbound, drawn by RenderTips).
        TipsState m_TipsState = TipsState.Offline;
        string m_AiTips;        // raw Gemini reply for TipsState.AI (cleaned when drawn, so a reply that lands in AR
                                // is cleaned with the real font on rebind)
        string m_TipsSubText;
        bool m_TipsFontResolved; // false until a draw has cleaned AI tips with the resolved tip font (Update redraws until then)

        // Form view (null until BindForm succeeds; cleared on disable).
        UIE.VisualElement m_FormScreen;
        UIE.Button m_FormBackButton, m_MakeRouteButton;
        UIE.Button[] m_StartButtons, m_HourButtons, m_DayButtons, m_VisitorButtons;
        readonly List<(UIE.Button, Action)> m_FormHandlers = new List<(UIE.Button, Action)>();
        bool m_BindErrorLogged;
        bool formBound => m_FormScreen != null;

        // Route view (null until BindRoute succeeds; cleared on disable).
        UIE.VisualElement m_RouteScreen;
        UIE.ScrollView m_Scroll;
        ScrollInertia m_Inertia; // per-frame flick glide (the built-in one ticks every ~30 ms and looks choppy)
        int m_SlotCount;
        readonly List<(UIE.Button, Action)> m_RouteHandlers = new List<(UIE.Button, Action)>();
        bool m_RouteErrorLogged;
        bool routeBound => m_RouteScreen != null;

        // Tips view (null until BindTips succeeds; cleared on disable).
        UIE.VisualElement m_TipsScreen;
        UIE.ScrollView m_TipsScrollView;
        ScrollInertia m_TipsInertia;
        readonly List<(UIE.Button, Action)> m_TipsHandlers = new List<(UIE.Button, Action)>();
        bool m_TipsErrorLogged;
        bool tipsBound => m_TipsScreen != null;
        float m_ShownAlpha = -1f;

        void Awake()
        {
            m_Parsed = m_Data != null ? PlannerData.Parse(m_Data.text) : null;
            if (m_Parsed == null)
            {
                Debug.LogWarning("VisitPlanner: planner data missing or invalid; Plan My Visit is hidden.", this);
            }
            ShowPage(Page.Main);
        }

        void OnEnable()
        {
            m_ShownAlpha = -1f;
            BindForm();
            BindRoute();
            BindTips();
        }

        void OnDisable()
        {
            UnbindForm();
            UnbindRoute();
            UnbindTips();
        }

        void Update()
        {
            if (!formBound)
                BindForm(); // the UIDocument may build its tree after our OnEnable
            if (!routeBound)
                BindRoute();
            if (!tipsBound)
                BindTips();
            else if (!m_TipsFontResolved && m_TipsState == TipsState.AI)
                RenderTips(); // first draw ran before the style pass: clean again with the real font
            if (m_Inertia != null && m_Page == Page.Route && !m_TipsOpen)
                m_Inertia.Tick(ScrollInertia.PointerDown(), Time.unscaledDeltaTime);
            if (m_TipsInertia != null && m_Page == Page.Route && m_TipsOpen)
                m_TipsInertia.Tick(ScrollInertia.PointerDown(), Time.unscaledDeltaTime);
            // Fade with the Home canvas (View in AR fades it out before AppFlow deactivates this object), like HomeScreen.
            var alpha = currentAlpha;
            if (!Mathf.Approximately(alpha, m_ShownAlpha))
            {
                m_ShownAlpha = alpha;
                if (formBound) m_FormScreen.style.opacity = alpha;
                if (routeBound) m_RouteScreen.style.opacity = alpha;
                if (tipsBound) m_TipsScreen.style.opacity = alpha;
            }
        }

        // ---- Form (UI Toolkit) ----------------------------------------------------------------------------

        /// <summary>Icon glyphs that don't depend on data (private-use code points can't live in UXML). Also called by the builder.</summary>
        public static void PopulateForm(UIE.VisualElement root)
        {
            root.Q<UIE.Label>("plan-back-icon").text = Icons.Back;
            root.Q<UIE.Label>("plan-city-icon").text = Icons.Place;
            root.Q<UIE.Label>("plan-start-head-icon").text = Icons.TripOrigin;
            root.Q<UIE.Label>("plan-time-head-icon").text = Icons.Schedule;
            root.Q<UIE.Label>("plan-day-head-icon").text = Icons.Calendar;
            root.Q<UIE.Label>("plan-visitor-head-icon").text = Icons.Group;
            root.Q<UIE.Label>("plan-make-icon").text = Icons.ArrowForward;
            root.Q<UIE.Label>(DayName(0) + "-icon").text = Icons.Sunny;
            root.Q<UIE.Label>(DayName(1) + "-icon").text = Icons.Event;
        }

        /// <summary>Icon for a start card, from its id: the Taj gate, the fort, the station, else a pin.</summary>
        public static string StartIcon(string id)
        {
            id = id ?? "";
            if (id.Contains("taj")) return Icons.Mosque;
            if (id.Contains("fort")) return Icons.Fort;
            if (id.Contains("cantt") || id.Contains("station") || id.Contains("rail")) return Icons.Train;
            return Icons.Place;
        }

        /// <summary>
        /// Finds the form elements, hooks them up, fills the data-driven text and pushes the current selection and page.
        /// Retried from Update until the UIDocument has built its tree (UiToolkitBuilder checks every name exists).
        /// </summary>
        bool BindForm()
        {
            if (formBound)
                return true;
            var root = m_Ui != null ? m_Ui.rootVisualElement : null;
            var screen = root?.Q(k_FormScreen);
            if (screen == null)
            {
                if (m_Ui == null && !m_BindErrorLogged)
                {
                    m_BindErrorLogged = true;
                    Debug.LogError("VisitPlanner: no UIDocument wired (run Smarak > Build Demo HUD); the form can't show.", this);
                }
                return false; // tree not built yet: retried from Update
            }
            foreach (var name in FormRequired())
                if (root.Q(name) == null)
                {
                    if (!m_BindErrorLogged) { m_BindErrorLogged = true; Debug.LogError($"VisitPlanner: PlannerForm.uxml has no '{name}'", this); }
                    return false; // nothing registered yet, so a retry can't double up handlers
                }
            if (!FormTypesOk(root, out var wrongType))
            {
                if (!m_BindErrorLogged) { m_BindErrorLogged = true; Debug.LogError($"VisitPlanner: PlannerForm.uxml '{wrongType}' has the wrong element type", this); }
                return false;
            }

            PopulateForm(root);
            var starts = data != null ? data.starts : Array.Empty<PlannerData.Start>();
            root.Q<UIE.Label>(k_City).text = data != null ? data.city : "";
            m_StartButtons = new UIE.Button[k_StartCards];
            for (var i = 0; i < k_StartCards; i++)
            {
                var b = m_StartButtons[i] = root.Q<UIE.Button>(StartName(i));
                var has = i < starts.Length;
                b.style.display = has ? UIE.DisplayStyle.Flex : UIE.DisplayStyle.None;
                if (!has) continue;
                root.Q<UIE.Label>(StartName(i) + "-name").text = starts[i].name;
                root.Q<UIE.Label>(StartName(i) + "-icon").text = StartIcon(starts[i].id);
                var k = i;
                On(m_FormHandlers, b, () => { m_Start = k; UpdateChips(); });
            }
            m_HourButtons = new UIE.Button[k_Hours.Length];
            for (var i = 0; i < k_Hours.Length; i++)
            {
                var b = m_HourButtons[i] = root.Q<UIE.Button>(HourName(i));
                var label = b.Q<UIE.Label>();
                if (label != null) label.text = HourLabel(i);
                var k = i;
                On(m_FormHandlers, b, () => { m_Hour = k; UpdateChips(); });
            }
            m_DayButtons = new UIE.Button[k_DayCount];
            for (var i = 0; i < k_DayCount; i++) { var k = i; On(m_FormHandlers, m_DayButtons[i] = root.Q<UIE.Button>(DayName(i)), () => { m_Day = k; UpdateChips(); }); }
            m_VisitorButtons = new UIE.Button[k_Visitors.Length];
            for (var i = 0; i < k_Visitors.Length; i++)
            {
                var b = m_VisitorButtons[i] = root.Q<UIE.Button>(VisitorName(i));
                var label = b.Q<UIE.Label>();
                if (label != null) label.text = k_Visitors[i];
                var k = i;
                On(m_FormHandlers, b, () => SetVisitor(k));
            }
            On(m_FormHandlers, m_FormBackButton = root.Q<UIE.Button>(k_FormBack), () => ShowPage(Page.Main));
            On(m_FormHandlers, m_MakeRouteButton = root.Q<UIE.Button>(k_MakeRoute), MakeRoute);

            m_FormScreen = screen;
            m_FormScreen.style.opacity = currentAlpha;
            RefreshDays(DateTime.Now);
            UpdateChips();
            ApplyPage();
            return true;
        }

        static void On(List<(UIE.Button, Action)> handlers, UIE.Button b, Action a)
        {
            b.clicked += a;
            handlers.Add((b, a));
        }

        void UnbindForm()
        {
            if (!formBound)
                return;
            m_FormScreen.style.display = UIE.DisplayStyle.None;
            foreach (var (b, a) in m_FormHandlers)
                b.clicked -= a;
            m_FormHandlers.Clear();
            m_FormScreen = null;
            m_FormBackButton = m_MakeRouteButton = null;
            m_StartButtons = m_HourButtons = m_DayButtons = m_VisitorButtons = null;
        }

        /// <summary>
        /// The form shows only on the Form page, the route only on the Route page with the tips closed, the tips only on
        /// the Route page with the tips open.
        /// </summary>
        void ApplyPage()
        {
            if (formBound)
                SetDisplay(m_FormScreen, m_Page == Page.Form);
            if (routeBound)
                SetDisplay(m_RouteScreen, m_Page == Page.Route && !(m_TipsOpen && tipsBound)); // never blank: unbound tips leave the route up
            if (tipsBound)
                SetDisplay(m_TipsScreen, m_Page == Page.Route && m_TipsOpen);
        }

        static void SetDisplay(UIE.VisualElement e, bool show)
        {
            var display = show ? UIE.DisplayStyle.Flex : UIE.DisplayStyle.None;
            if (e.style.display != display)
                e.style.display = display;
        }

        /// <summary>
        /// Day cards: the weekday under Today / Tomorrow and, when a sight is closed that day (PlannerData closedOn), a
        /// line saying so. Called when the form binds or opens; public so the render check can force a Friday.
        /// </summary>
        public void RefreshDays(DateTime today)
        {
            if (!formBound)
                return;
            var inv = CultureInfo.InvariantCulture; // English day names whatever the phone's language
            for (var i = 0; i < k_DayCount; i++)
            {
                var date = today.Date.AddDays(i);
                m_FormScreen.Q<UIE.Label>(DayName(i) + "-sub").text = date.ToString("dddd", inv);
                var closed = m_FormScreen.Q<UIE.Label>(DayName(i) + "-closed");
                var note = ClosedNote(date.DayOfWeek);
                closed.text = note ?? "";
                closed.style.display = note != null ? UIE.DisplayStyle.Flex : UIE.DisplayStyle.None;
            }
        }

        /// <summary>"Taj Mahal closed", "2 sights closed", or null when every place is open on that day.</summary>
        public string ClosedNote(DayOfWeek day)
        {
            if (data == null)
                return null;
            var names = new List<string>();
            foreach (var p in data.places)
                if (PlannerData.IsClosed(p, day)) // same rule as the route (case-insensitive)
                    names.Add(p.name);
            return names.Count == 0 ? null : names.Count == 1 ? $"{names[0]} closed" : $"{names.Count} sights closed";
        }

        /// <summary>Plan My Visit (Home): the form page.</summary>
        public void OpenForm()
        {
            // Never leave Home for a form that can't draw (no UIDocument, bad UXML): Home would hide with nothing on top.
            if (formBound || BindForm())
                ShowPage(Page.Form);
        }

        public void ShowPage(Page page)
        {
            m_Page = page;
            m_MainPage.SetActive(page == Page.Main);
            OpenTips(false); // also applies the page
            if (page == Page.Form)
                RefreshDays(DateTime.Now); // the app may have been open since yesterday
            ApplyPage();
        }

        /// <summary>
        /// Opens / closes the Guide's tips page; the route screen hides while it is open. Opening does nothing unless the
        /// tips screen binds (the route would hide with nothing on top). Each open starts at the top.
        /// </summary>
        public void OpenTips(bool open)
        {
            if (open && !(tipsBound || BindTips()))
                open = false;
            var opening = open && m_Page == Page.Route && !m_TipsOpen;
            m_TipsOpen = open && m_Page == Page.Route;
            if (opening)
                m_Inertia?.Stop();
            if (opening && m_TipsScrollView != null)
            {
                m_TipsScrollView.scrollOffset = Vector2.zero;
                m_TipsInertia?.Stop();
            }
            if (!m_TipsOpen)
                m_TipsInertia?.Stop();
            ApplyPage();
        }

        /// <summary>True while the Guide's tips page is open. For the render check.</summary>
        public bool tipsOpen => m_TipsOpen;

        /// <summary>Selects a "Visiting as" chip. Public so the editor render check can show a choice without tapping.</summary>
        public void SetVisitor(int index)
        {
            m_Visitor = Mathf.Clamp(index, 0, k_Visitors.Length - 1);
            UpdateChips();
        }

        void MakeRoute()
        {
            if (m_Parsed == null)
                return;
            var now = DateTime.Now;
            var date = now.Date.AddDays(m_Day);
            var start = m_Parsed.starts[Mathf.Clamp(m_Start, 0, m_Parsed.starts.Length - 1)];
            var hours = k_Hours[Mathf.Clamp(m_Hour, 0, k_Hours.Length - 1)];
            // Today starts no earlier than now (rounded up to the quarter hour); tomorrow at the usual start.
            var startMinute = RoutePlanner.StartMinute(m_Parsed, m_Day == 0, now);
            var route = RoutePlanner.Plan(m_Parsed, start.id, hours * 60, date.DayOfWeek, startMinute);
            Show(route, start.name, hours, date);
            ShowPage(Page.Route);
        }

        /// <summary>Fills the route page. Public so the editor render check can show a route without tapping.</summary>
        public void Show(RoutePlanner.Route route, string startName, int hours, DateTime date)
        {
            if (m_Parsed == null && m_Data != null)
                m_Parsed = PlannerData.Parse(m_Data.text); // editor render check calls this without Awake
            m_Route = route;
            m_OpenStop = -1;
            m_RouteTitleText = $"Your {hours}-hour route";
            var inv = CultureInfo.InvariantCulture; // English day names whatever the phone's language
            m_RouteSubText = $"From {startName} \u00B7 {date.ToString("ddd d MMM", inv)} \u00B7 starts {RoutePlanner.Clock(route.startMinute)}";

            m_NoticeText = route.stops.Count == 0
                ? (route.budgetMinutes < 60 ? "Too late to start today. Try Tomorrow." : "No stop fits in this time. Try more hours.")
                : route.budgetMinutes < hours * 60
                    ? $"Sights close around {RoutePlanner.Clock(m_Parsed.dayEndMinutes)}, so this plan uses {RoutePlanner.Duration(route.budgetMinutes)}."
                    : null;

            var notes = new List<string>();
            foreach (var c in route.closed)
                notes.Add($"{c.name} is closed on {date.ToString("dddd", inv)}s.");
            notes.Add(m_Parsed.travelNote);
            m_FootnoteText = string.Join(" ", notes);

            // Google Maps: directions through every stop in order, from the chosen start.
            var start = Array.Find(m_Parsed.starts, x => x.id == route.startId);
            var stopQueries = new List<string>();
            foreach (var s in route.stops) stopQueries.Add(s.place.maps);
            m_RouteUrl = route.stops.Count > 0 ? RouteUrl(start != null ? start.maps : null, stopQueries) : null;

            RenderRoute();
            if (m_Scroll != null)
                m_Scroll.scrollOffset = Vector2.zero; // a new route starts at the top
            m_Inertia?.Stop();

            // Guide's tips: ask Gemini for this route (in play mode, with a key); the offline tips are always ready.
            m_TipsRequest++;
            m_RouteVisitor = Mathf.Clamp(m_Visitor, 0, k_Visitors.Length - 1);
            m_TipsSubText = $"For your {hours}-hour route from {startName}, {date.ToString("dddd", inv)}.";
            OpenTips(false);
            m_OfflineTips = OfflineTips(route);
            m_AiTips = null;
            m_TipsState = TipsState.Offline;
            RenderTips();
            if (route.stops.Count == 0)
                return;
            if (Application.isPlaying && GeminiClient.HasKey)
            {
                SetTips(TipsState.Loading);
                RequestTips(TipsPrompt(route, startName, date), m_TipsRequest);
            }
            else
                SetTips(TipsState.Offline);
        }

        async void RequestTips(string prompt, int request)
        {
            string text = null;
            try { text = await GeminiClient.Generate(prompt); }
            catch (Exception e) { Debug.LogWarning($"VisitPlanner: tips request failed: {e.Message}"); }
            if (this == null || request != m_TipsRequest)
                return; // destroyed, or a newer route was made meanwhile
            try { SetTips(TipsState.AI, text); } // raw: RenderTips cleans it with the tip font once the page is bound
            catch (Exception e)
            {
                Debug.LogWarning($"VisitPlanner: showing tips failed: {e.Message}");
                try { SetTips(TipsState.Offline); } catch (Exception) { /* never stay on "Asking Gemini…" for a draw error */ }
            }
        }

        /// <summary>
        /// Sets the tips state (kept in fields, drawn now if bound, else on the next bind). AI with no text falls back to
        /// the offline tips. Public so the editor render check can show each one.
        /// </summary>
        public void SetTips(TipsState state, string aiText = null)
        {
            if (state == TipsState.AI && string.IsNullOrWhiteSpace(aiText))
                state = TipsState.Offline;
            m_TipsState = state;
            m_AiTips = state == TipsState.AI ? aiText : null;
            RenderTips();
        }

        /// <summary>The tags and text the tips page shows now. For the render check.</summary>
        public TipsState tipsState => m_TipsState;

        static string OfflineTips(RoutePlanner.Route route)
        {
            var lines = new List<string>();
            foreach (var s in route.stops)
                if (!string.IsNullOrWhiteSpace(s.place.tip) && lines.Count < k_TipCards)
                    lines.Add("- " + s.place.tip.Replace("\r", " ").Replace("\n", " ").Trim());
            return string.Join("\n", lines);
        }

        /// <summary>The "- " lines of <paramref name="text"/> without their bullets, blank lines dropped, at most k_TipCards.</summary>
        public static List<string> TipLines(string text)
        {
            var lines = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
                return lines;
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("- ")) line = line.Substring(2).Trim();
                else if (line.StartsWith("-")) line = line.Substring(1).Trim();
                if (line.Length == 0) continue;
                lines.Add(line);
                if (lines.Count == k_TipCards) break;
            }
            return lines;
        }

        // ---- Guide's tips (UI Toolkit) --------------------------------------------------------------------

        /// <summary>Icon glyphs that don't depend on data. Also called by the builder.</summary>
        public static void PopulateTips(UIE.VisualElement root)
        {
            root.Q<UIE.Label>("tips-back-icon").text = Icons.Back;
            root.Q<UIE.Label>("tips-tag-icon").text = Icons.Star;
            root.Q<UIE.Label>("tips-done-icon").text = Icons.ArrowBack;
        }

        /// <summary>Finds the tips page, hooks up Back and the CTA, and draws the tips on show.</summary>
        bool BindTips()
        {
            if (tipsBound)
                return true;
            var root = m_Ui != null ? m_Ui.rootVisualElement : null;
            var screen = root?.Q(k_TipsScreen);
            if (screen == null)
                return false; // tree not built yet (BindForm logs a missing UIDocument)
            foreach (var name in TipsRequired())
                if (root.Q(name) == null)
                {
                    if (!m_TipsErrorLogged) { m_TipsErrorLogged = true; Debug.LogError($"VisitPlanner: Tips.uxml has no '{name}'", this); }
                    return false;
                }
            if (!TipsTypesOk(root, out var wrongType))
            {
                if (!m_TipsErrorLogged) { m_TipsErrorLogged = true; Debug.LogError($"VisitPlanner: Tips.uxml '{wrongType}' has the wrong element type", this); }
                return false;
            }

            PopulateTips(root);
            for (var i = 0; i < k_TipCards; i++)
                root.Q<UIE.Label>(TipCardName(i) + "-text").enableRichText = false; // Gemini text is shown as written
            void Tap(string name) => On(m_TipsHandlers, root.Q<UIE.Button>(name), () => { if (!leavingHome) OpenTips(false); });
            Tap(k_TipsBack);
            Tap(k_TipsDone);
            m_TipsScreen = screen;
            m_TipsScrollView = root.Q<UIE.ScrollView>(k_TipsScroll);
            m_TipsInertia = new ScrollInertia(m_TipsScrollView);
            m_TipsScreen.style.opacity = currentAlpha;
            RenderTips();
            ApplyPage();
            return true;
        }

        void UnbindTips()
        {
            if (!tipsBound)
                return;
            m_TipsScreen.style.display = UIE.DisplayStyle.None;
            foreach (var (b, a) in m_TipsHandlers)
                b.clicked -= a;
            m_TipsHandlers.Clear();
            m_TipsScreen = null;
            m_TipsScrollView = null;
            m_TipsInertia = null;
        }

        /// <summary>Draws the tips on show into the bound page (no-op while unbound; BindTips calls it again).</summary>
        void RenderTips()
        {
            if (!tipsBound)
                return;
            var root = m_TipsScreen;
            var font = root.Q<UIE.Label>(TipCardName(0) + "-text").resolvedStyle.unityFontDefinition.fontAsset;
            m_TipsFontResolved = font != null;
            var aiLines = m_TipsState == TipsState.AI ? TipLines(CleanTips(m_AiTips, font)) : null;
            var state = m_TipsState == TipsState.AI && aiLines.Count == 0 ? TipsState.Offline : m_TipsState; // nothing drawable left
            var loading = state == TipsState.Loading;
            root.Q<UIE.Label>(k_TipsTag).text = state switch
            {
                TipsState.Loading => k_TipsLoadingTag,
                TipsState.AI => AiTag(m_RouteVisitor),
                _ => k_TipsOfflineTag,
            };
            root.Q<UIE.Label>(k_TipsSub).text = m_TipsSubText ?? "";
            var lines = loading ? new List<string> { k_TipsLoadingText } : state == TipsState.AI ? aiLines : TipLines(m_OfflineTips);
            for (var i = 0; i < k_TipCards; i++)
            {
                var card = root.Q(TipCardName(i));
                var has = i < lines.Count;
                card.style.display = has ? UIE.DisplayStyle.Flex : UIE.DisplayStyle.None;
                card.EnableInClassList(k_TipLoadingClass, loading);
                root.Q(TipCardName(i) + "-num").style.display = loading ? UIE.DisplayStyle.None : UIE.DisplayStyle.Flex;
                root.Q<UIE.Label>(TipCardName(i) + "-text").text = has ? lines[i] : "";
            }
            var note = root.Q<UIE.Label>(k_TipsNote);
            note.text = state == TipsState.AI ? k_TipsAiNote : "";
            note.style.display = state == TipsState.AI ? UIE.DisplayStyle.Flex : UIE.DisplayStyle.None;
        }

        string TipsPrompt(RoutePlanner.Route route, string startName, DateTime date)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.Append($"You are a friendly local guide in {m_Parsed.city}, India. A visitor has this plan for ")
              .Append(date.ToString("dddd d MMMM", inv))
              .Append($", starting {RoutePlanner.Clock(route.startMinute)} from {startName}:\n");
            foreach (var s in route.stops)
            {
                sb.Append($"{RoutePlanner.Clock(s.arrive)} {s.place.name}, {RoutePlanner.Duration(s.place.minutes)} there");
                if (s.travelBefore > 0) sb.Append($" ({RoutePlanner.Duration(s.travelBefore)} by road before it)");
                sb.Append('\n');
            }
            foreach (var c in route.closed)
                sb.Append($"{c.name} is left out because it is closed that day.\n");
            var visitor = k_VisitorPrompt[m_RouteVisitor];
            if (visitor != null)
                sb.Append(visitor).Append('\n');
            sb.Append("Write exactly 3 practical tips for this route, one per line, each starting with \"- \". ")
              .Append("Make them specific to these places, this order and these times of day (crowds, light, getting between stops, what to look for). ")
              .Append("At most 70 words in total. Plain English text only: no markdown, no emoji, no headings. ")
              .Append("Do not mention ticket prices or opening hours, and do not change the stops, order or times.");
            return sb.ToString();
        }

        /// <summary>
        /// Plain "- " lines, at most k_TipCards, with only characters <paramref name="font"/> (Inter + its Material Symbols
        /// fallback) can draw; null if nothing is left. No font (not resolved yet): keep everything; Update redraws later.
        /// </summary>
        static string CleanTips(string text, UnityEngine.TextCore.Text.FontAsset font) =>
            // tryAddCharacter: Inter is a dynamic atlas, so a glyph not drawn yet must be added, not dropped.
            GeminiClient.CleanText(text, c => font == null || font.HasCharacter(c, true, true), k_TipCards, true);

        // ---- Google Maps ----------------------------------------------------------------------------------

        const string k_MapsSearch = "https://www.google.com/maps/search/?api=1&query=";
        const string k_MapsDir = "https://www.google.com/maps/dir/?api=1";

        /// <summary>Google Maps search for one place (official Maps URL, no API key).</summary>
        public static string PlaceUrl(string query) => k_MapsSearch + UnityWebRequest.EscapeURL(query);

        /// <summary>
        /// Driving directions from <paramref name="origin"/> (null = the phone's location) through every stop in order:
        /// the last stop is the destination, the ones before it are waypoints ("|"-separated, escaped as %7C).
        /// Stops with the same search text as the origin (start at Agra Fort, first stop Agra Fort) are skipped; when
        /// nothing else is left, it is that one place's search URL instead.
        /// </summary>
        public static string RouteUrl(string origin, IList<string> stops)
        {
            if (stops == null || stops.Count == 0)
                return null;
            var rest = new List<string>();
            foreach (var s in stops)
                if (!string.IsNullOrWhiteSpace(s) && !string.Equals(s.Trim(), origin?.Trim(), StringComparison.OrdinalIgnoreCase))
                    rest.Add(s);
            if (rest.Count == 0)
                return PlaceUrl(stops[stops.Count - 1]);
            stops = rest;
            var sb = new System.Text.StringBuilder(k_MapsDir);
            if (!string.IsNullOrWhiteSpace(origin))
                sb.Append("&origin=").Append(UnityWebRequest.EscapeURL(origin));
            sb.Append("&destination=").Append(UnityWebRequest.EscapeURL(stops[stops.Count - 1]));
            if (stops.Count > 1)
            {
                sb.Append("&waypoints=");
                for (var i = 0; i < stops.Count - 1; i++)
                {
                    if (i > 0) sb.Append("%7C");
                    sb.Append(UnityWebRequest.EscapeURL(stops[i]));
                }
            }
            sb.Append("&travelmode=driving");
            return sb.ToString();
        }

        /// <summary>Leaves the app for Google Maps (the app if installed, else Safari). Offline, Maps shows its own message.</summary>
        static void OpenUrl(string url)
        {
            if (!string.IsNullOrEmpty(url))
                Application.OpenURL(url);
        }

        // ---- Route (UI Toolkit) ---------------------------------------------------------------------------

        /// <summary>Icon glyphs that don't depend on data. Also called by the builder.</summary>
        public static void PopulateRoute(UIE.VisualElement root)
        {
            root.Q<UIE.Label>("route-back-icon").text = Icons.Back;
            root.Q<UIE.Label>("route-dir-icon").text = Icons.Map;
            root.Q<UIE.Label>("route-tips-icon").text = Icons.Star;
            root.Q<UIE.Label>("route-sub-icon").text = Icons.Place;
        }

        static UIE.Label NewLabel(string name, string classes, string text = null)
        {
            var l = new UIE.Label(text) { name = name, pickingMode = UIE.PickingMode.Ignore };
            foreach (var c in classes.Split(' ')) l.AddToClassList(c);
            return l;
        }

        static UIE.VisualElement NewBox(string name, string classes)
        {
            var e = new UIE.VisualElement { name = name, pickingMode = UIE.PickingMode.Ignore };
            foreach (var c in classes.Split(' ')) e.AddToClassList(c);
            return e;
        }

        static UIE.Button NewButton(string name, string classes)
        {
            var b = new UIE.Button { name = name, text = "" };
            foreach (var c in classes.Split(' ')) b.AddToClassList(c);
            return b;
        }

        /// <summary>
        /// Fills <paramref name="list"/> (route-list) with <paramref name="count"/> slots: a travel row then a stop card
        /// each, all hidden. Anything but the timeline line from an earlier bind is removed first. In a card the summary
        /// button (tap: open / close), "View in AR" and the map pin are siblings, never nested. Public for the builder.
        /// </summary>
        public static void BuildRouteSlots(UIE.VisualElement list, int count)
        {
            for (var i = list.childCount - 1; i >= 0; i--)
                if (list[i].name != k_RouteLine) list.RemoveAt(i);
            for (var i = 0; i < count; i++)
            {
                var travel = NewBox(RouteTravelName(i), "row route-travel");
                travel.Add(NewBox("", "route-travel__dot"));
                var pill = NewBox("", "row route-travel__pill");
                pill.Add(NewLabel("", "icon route-travel__icon", Icons.Car));
                pill.Add(NewLabel(RouteTravelName(i) + "-text", "route-travel__text gap-s"));
                travel.Add(pill);
                travel.style.display = UIE.DisplayStyle.None;
                list.Add(travel);

                var n = RouteStopName(i);
                var stop = NewBox(n, "route-stop");
                stop.Add(NewBox("", "route-stop__dot"));
                var open = NewButton(n + "-open", "btn route-stop__open");
                open.Add(NewLabel(n + "-time", "route-stop__time"));
                open.Add(NewLabel(n + "-name", "route-stop__name"));
                var detail = NewLabel(n + "-detail", "route-stop__detail");
                detail.enableRichText = true; // amber "Spend ..." then the blurb
                open.Add(detail);
                open.Add(NewLabel(n + "-more", "route-stop__more", k_More));
                stop.Add(open);
                var ar = NewButton(n + "-ar", "btn row route-ar"); // after the summary: drawn and picked on top of it
                ar.Add(NewLabel("", "icon route-ar__icon", Icons.ViewAR));
                ar.Add(NewLabel("", "route-ar__label gap-s", "View in AR"));
                stop.Add(ar);
                var details = NewBox(n + "-details", "row route-stop__details");
                details.Add(NewLabel(n + "-fact", "route-stop__fact"));
                var map = NewButton(n + "-map", "btn btn--round route-map");
                map.Add(NewLabel("", "icon route-map__icon", Icons.Place));
                details.Add(map);
                stop.Add(details);
                stop.style.display = UIE.DisplayStyle.None;
                list.Add(stop);
            }
        }

        /// <summary>Finds the route page, builds its slots, hooks it up and draws the route on show (if any).</summary>
        bool BindRoute()
        {
            if (routeBound)
                return true;
            var root = m_Ui != null ? m_Ui.rootVisualElement : null;
            var screen = root?.Q(k_RouteScreen);
            if (screen == null)
                return false; // tree not built yet (BindForm logs a missing UIDocument)
            foreach (var name in RouteRequired())
                if (root.Q(name) == null)
                {
                    if (!m_RouteErrorLogged) { m_RouteErrorLogged = true; Debug.LogError($"VisitPlanner: Route.uxml has no '{name}'", this); }
                    return false;
                }
            if (!RouteTypesOk(root, out var wrongType))
            {
                if (!m_RouteErrorLogged) { m_RouteErrorLogged = true; Debug.LogError($"VisitPlanner: Route.uxml '{wrongType}' has the wrong element type", this); }
                return false;
            }

            PopulateRoute(root);
            m_SlotCount = data != null ? data.places.Length : 0; // a route never has more stops than places
            BuildRouteSlots(root.Q(k_RouteList), m_SlotCount);
            // Taps are ignored once View in AR has started the fade (AppFlow's interactable = false only gates uGUI).
            void Tap(string name, Action a) => On(m_RouteHandlers, root.Q<UIE.Button>(name), () => { if (!leavingHome) a(); });
            Tap(k_RouteBack, () => ShowPage(Page.Form));
            Tap(k_Directions, () => OpenUrl(m_RouteUrl));
            Tap(k_TipsOpen, () => OpenTips(true));
            for (var i = 0; i < m_SlotCount; i++)
            {
                var k = i;
                Tap(RouteStopName(i) + "-open", () => ToggleStop(k));
                Tap(RouteStopName(i) + "-ar", () => { if (m_Flow != null) m_Flow.ShowAR(); });
                Tap(RouteStopName(i) + "-map", () => OpenStopMap(k));
            }
            m_RouteScreen = screen;
            m_Scroll = root.Q<UIE.ScrollView>(k_Scroll);
            m_Inertia = new ScrollInertia(m_Scroll);
            m_OpenStop = -1; // the slots are new and the list starts at the top, so start with every card closed
            m_RouteScreen.style.opacity = currentAlpha; // no opaque frame over the camera before Update runs
            RenderRoute();
            ApplyPage();
            return true;
        }

        bool leavingHome => m_Flow != null && m_Flow.current == AppFlow.AppScreen.AR;
        float currentAlpha => m_Flow != null ? m_Flow.homeAlpha : 1f;

        void UnbindRoute()
        {
            if (!routeBound)
                return;
            m_RouteScreen.style.display = UIE.DisplayStyle.None;
            foreach (var (b, a) in m_RouteHandlers)
                b.clicked -= a;
            m_RouteHandlers.Clear();
            m_RouteScreen = null;
            m_Scroll = null;
            m_Inertia = null;
        }

        void OpenStopMap(int index)
        {
            if (m_Route == null || index < 0 || index >= m_Route.stops.Count)
                return;
            var maps = m_Route.stops[index].place.maps;
            if (!string.IsNullOrWhiteSpace(maps))
                OpenUrl(PlaceUrl(maps));
        }

        /// <summary>Draws the route on show into the bound page (no-op while unbound; BindRoute calls it again).</summary>
        void RenderRoute()
        {
            if (!routeBound)
                return;
            var root = m_RouteScreen;
            var stops = m_Route != null ? m_Route.stops : new List<RoutePlanner.Stop>();
            var n = stops.Count;
            root.Q<UIE.Label>(k_RouteTitle).text = m_RouteTitleText ?? "";
            root.Q<UIE.Label>(k_RouteSub).text = m_RouteSubText ?? "";
            root.Q(k_RouteChip).style.display = n > 0 ? UIE.DisplayStyle.Flex : UIE.DisplayStyle.None;
            root.Q<UIE.Label>(k_RouteChipLabel).text = n == 1 ? "1 stop" : $"{n} stops";
            var notice = root.Q<UIE.Label>(k_Notice);
            notice.text = m_NoticeText ?? "";
            notice.style.display = string.IsNullOrEmpty(m_NoticeText) ? UIE.DisplayStyle.None : UIE.DisplayStyle.Flex;

            for (var i = 0; i < m_SlotCount; i++)
            {
                var travel = root.Q(RouteTravelName(i));
                var stopEl = root.Q(RouteStopName(i));
                var has = i < n;
                var showTravel = has && (i > 0 || stops[i].travelBefore > 0);
                travel.style.display = showTravel ? UIE.DisplayStyle.Flex : UIE.DisplayStyle.None;
                stopEl.style.display = has ? UIE.DisplayStyle.Flex : UIE.DisplayStyle.None;
                if (!has)
                    continue;
                var s = stops[i];
                if (showTravel)
                    root.Q<UIE.Label>(RouteTravelName(i) + "-text").text =
                        s.travelBefore > 0 ? $"{RoutePlanner.Duration(s.travelBefore)} by road" : "right there";
                var name = RouteStopName(i);
                root.Q<UIE.Label>(name + "-time").text = RoutePlanner.Clock(s.arrive);
                root.Q<UIE.Label>(name + "-name").text = s.place.name;
                root.Q<UIE.Label>(name + "-detail").text = $"<color=#FBBF24>Spend {RoutePlanner.Duration(s.place.minutes)}</color> · {s.place.blurb}";
                root.Q<UIE.Label>(name + "-fact").text = s.place.fact ?? "";
                var open = i == m_OpenStop;
                root.Q<UIE.Label>(name + "-more").text = open ? k_Less : k_More;
                root.Q(name + "-details").style.display = open ? UIE.DisplayStyle.Flex : UIE.DisplayStyle.None;
                root.Q(name + "-ar").style.display = s.place.ar ? UIE.DisplayStyle.Flex : UIE.DisplayStyle.None;
                root.Q(name + "-map").style.display = string.IsNullOrWhiteSpace(s.place.maps) ? UIE.DisplayStyle.None : UIE.DisplayStyle.Flex;
                stopEl.EnableInClassList("route-stop--ar", s.place.ar);
            }
            root.Q<UIE.Label>(k_Footnote).text = m_FootnoteText ?? "";
            root.Q(k_Directions).style.display = m_RouteUrl != null ? UIE.DisplayStyle.Flex : UIE.DisplayStyle.None;
            root.Q(k_TipsOpen).style.display = n > 0 ? UIE.DisplayStyle.Flex : UIE.DisplayStyle.None;
        }

        /// <summary>Opens stop <paramref name="index"/> (closing any other), or closes it if open. Public for the render check.</summary>
        public void ToggleStop(int index)
        {
            if (m_Route == null || index < 0 || index >= m_Route.stops.Count)
                return;
            m_OpenStop = m_OpenStop == index ? -1 : index;
            RenderRoute();
        }

        /// <summary>Index of the open stop, or -1. For the render check.</summary>
        public int openStop => m_OpenStop;

        /// <summary>.plan-on on the chosen item of each form row (no-op while the form is unbound).</summary>
        void UpdateChips()
        {
            if (!formBound)
                return;
            Mark(m_StartButtons, m_Start);
            Mark(m_HourButtons, m_Hour);
            Mark(m_DayButtons, m_Day);
            Mark(m_VisitorButtons, m_Visitor);
        }

        static void Mark(UIE.Button[] items, int selected)
        {
            for (var i = 0; i < items.Length; i++)
                items[i].EnableInClassList(k_OnClass, i == selected);
        }
    }
}
