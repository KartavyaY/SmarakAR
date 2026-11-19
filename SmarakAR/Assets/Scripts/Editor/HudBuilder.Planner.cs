using Smarak.AR;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Smarak.Editor
{
    /// <summary>
    /// "Plan My Visit": the planner data checks, the uGUI Guide's tips panel (in a host inside the Home canvas, a sibling of
    /// Home Main, until migration Phase 6) and the VisitPlanner wiring. The Form and Route pages are UI Toolkit
    /// (UiToolkitBuilder checks them; HudBuilder wires their UIDocument). Part of HudBuilder, so one Build Demo HUD run
    /// builds Home, the planner, the HUD and AppFlow together.
    /// </summary>
    public static partial class HudBuilder
    {
        const string k_PlannerDataPath = "Assets/Planner/AgraPlaces.json";

        /// <summary>Builds the pages and wires VisitPlanner on the Home root. False (with a log line) on any problem.</summary>
        static bool BuildPlanner(RectTransform homeRoot, RectTransform safe, RectTransform main, AppFlow flow,
                                 TMP_DefaultControls.Resources res, System.Text.StringBuilder log, out SerializedObject plannerSo)
        {
            plannerSo = null;
            var dataAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(k_PlannerDataPath);
            var data = dataAsset != null ? PlannerData.Parse(dataAsset.text) : null;
            if (data == null) { log.Append($"FAIL: {k_PlannerDataPath} missing or invalid\n"); return false; }
            var problems = data.Validate();
            if (problems.Count > 0) { log.Append("FAIL: planner data: " + string.Join("; ", problems) + "\n"); return false; }

            // Sample plans in the log, so the solver is checked on every build (Friday shows the Taj closure).
            foreach (var day in new[] { System.DayOfWeek.Saturday, System.DayOfWeek.Friday })
                foreach (var start in data.starts)
                    foreach (var h in new[] { 2, 4, 8 })
                    {
                        var r = RoutePlanner.Plan(data, start.id, h * 60, day);
                        var names = r.stops.ConvertAll(x => $"{x.place.name} {RoutePlanner.Clock(x.arrive)}");
                        log.Append($"  plan {day.ToString().Substring(0, 3)} {start.id} {h}h -> {string.Join(", ", names)} ({r.totalMinutes} min)\n");
                        if (r.totalMinutes > h * 60) { log.Append("FAIL: route over budget\n"); return false; }
                    }

            // Correctness checks (no test assembly in this project): any failure stops the build.
            string Check()
            {
                var fri = RoutePlanner.Plan(data, "taj_east_gate", 240, System.DayOfWeek.Friday);
                if (fri.stops.Exists(x => x.place.id == "taj") || !fri.closed.Exists(x => x.id == "taj")) return "Friday must leave out the Taj and name it";
                var sat2 = RoutePlanner.Plan(data, "taj_east_gate", 120, System.DayOfWeek.Saturday);
                if (sat2.stops.Count != 1 || sat2.stops[0].place.id != "taj") return "Saturday 2 h from the Taj gate must be just the Taj";
                var fort = RoutePlanner.Plan(data, "agra_fort", 240, System.DayOfWeek.Saturday);
                if (fort.stops.Count == 0 || fort.stops[0].place.id != "agra_fort" || fort.stops[0].travelBefore != 0) return "from Agra Fort, the fort must come first with no travel";
                var late = RoutePlanner.Plan(data, "taj_east_gate", 480, System.DayOfWeek.Saturday, data.dayEndMinutes - 30);
                if (late.stops.Count != 0 || late.budgetMinutes != 30) return "a route starting 30 min before closing must be empty";
                var afternoon = RoutePlanner.Plan(data, "taj_east_gate", 480, System.DayOfWeek.Saturday, 14 * 60);
                if (afternoon.stops.Count == 0 || afternoon.stops[afternoon.stops.Count - 1].leave > data.dayEndMinutes) return "an afternoon route must end by closing";
                if (RoutePlanner.StartMinute(data, true, new System.DateTime(2026, 11, 21, 14, 1, 0)) != 14 * 60 + 15) return "today at 2:01 PM must start 2:15 PM";
                if (RoutePlanner.StartMinute(data, true, new System.DateTime(2026, 11, 21, 7, 0, 0)) != data.dayStartMinutes) return "today at 7 AM must start at the day start";
                if (RoutePlanner.Clock(540) != "9:00 AM" || RoutePlanner.Clock(0) != "12:00 AM" || RoutePlanner.Clock(780) != "1:00 PM") return "Clock formatting";
                if (!VisitPlanner.VisitorTablesValid) return "visitor type arrays (labels, prompts, tags) must line up, Anyone with no prompt";
                if (RoutePlanner.Duration(90) != "1 h 30 min" || RoutePlanner.Duration(45) != "45 min" || RoutePlanner.Duration(120) != "2 h") return "Duration formatting";
                return null;
            }
            var failed = Check();
            if (failed != null) { log.Append($"FAIL: planner check: {failed}\n"); return false; }
            log.Append("planner checks passed\n");
            {
                // Google Maps links: the 4 h Saturday sample, to paste into a browser and check the stop order.
                var sample = RoutePlanner.Plan(data, "taj_east_gate", 240, System.DayOfWeek.Saturday);
                var queries = new System.Collections.Generic.List<string>();
                foreach (var st in sample.stops) queries.Add(st.place.maps);
                var startMaps = System.Array.Find(data.starts, x => x.id == "taj_east_gate").maps;
                log.Append($"  maps route (Sat 4h): {VisitPlanner.RouteUrl(startMaps, queries)}\n");
                if (sample.stops.Count > 0)
                    log.Append($"  maps place: {VisitPlanner.PlaceUrl(sample.stops[0].place.maps)}\n");

                // URL shapes: one stop (no waypoints), no origin, waypoint order, a stop equal to the origin.
                string urlFail = null;
                var one = VisitPlanner.RouteUrl("O", new[] { "A" });
                if (one.Contains("waypoints=") || !one.Contains("&origin=O&destination=A")) urlFail = "one stop: " + one;
                var noOrigin = VisitPlanner.RouteUrl(null, new[] { "A" });
                if (noOrigin.Contains("origin=")) urlFail = "null origin: " + noOrigin;
                var three = VisitPlanner.RouteUrl("O", new[] { "A", "B", "C" });
                if (!three.Contains("&destination=C&waypoints=A%7CB&")) urlFail = "three stops: " + three;
                var same = VisitPlanner.RouteUrl("Agra Fort, Agra", new[] { "Agra Fort, Agra", "Kinari Bazaar, Agra" });
                if (same.Contains("waypoints=") || !same.Contains("destination=Kinari")) urlFail = "stop = origin: " + same;
                var only = VisitPlanner.RouteUrl("Agra Fort, Agra", new[] { "Agra Fort, Agra" });
                if (!only.StartsWith("https://www.google.com/maps/search/")) urlFail = "only stop = origin: " + only;
                var fortFri = RoutePlanner.Plan(data, "agra_fort", 120, System.DayOfWeek.Friday);
                var fortQueries = new System.Collections.Generic.List<string>();
                foreach (var st in fortFri.stops) fortQueries.Add(st.place.maps);
                log.Append($"  maps route (Fri 2h from Agra Fort): {VisitPlanner.RouteUrl("Agra Fort, Agra", fortQueries)}\n");
                if (urlFail != null) { log.Append($"FAIL: maps url check: {urlFail}\n"); return false; }
                log.Append("  maps url checks passed\n");
            }

            // The form and route pages are UI Toolkit (Screens/PlannerForm.uxml + Route.uxml, migration Phases 4-5):
            // VisitPlanner binds them, and UiToolkitBuilder checks their elements against this data.

            // ---- Guide's tips (uGUI until Phase 6) --------------------------------------------------------------
            // A host over the Home safe area, active only while the tips are open (VisitPlanner hides the UI Toolkit
            // route screen then, since the panel draws above every canvas). Close returns to the route.
            var route = NewRect("Planner Tips Host", safe);
            Stretch(route, Vector2.zero, Vector2.one);
            var tips = Panel("Tips Panel", route);
            tips.GetComponent<Image>().color = new Color(0.16f, 0.14f, 0.12f, 1f); // opaque: the route list is behind it
            tips.anchorMin = new Vector2(0, 0); tips.anchorMax = new Vector2(1, 1);
            tips.offsetMin = new Vector2(k_Margin, 200); tips.offsetMax = new Vector2(-k_Margin, -300);
            var tipsTitle = Text("Tips Title", tips, "Guide's tips", 44, k_Accent);
            tipsTitle.fontStyle = FontStyles.Bold; tipsTitle.alignment = TextAlignmentOptions.TopLeft;
            Anchor(tipsTitle.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -28), new Vector2(-2 * 32, 60));
            var tipsTag = Text("Tips Tag", tips, "Offline tips", 24, new Color(1, 1, 1, 0.6f));
            tipsTag.alignment = TextAlignmentOptions.TopLeft; tipsTag.fontStyle = FontStyles.Italic;
            Anchor(tipsTag.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -92), new Vector2(-2 * 32, 40));
            var tipsBody = Text("Tips Body", tips, "- Tip", k_BodyFont, Color.white);
            tipsBody.alignment = TextAlignmentOptions.TopLeft;
            tipsBody.paragraphSpacing = 24;
            tipsBody.overflowMode = TextOverflowModes.Ellipsis; // never spill out of the panel
            Stretch(tipsBody.rectTransform, Vector2.zero, Vector2.one);
            tipsBody.rectTransform.offsetMin = new Vector2(32, 48 + k_Touch); tipsBody.rectTransform.offsetMax = new Vector2(-32, -156);
            var tipsClose = Button("Tips Close Button", tips, res, "Close", false, out _);
            Anchor((RectTransform)tipsClose.transform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 24), new Vector2(-2 * 32, k_Touch));
            tips.gameObject.SetActive(false);
            route.gameObject.SetActive(false);

            // ---- Wiring -----------------------------------------------------------------------------------------
            var planner = homeRoot.gameObject.AddComponent<VisitPlanner>();
            plannerSo = new SerializedObject(planner);
            plannerSo.FindProperty("m_Data").objectReferenceValue = dataAsset;
            plannerSo.FindProperty("m_Flow").objectReferenceValue = flow;
            plannerSo.FindProperty("m_MainPage").objectReferenceValue = main.gameObject;
            plannerSo.FindProperty("m_TipsHost").objectReferenceValue = route.gameObject;
            plannerSo.FindProperty("m_TipsPanel").objectReferenceValue = tips.gameObject;
            plannerSo.FindProperty("m_TipsClose").objectReferenceValue = tipsClose;
            plannerSo.FindProperty("m_TipsBody").objectReferenceValue = tipsBody;
            plannerSo.FindProperty("m_TipsTag").objectReferenceValue = tipsTag;
            plannerSo.ApplyModifiedPropertiesWithoutUndo();
            log.Append($"planner: {data.places.Length} places, {data.starts.Length} starts, tips panel built\n");
            return true;
        }
    }
}
