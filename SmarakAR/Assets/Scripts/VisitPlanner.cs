using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using UnityEngine.UIElements;       // for the Q<> extension methods (the form)
using Button = UnityEngine.UI.Button; // the uGUI route page's buttons; the form's are UIE.Button
using UIE = UnityEngine.UIElements;

namespace Smarak.AR
{
    /// <summary>
    /// "Plan My Visit": three pages (<see cref="Page"/>) that this component switches between. Main: the UI Toolkit
    /// <see cref="HomeScreen"/> draws Home, and its Plan My Visit button calls <see cref="OpenForm"/>. Form: the UI Toolkit
    /// "plan-form-screen" (Screens/PlannerForm.uxml), bound by name like SmarakHUD (on enable, retried from Update,
    /// unbound on disable); it picks a start point, the time available, the day (Today / Tomorrow, with the weekday and
    /// any closure from <see cref="PlannerData.Place.closedOn"/>) and who is visiting. Route: still uGUI, a page inside
    /// the old Home canvas this component sits on (AppFlow deactivates it in AR, which unbinds the form). It
    /// lists the stops <see cref="RoutePlanner"/> picks, with arrival times, time to spend and travel
    /// between them. A stop with an AR reconstruction (the Taj) gets "View in AR", which goes to AR via AppFlow.
    /// "Directions" opens Google Maps with the whole route. Tapping a stop row opens it (one at a time) to show a short
    /// fact and a map-pin button that opens that place in Google Maps; tapping it again closes it.
    /// The page shown is kept across Home -> AR -> Home, so the route is still there when you come back.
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
        const float k_TextRightPad = 20f; // matches HudBuilder's panel padding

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

        [Header("Pages (uGUI, inside the Home canvas)")]
        [SerializeField] GameObject m_MainPage;
        [SerializeField] GameObject m_RoutePage;

        public PlannerData data => m_Parsed ??= m_Data != null ? PlannerData.Parse(m_Data.text) : null;
        /// <summary>False when the planner data is missing or invalid: Home hides Plan My Visit.</summary>
        public bool hasData => data != null;
        public Page page => m_Page;
        /// <summary>True on the main page, i.e. no planner page is up and the (UI Toolkit) Home shows.</summary>
        public bool onMainPage => m_Page == Page.Main;

        [Header("Route")]
        [SerializeField] Button m_RouteBack;
        [SerializeField] TMP_Text m_RouteTitle;
        [SerializeField] TMP_Text m_RouteSubtitle;
        [SerializeField] Transform m_List;
        [SerializeField] GameObject m_StopTemplate;
        [SerializeField] GameObject m_TravelTemplate;
        [SerializeField] TMP_Text m_Footnote;
        [SerializeField] Button m_DirectionsButton;

        [Header("Guide's tips (AI, with offline fallback)")]
        [SerializeField] Button m_TipsButton;
        [SerializeField] GameObject m_TipsPanel;
        [SerializeField] Button m_TipsClose;
        [SerializeField] TMP_Text m_TipsBody;
        [SerializeField] TMP_Text m_TipsTag;

        PlannerData m_Parsed;
        Page m_Page;
        int m_Start;
        int m_Hour = 1; // 4 h
        int m_Day;      // 0 = today, 1 = tomorrow
        int m_Visitor;  // index into k_Visitors, chosen on the form
        int m_RouteVisitor; // the visitor type the route on show (and its tips) was made for
        readonly List<GameObject> m_Rows = new List<GameObject>();
        readonly List<GameObject> m_StopRows = new List<GameObject>();
        GameObject m_OpenStop;  // the stop row showing its details, if any
        int m_TipsRequest;      // bumped per route: a late reply for an older route is dropped
        string m_OfflineTips;
        string m_RouteUrl;      // Google Maps directions for the route on show; null when it has no stops

        public enum TipsState { Loading, AI, Offline }
        readonly List<(Button, UnityEngine.Events.UnityAction)> m_Listeners = new List<(Button, UnityEngine.Events.UnityAction)>();

