using System;
using System.Collections.Generic;
using UnityEngine;

namespace Smarak.AR
{
    /// <summary>Planner data (Assets/Planner/AgraPlaces.json), parsed with JsonUtility.</summary>
    [Serializable]
    public class PlannerData
    {
        [Serializable] public class Start { public string id; public string name; }

        [Serializable]
        public class Place
        {
            public string id, name, blurb;
            public int minutes;      // time to spend there
            public int priority;     // higher = more worth seeing
            public string[] closedOn; // DayOfWeek names, e.g. "Friday"
            public bool ar;          // has an AR reconstruction in the app
        }

        [Serializable] public class Leg { public string a, b; public int minutes; }

        public string city;
        public int dayStartMinutes; // minutes after midnight the route starts (540 = 9:00 AM)
        public string travelNote;
        public Start[] starts;
        public Place[] places;
        public Leg[] travel;

        Dictionary<(string, string), int> m_Travel;

        public static PlannerData Parse(string json)
        {
            if (string.IsNullOrEmpty(json))
                return null;
            try
            {
                var d = JsonUtility.FromJson<PlannerData>(json);
                return d != null && d.starts != null && d.places != null && d.travel != null ? d : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        /// <summary>Travel minutes between two ids (either order); 0 for the same id; -1 when no leg is listed.</summary>
        public int Travel(string a, string b)
        {
            if (a == b)
                return 0;
            if (m_Travel == null)
            {
                m_Travel = new Dictionary<(string, string), int>();
                foreach (var l in travel)
                {
                    m_Travel[(l.a, l.b)] = l.minutes;
                    m_Travel[(l.b, l.a)] = l.minutes;
                }
            }
            return m_Travel.TryGetValue((a, b), out var m) ? m : -1;
        }

        public static bool IsClosed(Place p, DayOfWeek day)
        {
            if (p.closedOn == null)
                return false;
            foreach (var d in p.closedOn)
                if (string.Equals(d, day.ToString(), StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>Data problems (unknown ids, missing legs), empty when fine. The HUD builder fails on any.</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            var ids = new HashSet<string>();
            foreach (var p in places) ids.Add(p.id);
            foreach (var s in starts) ids.Add(s.id);
            foreach (var l in travel)
                if (!ids.Contains(l.a) || !ids.Contains(l.b))
                    problems.Add($"travel leg {l.a}-{l.b} names an unknown id");
            var nodes = new List<string>(ids);
            for (var i = 0; i < nodes.Count; i++)
                for (var j = i + 1; j < nodes.Count; j++)
                {
                    var isStartPair = Array.Exists(starts, s => s.id == nodes[i]) && Array.Exists(starts, s => s.id == nodes[j])
                                      && !Array.Exists(places, p => p.id == nodes[i] || p.id == nodes[j]);
                    if (!isStartPair && Travel(nodes[i], nodes[j]) < 0)
                        problems.Add($"no travel time {nodes[i]}-{nodes[j]}");
                }
            foreach (var p in places)
                if (p.minutes <= 0 || p.priority <= 0)
                    problems.Add($"place {p.id} needs minutes and priority > 0");
            return problems;
        }
    }

    /// <summary>
    /// Picks which places to visit, and in what order, from a start point within a time budget. Exhaustive search over
    /// every ordered subset (6 places: under 2,000 sequences), so the answer is the true best: the most priority that
    /// fits, ties broken by less total time. Travel counts from the start to the first stop and between stops; the
    /// route ends at the last stop (no return leg). Places closed on the chosen day are left out and reported.
    /// </summary>
    public static class RoutePlanner
    {
        public struct Stop
        {
            public PlannerData.Place place;
            public int travelBefore; // minutes from the previous point
            public int arrive;       // minutes after midnight
            public int leave;
        }

        public class Route
        {
            public List<Stop> stops = new List<Stop>();
            public List<PlannerData.Place> closed = new List<PlannerData.Place>();
            public int totalMinutes;
        }

        public static Route Plan(PlannerData data, string startId, int budgetMinutes, DayOfWeek day)
        {
            var route = new Route();
            var open = new List<PlannerData.Place>();
            foreach (var p in data.places)
            {
                if (PlannerData.IsClosed(p, day)) route.closed.Add(p);
                else open.Add(p);
            }

            var best = new List<int>();
            var bestScore = 0;
            var bestTime = int.MaxValue;
            var path = new List<int>();
            var used = new bool[open.Count];

            void Search(string at, int time, int score)
            {
                if (score > bestScore || (score == bestScore && score > 0 && time < bestTime))
                {
                    bestScore = score; bestTime = time;
                    best = new List<int>(path);
                }
                for (var i = 0; i < open.Count; i++)
                {
                    if (used[i]) continue;
                    var leg = data.Travel(at, open[i].id);
                    if (leg < 0) continue;
                    var t = time + leg + open[i].minutes;
                    if (t > budgetMinutes) continue;
                    used[i] = true; path.Add(i);
                    Search(open[i].id, t, score + open[i].priority);
                    path.RemoveAt(path.Count - 1); used[i] = false;
                }
            }
            Search(startId, 0, 0);

            var clock = data.dayStartMinutes;
            var prev = startId;
            foreach (var i in best)
            {
                var leg = data.Travel(prev, open[i].id);
                var s = new Stop { place = open[i], travelBefore = leg, arrive = clock + leg };
                s.leave = s.arrive + open[i].minutes;
                route.stops.Add(s);
                clock = s.leave;
                prev = open[i].id;
            }
            route.totalMinutes = clock - data.dayStartMinutes;
            return route;
        }

        /// <summary>"9:05 AM" from minutes after midnight.</summary>
        public static string Clock(int minutes)
        {
            var h = (minutes / 60) % 24; var m = minutes % 60;
            var h12 = h % 12 == 0 ? 12 : h % 12;
            return $"{h12}:{m:00} {(h < 12 ? "AM" : "PM")}";
        }

        /// <summary>"2 h", "1 h 30 min", "45 min".</summary>
        public static string Duration(int minutes)
        {
            var h = minutes / 60; var m = minutes % 60;
            if (h == 0) return $"{m} min";
            return m == 0 ? $"{h} h" : $"{h} h {m} min";
        }
    }
}
