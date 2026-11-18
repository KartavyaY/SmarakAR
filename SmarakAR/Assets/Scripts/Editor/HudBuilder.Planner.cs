using Smarak.AR;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Smarak.Editor
{
    /// <summary>
    /// "Plan My Visit" pages inside the Home screen (Form and Route, siblings of Home Main), plus the VisitPlanner
    /// wiring. Part of HudBuilder, so one Build Demo HUD run builds Home, the planner, the HUD and AppFlow together.
    /// </summary>
    public static partial class HudBuilder
    {
        const string k_PlannerDataPath = "Assets/Planner/AgraPlaces.json";
        const float k_StopRow = 128f;   // stop row height (its AR button is 96 = 47 pt)
        const float k_StopDetail = k_Touch + 16f; // extra height when a stop row is open (fact + "Get directions")
        const float k_TravelRow = 44f;

        /// <summary>Builds the pages and wires VisitPlanner on the Home root. False (with a log line) on any problem.</summary>
        static bool BuildPlanner(RectTransform homeRoot, RectTransform safe, RectTransform main, Button planBtn, AppFlow flow,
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

            // ---- Form page --------------------------------------------------------------------------------------
            var form = NewRect("Planner Form", safe);
            Stretch(form, Vector2.zero, Vector2.one);
            var formBack = BackButton(form, res);
            PageTitle(form, "Plan your visit", $"{data.city}, in the time you have");
            var startChips = ChipSection(form, res, "Start from", -330, System.Array.ConvertAll(data.starts, s => s.name));
            var hourChips = ChipSection(form, res, "Time you have", -520, new[] { "2 h", "4 h", "6 h", "Full day" }, 1); // VisitPlanner default: 4 h
            var dayChips = ChipSection(form, res, "Day", -710, new[] { "Today", "Tomorrow" });
            // Only changes the Gemini tips prompt (VisitPlanner.TipsPrompt); Anyone = no change.
            var visitorChips = ChipSection(form, res, "Visiting as", -900, VisitPlanner.k_Visitors);
            var make = Button("Make Route Button", form, res, "Make my route", true, out var makeLabel);
            makeLabel.fontSizeMax = 36; makeLabel.fontSize = 36;
            Anchor((RectTransform)make.transform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 48), new Vector2(-2 * k_Margin, 112));
            form.gameObject.SetActive(false);

            // ---- Route page -------------------------------------------------------------------------------------
            var route = NewRect("Planner Route", safe);
            Stretch(route, Vector2.zero, Vector2.one);
            var routeBack = BackButton(route, res);
            PageTitle(route, "Your route", "From …", out var routeTitle, out var routeSub);

            var list = NewRect("Route List", route);
            list.anchorMin = new Vector2(0, 0); list.anchorMax = new Vector2(1, 1);
            list.offsetMin = new Vector2(k_Margin, 200); list.offsetMax = new Vector2(-k_Margin, -300);
            var vl = list.gameObject.AddComponent<VerticalLayoutGroup>();
            vl.spacing = 6;
            vl.childAlignment = TextAnchor.UpperCenter;
            vl.childControlWidth = vl.childControlHeight = true;
            vl.childForceExpandWidth = true; vl.childForceExpandHeight = false;

            // Stop row template: a fixed Summary (time | name + detail | optional "View in AR") and, under it, Details
            // (a short fact and "Get directions"), hidden until the row is tapped. VisitPlanner grows the row to show it.
            var stop = Panel("Stop Row Template", list);
            stop.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.07f);
            Fixed(stop.gameObject, k_StopRow);
            var stopButton = stop.gameObject.AddComponent<Button>(); // tap: open / close the details
            stopButton.transition = Selectable.Transition.None;
            stopButton.targetGraphic = stop.GetComponent<Image>();
            var summary = NewRect("Summary", stop);
            Anchor(summary, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), Vector2.zero, new Vector2(0, k_StopRow));

            var time = Text("Time", summary, "9:00 AM", 28, k_Accent);
            time.fontStyle = FontStyles.Bold; time.alignment = TextAlignmentOptions.MidlineLeft;
            Anchor(time.rectTransform, new Vector2(0, 0), new Vector2(0, 1), new Vector2(0, 0.5f), new Vector2(k_Pad, 0), new Vector2(150, 0));
            // Under the time: "More ›" / "Less ‹", so people know the row opens.
            var moreHint = Text("More Hint", summary, VisitPlanner.k_More, 22, new Color(1, 1, 1, 0.55f));
            moreHint.alignment = TextAlignmentOptions.BottomLeft;
            Anchor(moreHint.rectTransform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(0, 0), new Vector2(k_Pad, 10), new Vector2(150, 30));
            foreach (var hint in new[] { VisitPlanner.k_More, VisitPlanner.k_Less })
                foreach (var ch in hint)
                    if (ch != ' ' && !moreHint.font.HasCharacter(ch, true))
                    { log.Append($"FAIL: the font has no '{ch}' for the stop row hint\n"); return false; }
            var name = Text("Name", summary, "Place", 34, Color.white);
            name.fontStyle = FontStyles.Bold; name.alignment = TextAlignmentOptions.BottomLeft;
            name.textWrappingMode = TextWrappingModes.NoWrap; name.overflowMode = TextOverflowModes.Ellipsis;
            Anchor(name.rectTransform, new Vector2(0, 0.5f), new Vector2(1, 1), new Vector2(0, 0.5f), Vector2.zero, Vector2.zero);
            name.rectTransform.offsetMin = new Vector2(180, 0); name.rectTransform.offsetMax = new Vector2(-k_Pad, -14);
            var detail = Text("Detail", summary, "Spend 1 h", 22, new Color(1, 1, 1, 0.7f));
            detail.alignment = TextAlignmentOptions.TopLeft;
            detail.overflowMode = TextOverflowModes.Ellipsis; // never spill out of the row
            Anchor(detail.rectTransform, new Vector2(0, 0), new Vector2(1, 0.5f), new Vector2(0, 0.5f), Vector2.zero, Vector2.zero);
            detail.rectTransform.offsetMin = new Vector2(180, 8); detail.rectTransform.offsetMax = new Vector2(-k_Pad, -4);
            var arBtn = Button("AR Button", summary, res, "View in AR", true, out var arLabel);
            arLabel.fontSizeMax = 24; arLabel.fontSize = 24;
            Anchor((RectTransform)arBtn.transform, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-16, 0), new Vector2(200, k_Touch));
            // With the AR button showing, name and detail stop short of it (VisitPlanner toggles the button per stop).
            name.rectTransform.offsetMax = new Vector2(-k_Pad - 210, -14);
            detail.rectTransform.offsetMax = new Vector2(-k_Pad - 210, -4);

            // Details: fact on the left, a map-pin button on the right that opens this place in Google Maps.
            var details = NewRect("Details", stop);
            Anchor(details, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -k_StopRow), new Vector2(0, k_StopDetail));
            var mapBtn = Button("Map Button", details, res, "", false, out var mapText);
            Object.DestroyImmediate(mapText.gameObject);
            Anchor((RectTransform)mapBtn.transform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(1, 1), new Vector2(-16, 0), new Vector2(k_Touch, k_Touch));
            var pin = NewRect("Pin", mapBtn.transform);
            Anchor(pin, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(52, 52));
            var pinImg = pin.gameObject.AddComponent<Image>();
            pinImg.sprite = s_MapPin; pinImg.color = k_Accent; pinImg.raycastTarget = false;
            var fact = Text("Fact", details, "Fact", 22, new Color(1, 1, 1, 0.85f));
            fact.alignment = TextAlignmentOptions.TopLeft;
            fact.overflowMode = TextOverflowModes.Ellipsis;
            Anchor(fact.rectTransform, new Vector2(0, 0), new Vector2(1, 1), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            fact.rectTransform.offsetMin = new Vector2(k_Pad, 12); fact.rectTransform.offsetMax = new Vector2(-16 - k_Touch - 16, 0);
            // Every fact must fit beside the button (width: list 752 minus the button column).
            var factWidth = (k_CanvasWidth - 2 * k_Margin) - k_Pad - (16 + k_Touch + 16);
            foreach (var pl in data.places)
            {
                var h = fact.GetPreferredValues(pl.fact, factWidth, 0f).y;
                if (h > k_StopDetail - 12 + 0.5f) { log.Append($"FAIL: fact for {pl.id} needs {h:0} of {k_StopDetail - 12} units: shorten it\n"); return false; }
            }
            details.gameObject.SetActive(false);

            var travel = NewRect("Travel Row Template", list);
            Fixed(travel.gameObject, k_TravelRow);
            var travelText = Text("Text", travel, "20 min by road", 24, new Color(1, 1, 1, 0.55f));
            travelText.alignment = TextAlignmentOptions.MidlineLeft; travelText.fontStyle = FontStyles.Italic;
            Stretch(travelText.rectTransform, Vector2.zero, Vector2.one);
            travelText.rectTransform.offsetMin = new Vector2(180, 0);

            var foot = Text("Route Footnote", route, "", 22, new Color(1, 1, 1, 0.6f));
            foot.alignment = TextAlignmentOptions.BottomLeft;
            stop.gameObject.SetActive(false);   // templates: VisitPlanner clones them
            travel.gameObject.SetActive(false);
            Anchor(foot.rectTransform, new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 0), new Vector2(0, 24), new Vector2(-2 * k_Margin, 160));

            // Guide's tips: gold button opposite Back; it opens a panel over the route list (the list has no room
            // for a card on long routes). VisitPlanner fills it with Gemini's tips, or the offline ones.
            // Directions (Google Maps) between Back (24..194) and Guide's tips (516..776).
            var dirBtn = Button("Directions Button", route, res, "Directions", false, out _);
            Anchor((RectTransform)dirBtn.transform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(k_Margin + 170 + 16, -24), new Vector2(230, k_Touch));
            var tipsBtn = Button("Tips Button", route, res, "Guide's tips", true, out _);
            Anchor((RectTransform)tipsBtn.transform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(1, 1), new Vector2(-k_Margin, -24), new Vector2(260, k_Touch));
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
            plannerSo.FindProperty("m_FormPage").objectReferenceValue = form.gameObject;
            plannerSo.FindProperty("m_RoutePage").objectReferenceValue = route.gameObject;
            plannerSo.FindProperty("m_PlanButton").objectReferenceValue = planBtn;
            plannerSo.FindProperty("m_FormBack").objectReferenceValue = formBack;
            SetArray(plannerSo, "m_StartChips", startChips);
            SetArray(plannerSo, "m_HourChips", hourChips);
            SetArray(plannerSo, "m_DayChips", dayChips);
            SetArray(plannerSo, "m_VisitorChips", visitorChips);
            plannerSo.FindProperty("m_MakeRoute").objectReferenceValue = make;
            plannerSo.FindProperty("m_RouteBack").objectReferenceValue = routeBack;
            plannerSo.FindProperty("m_RouteTitle").objectReferenceValue = routeTitle;
            plannerSo.FindProperty("m_RouteSubtitle").objectReferenceValue = routeSub;
            plannerSo.FindProperty("m_List").objectReferenceValue = list;
            plannerSo.FindProperty("m_StopTemplate").objectReferenceValue = stop.gameObject;
            plannerSo.FindProperty("m_TravelTemplate").objectReferenceValue = travel.gameObject;
            plannerSo.FindProperty("m_Footnote").objectReferenceValue = foot;
            plannerSo.FindProperty("m_DirectionsButton").objectReferenceValue = dirBtn;
            plannerSo.FindProperty("m_TipsButton").objectReferenceValue = tipsBtn;
            plannerSo.FindProperty("m_TipsPanel").objectReferenceValue = tips.gameObject;
            plannerSo.FindProperty("m_TipsClose").objectReferenceValue = tipsClose;
            plannerSo.FindProperty("m_TipsBody").objectReferenceValue = tipsBody;
            plannerSo.FindProperty("m_TipsTag").objectReferenceValue = tipsTag;
            plannerSo.FindProperty("m_ChipOn").colorValue = k_Accent;
            plannerSo.FindProperty("m_ChipOff").colorValue = k_Secondary;
            plannerSo.FindProperty("m_TextOn").colorValue = k_AccentLight; // outlined chips: amber rim + tint, amber label
            plannerSo.FindProperty("m_TextOff").colorValue = k_Text;
            plannerSo.ApplyModifiedPropertiesWithoutUndo();
            log.Append($"planner: {data.places.Length} places, {data.starts.Length} starts, pages built\n");
            return true;
        }

        static void SetArray(SerializedObject so, string prop, Button[] items)
        {
            var p = so.FindProperty(prop);
            p.arraySize = items.Length;
            for (var i = 0; i < items.Length; i++)
                p.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }

        static Button BackButton(RectTransform page, TMP_DefaultControls.Resources res)
        {
            var b = Button("Back Button", page, res, "Back", false, out _);
            Anchor((RectTransform)b.transform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(k_Margin, -24), new Vector2(170, k_Touch));
            return b;
        }

        static void PageTitle(RectTransform page, string title, string subtitle) => PageTitle(page, title, subtitle, out _, out _);

        static void PageTitle(RectTransform page, string title, string subtitle, out TMP_Text titleText, out TMP_Text subText)
        {
            titleText = Text("Page Title", page, title, 56, Color.white);
            titleText.fontStyle = FontStyles.Bold; titleText.alignment = TextAlignmentOptions.MidlineLeft;
            Anchor(titleText.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -150), new Vector2(-2 * k_Margin, 80));
            subText = Text("Page Subtitle", page, subtitle, 28, new Color(1, 1, 1, 0.7f));
            subText.alignment = TextAlignmentOptions.TopLeft;
            Anchor(subText.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, -232), new Vector2(-2 * k_Margin, 60));
        }

        /// <summary>A gold section label over a row of equal chips; returns the chips (the one at selected starts gold).</summary>
        static Button[] ChipSection(RectTransform page, TMP_DefaultControls.Resources res, string label, float top, string[] names, int selected = 0)
        {
            var l = Text(label + " Label", page, label, k_LabelFont, k_Accent);
            l.alignment = TextAlignmentOptions.MidlineLeft;
            Anchor(l.rectTransform, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, top), new Vector2(-2 * k_Margin, 40));
            var row = NewRect(label + " Chips", page);
            Anchor(row, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), new Vector2(0, top - 50), new Vector2(-2 * k_Margin, k_Touch));
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 10;
            h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = h.childForceExpandHeight = true;
            var chips = new Button[names.Length];
            for (var i = 0; i < names.Length; i++)
            {
                // Outlined chips; VisitPlanner paints the selection (amber rim + tint, amber label). Same start state here.
                chips[i] = Button($"{label} {names[i]} Chip", row, res, names[i], false, out var t);
                if (i == selected) { chips[i].image.color = k_Accent; t.color = k_AccentLight; }
                t.fontSizeMax = 26; t.fontSizeMin = 18; t.fontSize = 26;
            }
            return chips;
        }
    }
}