        // Form view (null until BindForm succeeds; cleared on disable).
        UIE.VisualElement m_FormScreen;
        UIE.Button m_FormBackButton, m_MakeRouteButton;
        UIE.Button[] m_StartButtons, m_HourButtons, m_DayButtons, m_VisitorButtons;
        readonly List<(UIE.Button, Action)> m_FormHandlers = new List<(UIE.Button, Action)>();
        bool m_BindErrorLogged;
        bool formBound => m_FormScreen != null;

        void Awake()
        {
            m_Parsed = m_Data != null ? PlannerData.Parse(m_Data.text) : null;
            if (m_Parsed == null)
            {
                Debug.LogWarning("VisitPlanner: planner data missing or invalid; Plan My Visit is hidden.", this);
            }
            m_StopTemplate.SetActive(false);
            m_TravelTemplate.SetActive(false);
            ShowPage(Page.Main);
        }

        void OnEnable()
        {
            Listen(m_RouteBack, () => ShowPage(Page.Form));
            Listen(m_TipsButton, () => OpenTips(true));
            Listen(m_TipsClose, () => OpenTips(false));
            Listen(m_DirectionsButton, () => OpenUrl(m_RouteUrl));
            BindForm();
        }

        void OnDisable()
        {
            foreach (var (b, a) in m_Listeners)
                if (b != null) b.onClick.RemoveListener(a);
            m_Listeners.Clear();
            UnbindForm();
        }

        void Update()
        {
            if (!formBound)
                BindForm(); // the UIDocument may build its tree after our OnEnable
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
                On(b, () => { m_Start = k; UpdateChips(); });
            }
            m_HourButtons = new UIE.Button[k_Hours.Length];
            for (var i = 0; i < k_Hours.Length; i++)
            {
                var b = m_HourButtons[i] = root.Q<UIE.Button>(HourName(i));
                var label = b.Q<UIE.Label>();
                if (label != null) label.text = HourLabel(i);
                var k = i;
                On(b, () => { m_Hour = k; UpdateChips(); });
            }
            m_DayButtons = new UIE.Button[k_DayCount];
            for (var i = 0; i < k_DayCount; i++) { var k = i; On(m_DayButtons[i] = root.Q<UIE.Button>(DayName(i)), () => { m_Day = k; UpdateChips(); }); }
            m_VisitorButtons = new UIE.Button[k_Visitors.Length];
            for (var i = 0; i < k_Visitors.Length; i++)
            {
                var b = m_VisitorButtons[i] = root.Q<UIE.Button>(VisitorName(i));
                var label = b.Q<UIE.Label>();
                if (label != null) label.text = k_Visitors[i];
                var k = i;
                On(b, () => SetVisitor(k));
            }
            On(m_FormBackButton = root.Q<UIE.Button>(k_FormBack), () => ShowPage(Page.Main));
            On(m_MakeRouteButton = root.Q<UIE.Button>(k_MakeRoute), MakeRoute);

