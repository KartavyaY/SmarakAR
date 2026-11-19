using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;

namespace Smarak.AR
{
    /// <summary>
    /// Minimal Gemini (Google AI Studio) text call for the planner's "Guide's tips" and the guide card's questions. The API key is read at runtime from
    /// Resources/Secrets/gemini_key.txt, which is git-ignored and never serialized into a scene. No key = no call
    /// (callers show their offline text). The key goes in the x-goog-api-key header, never in the URL.
    /// </summary>
    public static class GeminiClient
    {
        // Measured 18 Nov 2026 with the demo key: 3.5 Flash-Lite at minimal thinking answered in 3-9 s;
        // 3.1 Flash-Lite in 1-5 s but sometimes 503 under load. Try the first, then the second on an HTTP error.
        static readonly string[] k_Models = { "gemini-3.5-flash-lite", "gemini-3.1-flash-lite" };
        const string k_Endpoint = "https://generativelanguage.googleapis.com/v1beta/models/{0}:generateContent";
        const string k_KeyResource = "Secrets/gemini_key";
        const int k_TimeoutSeconds = 12;

        static string s_Key;
        static bool s_KeyLoaded;

        public static bool HasKey => !string.IsNullOrEmpty(Key);

        static string Key
        {
            get
            {
                if (!s_KeyLoaded)
                {
                    s_KeyLoaded = true;
                    var asset = Resources.Load<TextAsset>(k_KeyResource);
                    s_Key = asset != null ? asset.text.Trim() : null;
                    if (asset != null) Resources.UnloadAsset(asset);
                }
                return s_Key;
            }
        }

        /// <summary>The model's reply text, or null on any failure (no key, network, timeout, HTTP error, empty reply).</summary>
        public static async Awaitable<string> Generate(string prompt, int maxTokens = 400, float temperature = 0.4f)
        {
            if (!HasKey)
                return null;
            var body = JsonUtility.ToJson(new Request
            {
                contents = new[] { new Content { parts = new[] { new Part { text = prompt } } } },
                generationConfig = new GenConfig
                {
                    temperature = temperature,
                    maxOutputTokens = maxTokens,
                    thinkingConfig = new ThinkingConfig { thinkingLevel = "minimal" }, // more thinking ate the token cap in tests
                },
            });
            foreach (var model in k_Models)
            {
                var (text, retry) = await Call(model, body);
                if (text != null) return text;
                if (!retry) return null;
            }
            return null;
        }

        /// <returns>Reply text (or null) and whether another model is worth trying.</returns>
        static async Awaitable<(string, bool)> Call(string model, string body)
        {
            using var req = new UnityWebRequest(string.Format(k_Endpoint, model), UnityWebRequest.kHttpVerbPOST);
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("x-goog-api-key", Key);
            req.timeout = k_TimeoutSeconds;
            try
            {
                await req.SendWebRequest();
            }
            catch (Exception) { /* result checked below; SendWebRequest can throw on cancellation */ }

            if (req.result != UnityWebRequest.Result.Success)
            {
                // Log the status only: the body can echo request details. Only a retired model (404), rate limit (429)
                // or server load (5xx) is worth the second model; a bad key (400/401/403) or a timeout is not.
                Debug.LogWarning($"GeminiClient: {model} failed ({req.result}, HTTP {req.responseCode})");
                var code = req.responseCode;
                return (null, req.result == UnityWebRequest.Result.ProtocolError && (code == 404 || code == 429 || code >= 500));
            }
            try
            {
                var resp = JsonUtility.FromJson<Response>(req.downloadHandler.text);
                if (resp?.candidates == null || resp.candidates.Length == 0 || resp.candidates[0].content?.parts == null)
                    return (null, true);
                var sb = new StringBuilder();
                foreach (var p in resp.candidates[0].content.parts)
                    if (!string.IsNullOrEmpty(p.text)) sb.Append(p.text);
                var text = sb.ToString().Trim();
                if (resp.candidates[0].finishReason == "MAX_TOKENS")
                {
                    // Cut off mid-sentence: keep only the complete lines before the last one.
                    var cut = text.LastIndexOf('\n');
                    text = cut > 0 ? text.Substring(0, cut).Trim() : "";
                }
                return (text.Length > 0 ? text : null, text.Length == 0);
            }
            catch (ArgumentException)
            {
                return (null, true);
            }
        }

        /// <summary>
        /// Makes a reply safe to show: curly quotes and dashes to ASCII, markdown marks and angle brackets dropped, characters the
        /// <paramref name="font"/> cannot draw dropped, blank lines and preamble lines ending ":" skipped.
        /// <paramref name="bullets"/>: every line becomes "- line" (list markers such as "•", "-", "1." normalised) and
        /// lines are joined with newlines; otherwise lines are joined with spaces into one paragraph.
        /// At most <paramref name="maxLines"/> lines are kept. Null if nothing is left.
        /// </summary>
        public static string CleanText(string text, TMP_FontAsset font, int maxLines, bool bullets) =>
            CleanText(text, c => font == null || font.HasCharacter(c, true), maxLines, bullets);

        /// <summary>As above, with <paramref name="canDraw"/> deciding which characters the target font can draw (UI Toolkit).</summary>
        public static string CleanText(string text, Func<char, bool> canDraw, int maxLines, bool bullets)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            var lines = new List<string>();
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                var sb = new StringBuilder();
                foreach (var ch in raw)
                {
                    var c = ch switch
                    {
                        '\u2018' or '\u2019' => '\'',
                        '\u201C' or '\u201D' => '"',
                        '\u2013' or '\u2014' => '-',
                        _ => ch,
                    };
                    if (c == '*' || c == '#' || c == '`' || c == '<' || c == '>') continue; // markdown, and TMP rich-text tags
                    if (c == ' ' || canDraw == null || canDraw(c)) sb.Append(c);
                }
                var line = sb.ToString().Trim();
                if (line.Length == 0 || line.EndsWith(":")) continue; // blank, or a preamble like "Here are 3 tips:"
                if (bullets)
                {
                    // Normalise bullets ("•", "-", "1.") to "- "; a list number needs a space after it, so "2.30 PM" stays.
                    line = System.Text.RegularExpressions.Regex.Replace(line, @"^(\u2022\s*|-\s*|\d+[.)]\s+)", "");
                    if (line.Length == 0) continue;
                    line = "- " + line;
                }
                lines.Add(line);
                if (lines.Count == maxLines) break;
            }
            return lines.Count > 0 ? string.Join(bullets ? "\n" : " ", lines) : null;
        }

        // JsonUtility shapes for the request and the parts of the response we read.
        [Serializable] class Part { public string text; }
        [Serializable] class Content { public Part[] parts; }
        [Serializable] class ThinkingConfig { public string thinkingLevel; }
        [Serializable] class GenConfig { public float temperature; public int maxOutputTokens; public ThinkingConfig thinkingConfig; }
        [Serializable] class Request { public Content[] contents; public GenConfig generationConfig; }
        [Serializable] class Candidate { public Content content; public string finishReason; }
        [Serializable] class Response { public Candidate[] candidates; }
    }
}
