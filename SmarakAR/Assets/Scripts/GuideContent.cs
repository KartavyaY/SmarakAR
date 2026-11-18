using System;
using UnityEngine;

namespace Smarak.AR
{
    /// <summary>One tappable part in GuideContent.json. Extra JSON fields (such as "sources") are ignored.</summary>
    [Serializable]
    public class GuidePart
    {
        public string id;
        public string title;
        public string[] facts;
        public GuideQuestion[] questions;
    }

    /// <summary>A question chip on the guide card: its label and the offline answer shown without Gemini.</summary>
    [Serializable]
    public class GuideQuestion
    {
        public string q;
        public string answer;
    }

    /// <summary>Root of GuideContent.json: <c>{ "parts": [ ... ] }</c>.</summary>
    [Serializable]
    public class GuideContent
    {
        public GuidePart[] parts;
        /// <summary>Standalone facts (no "it" / "they" pointing at a part) for the Home screen's "Did you know?".</summary>
        public string[] homeFacts;

        /// <summary>Parses the JSON text; returns null when it is empty or invalid.</summary>
        public static GuideContent Parse(string json)
        {
            if (string.IsNullOrEmpty(json))
                return null;
            try
            {
                return JsonUtility.FromJson<GuideContent>(json);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        /// <summary>Finds a part by id, or null.</summary>
        public GuidePart Find(string id)
        {
            if (parts == null)
                return null;
            foreach (var p in parts)
                if (p != null && p.id == id)
                    return p;
            return null;
        }
    }
}
