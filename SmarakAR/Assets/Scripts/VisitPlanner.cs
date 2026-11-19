using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace Smarak.AR
{
    /// <summary>
    /// "Plan My Visit", inside the uGUI Home canvas: three pages under its safe area (Main, Form, Route) that this
    /// component switches between. Main is empty: the UI Toolkit <see cref="HomeScreen"/> draws Home on top while Main
    /// is up, and its Plan My Visit button calls <see cref="OpenForm"/>. The form picks a start point, the time available and the day (Today / Tomorrow);
    /// the route page lists the stops <see cref="RoutePlanner"/> picks, with arrival times, time to spend and travel
    /// between them. A stop with an AR reconstruction (the Taj) gets "View in AR", which goes to AR via AppFlow.
    /// "Directions" opens Google Maps with the whole route. Tapping a stop row opens it (one at a time) to show a short
    /// fact and a map-pin button that opens that place in Google Maps; tapping it again closes it.
    /// The page shown is kept across Home -> AR -> Home, so the route is still there when you come back.
    /// </summary>
    /// <remarks>Built and wired by Smarak > Build Demo HUD (HudBuilder); references are serialized.</remarks>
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

        [SerializeField] TextAsset m_Data;
        [SerializeField] AppFlow m_Flow;

        [Header("Pages")]
        [SerializeField] GameObject m_MainPage;
        [SerializeField] GameObject m_FormPage;
        [SerializeField] GameObject m_RoutePage;

        public GameObject mainPage => m_MainPage;
        public GameObject formPage => m_FormPage;
        public GameObject routePage => m_RoutePage;
        public PlannerData data => m_Parsed ??= m_Data != null ? PlannerData.Parse(m_Data.text) : null;
        /// <summary>False when the planner data is missing or invalid: Home hides Plan My Visit.</summary>
        public bool hasData => data != null;
        /// <summary>True on the main page, i.e. no planner page is up and the (UI Toolkit) Home shows.</summary>
        public bool onMainPage => m_MainPage.activeSelf;

        [Header("Form")]
        [SerializeField] Button m_FormBack;
        [SerializeField] Button[] m_StartChips;
        [SerializeField] Button[] m_HourChips;
        [SerializeField] Button[] m_DayChips;
        [SerializeField] Button[] m_VisitorChips;
        [SerializeField] Button m_MakeRoute;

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

        [Header("Chip colours (match the HUD)")]
        [SerializeField] Color m_ChipOn = new Color(0.93f, 0.80f, 0.55f);
        [SerializeField] Color m_ChipOff = new Color(1f, 1f, 1f, 0.16f);
        [SerializeField] Color m_TextOn = new Color(0.16f, 0.12f, 0.06f);
        [SerializeField] Color m_TextOff = Color.white;

        PlannerData m_Parsed;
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

        void Awake()
        {
            m_Parsed = m_Data != null ? PlannerData.Parse(m_Data.text) : null;
            if (m_Parsed == null)
            {
                Debug.LogWarning("VisitPlanner: planner data missing or invalid; Plan My Visit is hidden.", this);
            }
            m_StopTemplate.SetActive(false);
            m_TravelTemplate.SetActive(false);
            ShowPage(m_MainPage);
        }

        void OnEnable()
        {
            Listen(m_FormBack, () => ShowPage(m_MainPage));
            Listen(m_RouteBack, () => ShowPage(m_FormPage));
            Listen(m_MakeRoute, MakeRoute);
            Listen(m_TipsButton, () => OpenTips(true));
            Listen(m_TipsClose, () => OpenTips(false));
            Listen(m_DirectionsButton, () => OpenUrl(m_RouteUrl));
            for (var i = 0; i < m_StartChips.Length; i++) { var k = i; Listen(m_StartChips[i], () => { m_Start = k; UpdateChips(); }); }
            for (var i = 0; i < m_HourChips.Length; i++) { var k = i; Listen(m_HourChips[i], () => { m_Hour = k; UpdateChips(); }); }
            for (var i = 0; i < m_DayChips.Length; i++) { var k = i; Listen(m_DayChips[i], () => { m_Day = k; UpdateChips(); }); }
            if (m_VisitorChips != null)
                for (var i = 0; i < m_VisitorChips.Length; i++) { var k = i; Listen(m_VisitorChips[i], () => SetVisitor(k)); }
            UpdateChips();
        }

        void OnDisable()
        {
            foreach (var (b, a) in m_Listeners)
                if (b != null) b.onClick.RemoveListener(a);
            m_Listeners.Clear();
        }

        void Listen(Button b, UnityEngine.Events.UnityAction a)
        {
            if (b == null)
                return; // e.g. a scene built before that button existed
            b.onClick.AddListener(a);
            m_Listeners.Add((b, a));
        }

        /// <summary>Plan My Visit (Home): the form page.</summary>
        public void OpenForm() => ShowPage(m_FormPage);

        public void ShowPage(GameObject page)
        {
            m_MainPage.SetActive(page == m_MainPage);
            m_FormPage.SetActive(page == m_FormPage);
            m_RoutePage.SetActive(page == m_RoutePage);
            OpenTips(false);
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
            ShowPage(m_RoutePage);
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

        void UpdateChips()
        {
            Paint(m_StartChips, m_Start);
            Paint(m_HourChips, m_Hour);
            Paint(m_DayChips, m_Day);
            if (m_VisitorChips != null) Paint(m_VisitorChips, m_Visitor);
        }

        void Paint(Button[] chips, int selected)
        {
            for (var i = 0; i < chips.Length; i++)
            {
                var on = i == selected;
                chips[i].image.color = on ? m_ChipOn : m_ChipOff;
                var label = chips[i].GetComponentInChildren<TMP_Text>(true);
                if (label != null) label.color = on ? m_TextOn : m_TextOff;
            }
        }
    }
}
