using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Smarak.AR
{
    /// <summary>
    /// "Plan My Visit", inside the Home screen: three pages under Home's safe area (Main, Form, Route) that this
    /// component switches between. The form picks a start point, the time available and the day (Today / Tomorrow);
    /// the route page lists the stops <see cref="RoutePlanner"/> picks, with arrival times, time to spend and travel
    /// between them. A stop with an AR reconstruction (the Taj) gets "View in AR", which goes to AR via AppFlow.
    /// The page shown is kept across Home -> AR -> Home, so the route is still there when you come back.
    /// </summary>
    /// <remarks>Built and wired by Smarak > Build Demo HUD (HudBuilder); references are serialized.</remarks>
    public class VisitPlanner : MonoBehaviour
    {
        static readonly int[] k_Hours = { 2, 4, 6, 8 };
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

        [Header("Main / form")]
        [SerializeField] Button m_PlanButton;
        [SerializeField] Button m_FormBack;
        [SerializeField] Button[] m_StartChips;
        [SerializeField] Button[] m_HourChips;
        [SerializeField] Button[] m_DayChips;
        [SerializeField] Button m_MakeRoute;

        [Header("Route")]
        [SerializeField] Button m_RouteBack;
        [SerializeField] TMP_Text m_RouteTitle;
        [SerializeField] TMP_Text m_RouteSubtitle;
        [SerializeField] Transform m_List;
        [SerializeField] GameObject m_StopTemplate;
        [SerializeField] GameObject m_TravelTemplate;
        [SerializeField] TMP_Text m_Footnote;

        [Header("Chip colours (match the HUD)")]
        [SerializeField] Color m_ChipOn = new Color(0.93f, 0.80f, 0.55f);
        [SerializeField] Color m_ChipOff = new Color(1f, 1f, 1f, 0.16f);
        [SerializeField] Color m_TextOn = new Color(0.16f, 0.12f, 0.06f);
        [SerializeField] Color m_TextOff = Color.white;

        PlannerData m_Parsed;
        int m_Start;
        int m_Hour = 1; // 4 h
        int m_Day;      // 0 = today, 1 = tomorrow
        readonly List<GameObject> m_Rows = new List<GameObject>();
        readonly List<(Button, UnityEngine.Events.UnityAction)> m_Listeners = new List<(Button, UnityEngine.Events.UnityAction)>();

        void Awake()
        {
            m_Parsed = m_Data != null ? PlannerData.Parse(m_Data.text) : null;
            if (m_Parsed == null)
            {
                Debug.LogWarning("VisitPlanner: planner data missing or invalid; Plan My Visit is hidden.", this);
                m_PlanButton.gameObject.SetActive(false);
            }
            m_StopTemplate.SetActive(false);
            m_TravelTemplate.SetActive(false);
            ShowPage(m_MainPage);
        }

        void OnEnable()
        {
            Listen(m_PlanButton, () => ShowPage(m_FormPage));
            Listen(m_FormBack, () => ShowPage(m_MainPage));
            Listen(m_RouteBack, () => ShowPage(m_FormPage));
            Listen(m_MakeRoute, MakeRoute);
            for (var i = 0; i < m_StartChips.Length; i++) { var k = i; Listen(m_StartChips[i], () => { m_Start = k; UpdateChips(); }); }
            for (var i = 0; i < m_HourChips.Length; i++) { var k = i; Listen(m_HourChips[i], () => { m_Hour = k; UpdateChips(); }); }
            for (var i = 0; i < m_DayChips.Length; i++) { var k = i; Listen(m_DayChips[i], () => { m_Day = k; UpdateChips(); }); }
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
            b.onClick.AddListener(a);
            m_Listeners.Add((b, a));
        }

        public void ShowPage(GameObject page)
        {
            m_MainPage.SetActive(page == m_MainPage);
            m_FormPage.SetActive(page == m_FormPage);
            m_RoutePage.SetActive(page == m_RoutePage);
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
        }

        void AddStop(RoutePlanner.Stop s)
        {
            var row = Instantiate(m_StopTemplate, m_List);
            row.SetActive(true);
            Set(row, "Time", RoutePlanner.Clock(s.arrive));
            Set(row, "Name", s.place.name);
            Set(row, "Detail", $"Spend {RoutePlanner.Duration(s.place.minutes)} · {s.place.blurb}");
            var ar = row.transform.Find("AR Button");
            if (ar != null)
            {
                ar.gameObject.SetActive(s.place.ar);
                if (!s.place.ar)
                {
                    // No button: name and detail use the row's full width.
                    foreach (var child in new[] { "Name", "Detail" })
                        if (row.transform.Find(child) is RectTransform rt)
                            rt.offsetMax = new Vector2(-k_TextRightPad, rt.offsetMax.y);
                }
                if (s.place.ar && m_Flow != null)
                    ar.GetComponent<Button>().onClick.AddListener(m_Flow.ShowAR); // row is destroyed with its listener
            }
            m_Rows.Add(row);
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