            m_FormScreen = screen;
            RefreshDays(DateTime.Now);
            UpdateChips();
            ApplyPage();
            return true;
        }

        void On(UIE.Button b, Action a)
        {
            b.clicked += a;
            m_FormHandlers.Add((b, a));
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

        /// <summary>The form shows only on the Form page (the panel draws above the uGUI Route page).</summary>
        void ApplyPage()
        {
            if (!formBound)
                return;
            var display = m_Page == Page.Form ? UIE.DisplayStyle.Flex : UIE.DisplayStyle.None;
            if (m_FormScreen.style.display != display)
                m_FormScreen.style.display = display;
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

        void Listen(Button b, UnityEngine.Events.UnityAction a)
        {
            if (b == null)
                return; // e.g. a scene built before that button existed
            b.onClick.AddListener(a);
            m_Listeners.Add((b, a));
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
            m_RoutePage.SetActive(page == Page.Route);
            OpenTips(false);
            if (page == Page.Form)
                RefreshDays(DateTime.Now); // the app may have been open since yesterday
            ApplyPage();
        }

        public void OpenTips(bool open) => m_TipsPanel.SetActive(open);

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
            foreach (var r in m_Rows)
            {
                if (Application.isPlaying) Destroy(r);
                else DestroyImmediate(r);
            }
            m_Rows.Clear();
            m_StopRows.Clear();
            m_OpenStop = null;

            m_RouteTitle.text = $"Your {hours}-hour route";
            var inv = CultureInfo.InvariantCulture; // English day names whatever the phone's language
            m_RouteSubtitle.text = $"From {startName} · {date.ToString("ddd d MMM", inv)} · starts {RoutePlanner.Clock(route.startMinute)}";

            if (route.stops.Count == 0)
                AddTravel(route.budgetMinutes < 60
                    ? "Too late to start today. Try Tomorrow."
                    : "No stop fits in this time. Try more hours.");
            else if (route.budgetMinutes < hours * 60)
                AddTravel($"Sights close around {RoutePlanner.Clock(m_Parsed.dayEndMinutes)}, so this plan uses {RoutePlanner.Duration(route.budgetMinutes)}.");
            for (var i = 0; i < route.stops.Count; i++)
            {
                var s = route.stops[i];
                if (i > 0 || s.travelBefore > 0)
                    AddTravel(s.travelBefore > 0 ? $"{RoutePlanner.Duration(s.travelBefore)} by road" : "right there");
                AddStop(s);
            }

            var notes = new List<string>();
            foreach (var c in route.closed)
                notes.Add($"{c.name} is closed on {date.ToString("dddd", inv)}s.");
            notes.Add(m_Parsed.travelNote);
            m_Footnote.text = string.Join(" ", notes);

            // Google Maps: directions through every stop in order, from the chosen start.
            var start = Array.Find(m_Parsed.starts, x => x.id == route.startId);
            var stopQueries = new List<string>();
            foreach (var s in route.stops) stopQueries.Add(s.place.maps);
            m_RouteUrl = route.stops.Count > 0 ? RouteUrl(start != null ? start.maps : null, stopQueries) : null;
            if (m_DirectionsButton != null)
                m_DirectionsButton.gameObject.SetActive(m_RouteUrl != null);

            // Guide's tips: ask Gemini for this route (in play mode, with a key); the offline tips are always ready.
            m_TipsRequest++;
            m_RouteVisitor = Mathf.Clamp(m_Visitor, 0, k_Visitors.Length - 1);
            OpenTips(false);
            m_TipsButton.gameObject.SetActive(route.stops.Count > 0);
            m_OfflineTips = OfflineTips(route);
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
            try
            {
                text = CleanTips(text);
                if (string.IsNullOrEmpty(text)) SetTips(TipsState.Offline);
                else SetTips(TipsState.AI, text);
            }
            catch (Exception e) { Debug.LogWarning($"VisitPlanner: showing tips failed: {e.Message}"); }
        }

        /// <summary>Shows a tips state. Public so the editor render check can show each one.</summary>
        public void SetTips(TipsState state, string aiText = null)
        {
            switch (state)
            {
                case TipsState.Loading:
                    m_TipsTag.text = "Asking Gemini\u2026";
                    m_TipsBody.text = "Your guide is writing tips for this route.";
                    break;
                case TipsState.AI:
                    m_TipsTag.text = $"Written by Gemini AI for {k_VisitorTag[m_RouteVisitor]}";
                    m_TipsBody.text = aiText;
                    break;
                default:
                    m_TipsTag.text = "Offline tips";
                    m_TipsBody.text = m_OfflineTips;
                    break;
            }
        }

        static string OfflineTips(RoutePlanner.Route route)
        {
            var lines = new List<string>();
            foreach (var s in route.stops)
                if (!string.IsNullOrWhiteSpace(s.place.tip) && lines.Count < 3)
                    lines.Add("- " + s.place.tip.Trim());
            return string.Join("\n", lines);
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

        /// <summary>Plain "- " lines, at most 3, with only characters the tips font can draw; null if nothing is left.</summary>
        string CleanTips(string text) => GeminiClient.CleanText(text, m_TipsBody.font, 3, true);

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

        void AddStop(RoutePlanner.Stop s)
        {
            var row = Instantiate(m_StopTemplate, m_List);
            row.SetActive(true);
            // Tapping the row opens / closes its details. "View in AR" and the map pin are child buttons, so they
            // take their own taps. Listeners die with the row (rows are destroyed on every Show).
            if (row.TryGetComponent<Button>(out var rowButton))
                rowButton.onClick.AddListener(() => ToggleStop(row));
            var mapButton = row.transform.Find("Details/Map Button");
            if (mapButton != null && !string.IsNullOrWhiteSpace(s.place.maps))
            {
                var url = PlaceUrl(s.place.maps);
                mapButton.GetComponent<Button>().onClick.AddListener(() => OpenUrl(url));
            }
            Set(row, "Details/Fact", s.place.fact);
            SetStopOpen(row, false);
            Set(row, "Summary/Time", RoutePlanner.Clock(s.arrive));
            Set(row, "Summary/Name", s.place.name);
            Set(row, "Summary/Detail", $"Spend {RoutePlanner.Duration(s.place.minutes)} · {s.place.blurb}");
            var ar = row.transform.Find("Summary/AR Button");
            if (ar != null)
            {
                ar.gameObject.SetActive(s.place.ar);
                if (!s.place.ar)
                {
                    // No button: name and detail use the row's full width.
                    foreach (var child in new[] { "Summary/Name", "Summary/Detail" })
                        if (row.transform.Find(child) is RectTransform rt)
                            rt.offsetMax = new Vector2(-k_TextRightPad, rt.offsetMax.y);
                }
                if (s.place.ar && m_Flow != null)
                    ar.GetComponent<Button>().onClick.AddListener(m_Flow.ShowAR); // row is destroyed with its listener
            }
            m_Rows.Add(row);
            m_StopRows.Add(row);
        }

        /// <summary>Opens stop <paramref name="index"/> (closing any other), or closes it if open. Public for the render check.</summary>
        public void ToggleStop(int index)
        {
            if (index >= 0 && index < m_StopRows.Count)
                ToggleStop(m_StopRows[index]);
        }

        void ToggleStop(GameObject row)
        {
            if (row == null)
                return;
            var open = m_OpenStop != row;
            if (m_OpenStop != null)
                SetStopOpen(m_OpenStop, false);
            SetStopOpen(row, open);
            m_OpenStop = open ? row : null;
        }

        /// <summary>Shows or hides a stop row's details and grows the row by their height (the list re-lays itself out).</summary>
        void SetStopOpen(GameObject row, bool open)
        {
            var details = row.transform.Find("Details") as RectTransform;
            var collapsed = m_StopTemplate.TryGetComponent<LayoutElement>(out var tle) ? tle.preferredHeight : 0f;
            if (details != null)
                details.gameObject.SetActive(open);
            if (row.TryGetComponent<LayoutElement>(out var le) && details != null)
                le.minHeight = le.preferredHeight = collapsed + (open ? details.sizeDelta.y : 0f);
            Set(row, "Summary/More Hint", open ? k_Less : k_More);
        }

        void AddTravel(string text)
        {
            var row = Instantiate(m_TravelTemplate, m_List);
            row.SetActive(true);
            Set(row, "Text", text);
            m_Rows.Add(row);
        }

        static void Set(GameObject row, string child, string text)
        {
            var t = row.transform.Find(child);
            if (t != null && t.TryGetComponent<TMP_Text>(out var tmp))
                tmp.text = text;
        }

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
