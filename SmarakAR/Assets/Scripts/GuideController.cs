using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Smarak.AR
{
    /// <summary>
    /// Tappable guide for the locked monument: activates the prefab's "Hotspots", turns a tap on a part
    /// into a guide card (one fact per page) and tints the part while its card is open.
    /// </summary>
    /// <remarks>
    /// Built and wired by Smarak > Build Demo HUD (HudBuilder). <see cref="SmarakHUD"/> owns the Lock state and
    /// calls <see cref="SetLocked"/>; this component only ever acts while locked. A tap is a press that did not
    /// start over UI, moved less than 20 points, lasted less than 0.6 s and is acted on at RELEASE. The press
    /// is remembered from its start, so the release of the tap that pressed Lock or Close can never open a card.
    /// Question chips: each part has two questions; tapping one asks Gemini (2-3 sentences, grounded in the part's facts)
    /// and shows the reply, or the part's offline answer when there is no key, no network or no usable reply. Every
    /// question tap, page change, part change and close bumps a request number, so a late reply never overwrites a
    /// newer state. Back / Next from an answer return to the fact that was showing.
    /// Picking: nearest hotspot volume hit along the camera ray, else the nearest hotspot within 25 points of
    /// the tap (projected collider centre). Hotspots of a group hidden by the Reconstruction slider are skipped.
    /// </remarks>
    public class GuideController : MonoBehaviour
    {
        [SerializeField] TextAsset m_Content;
        [SerializeField] GameObject m_CardPanel;
        [SerializeField] TMP_Text m_Title;
        [SerializeField] TMP_Text m_Body;
        [SerializeField] TMP_Text m_Page;
        [SerializeField] Button m_NextButton;
        [SerializeField] Button m_BackButton;
        [SerializeField] Button m_CloseButton;
        [SerializeField] Button[] m_QuestionChips;

        /// <summary>Page label while an answer shows. Public so the editor render check uses the same strings.</summary>
        public const string k_TagAI = "Guide AI", k_TagOffline = "Offline", k_TagLoading = "\u2026";
        public const string k_LoadingBody = "Asking Gemini\u2026";
        const int k_AnswerMaxLines = 4;

        const string k_HotspotsName = "Hotspots";
        const float k_MaxTapSeconds = 0.6f;
        const float k_DragPoints = 20f;
        const float k_ToleranceScreenPoints = 25f;
        const float k_PulseSeconds = 2.5f;
        const float k_SteadyTint = 0.40f;
        const float k_PeakTint = 0.90f;

        GuideContent m_Parsed;
        MonumentLayers m_Monument;
        Transform m_HotspotsRoot;
        GuideHotspot[] m_Hotspots = System.Array.Empty<GuideHotspot>();
        bool m_Locked;

        GuidePart m_Part;
        Renderer[] m_Highlighted;
        int m_Page0;
        float m_HighlightStart;
        int m_Question = -1;    // index of the answer showing, or -1 while a fact shows
        bool m_Loading;         // a Gemini request for m_Question is in flight
        int m_Request;          // bumped on every state change: a late Gemini reply for an older state is dropped
        UnityEngine.Events.UnityAction[] m_ChipActions;

        bool m_TapActive;
        bool m_TapOverUI;
        bool m_TapDragged;
        float m_TapStartTime;
        Vector2 m_TapStart;

        /// <summary>True while a guide card is on screen (the HUD hides its controls panel meanwhile).</summary>
        public bool cardOpen => m_CardPanel != null && m_CardPanel.activeSelf;

        void Awake()
        {
            m_Parsed = m_Content != null ? GuideContent.Parse(m_Content.text) : null;
            if (m_Parsed == null)
                Debug.LogWarning("GuideController: GuideContent.json missing or invalid; the guide is disabled.", this);
            if (m_CardPanel != null)
                m_CardPanel.SetActive(false);
        }

        void OnEnable()
        {
            m_NextButton.onClick.AddListener(OnNext);
            m_BackButton.onClick.AddListener(OnBack);
            m_CloseButton.onClick.AddListener(CloseCard);
            if (m_QuestionChips != null)
            {
                m_ChipActions = new UnityEngine.Events.UnityAction[m_QuestionChips.Length];
                for (var i = 0; i < m_QuestionChips.Length; i++)
                {
                    var index = i;
                    m_ChipActions[i] = () => OnQuestion(index);
                    if (m_QuestionChips[i] != null) m_QuestionChips[i].onClick.AddListener(m_ChipActions[i]);
                }
            }
        }

        void OnDisable()
        {
            m_NextButton.onClick.RemoveListener(OnNext);
            m_BackButton.onClick.RemoveListener(OnBack);
            m_CloseButton.onClick.RemoveListener(CloseCard);
            if (m_QuestionChips != null && m_ChipActions != null)
                for (var i = 0; i < m_QuestionChips.Length && i < m_ChipActions.Length; i++)
                    if (m_QuestionChips[i] != null) m_QuestionChips[i].onClick.RemoveListener(m_ChipActions[i]);
            m_TapActive = false;
            // Drop any pending reply and put the fact back, so the card never sits on "Asking Gemini...".
            // No SetActive here: changing objects while the HUD root is being deactivated is an error.
            if (m_Part != null && m_Question >= 0)
                ShowPage();
            m_Request++;
            m_Loading = false;
            // The highlight lives on the monument's renderers: never leave it behind.
            ClearHighlight();
        }

        /// <summary>
        /// Locks (hotspots on, taps open cards) or unlocks (hotspots off, card closed, highlight cleared).
        /// Safe to call with a null or already destroyed monument; idempotent.
        /// </summary>
        public void SetLocked(MonumentLayers monument, bool locked)
        {
            if (locked && monument != null)
            {
                m_Monument = monument;
                m_HotspotsRoot = monument.transform.Find(k_HotspotsName);
                if (m_HotspotsRoot != null)
                {
                    m_HotspotsRoot.gameObject.SetActive(true);
                    m_Hotspots = m_HotspotsRoot.GetComponentsInChildren<GuideHotspot>(true);
                }
                else
                {
                    Debug.LogWarning("GuideController: monument has no 'Hotspots' child; rebuild the prefab.", this);
                    m_Hotspots = System.Array.Empty<GuideHotspot>();
                }
                m_Locked = true;
                m_TapActive = false; // a press that began before the lock never counts
                return;
            }

            m_Locked = false;
            m_TapActive = false;
            CloseCard();
            // Unity's null check: the root is gone when the monument was deleted.
            if (m_HotspotsRoot != null)
                m_HotspotsRoot.gameObject.SetActive(false);
            m_HotspotsRoot = null;
            m_Monument = null;
            m_Hotspots = System.Array.Empty<GuideHotspot>();
        }

        void Update()
        {
            UpdateHighlightPulse();

            if (!m_Locked)
                return;

            // The monument was destroyed while locked (Delete, Reset): drop everything.
            if (m_Monument == null)
            {
                SetLocked(null, false);
                return;
            }

            PollTap();
        }

        // ---- tap handling -------------------------------------------------------------------------------

        static float PointScale()
        {
            // Points -> pixels. 160 dpi is the 1x iOS point density. Unknown dpi: assume a 3x phone (2x in the editor).
            var dpi = Screen.dpi;
            return dpi > 0f ? dpi / 160f : Application.isEditor ? 2f : 3f;
        }

        // uGUI (EventSystem) or a UI Toolkit panel under the finger.
        static bool IsOverUI(Vector2 pos) => UiPointer.IsOver(pos);

        void PollTap()
        {
            var touch = Touchscreen.current?.primaryTouch;
            var mouse = Mouse.current;

            bool down, pressed, released;
            Vector2 pos;
            if (touch != null && (touch.press.isPressed || touch.press.wasPressedThisFrame || touch.press.wasReleasedThisFrame))
            {
                down = touch.press.isPressed;
                pressed = touch.press.wasPressedThisFrame;
                released = touch.press.wasReleasedThisFrame;
                pos = touch.position.ReadValue();
            }
            else if (mouse != null)
            {
                down = mouse.leftButton.isPressed;
                pressed = mouse.leftButton.wasPressedThisFrame;
                released = mouse.leftButton.wasReleasedThisFrame;
                pos = mouse.position.ReadValue();
            }
            else
                return;

            if (pressed)
            {
                m_TapActive = true;
                m_TapStart = pos;
                m_TapStartTime = Time.unscaledTime;
                m_TapDragged = false;
                m_TapOverUI = IsOverUI(pos);
            }

            if (!m_TapActive)
                return;

            // The UI module may not have seen the pointer on the first frame: keep OR-ing while it is down.
            if (down)
            {
                m_TapOverUI |= IsOverUI(pos);
                if ((pos - m_TapStart).magnitude > k_DragPoints * PointScale())
                    m_TapDragged = true;
            }

            if (!released)
                return;

            m_TapActive = false;
            if (m_TapOverUI || m_TapDragged || Time.unscaledTime - m_TapStartTime > k_MaxTapSeconds)
                return;
            if ((pos - m_TapStart).magnitude > k_DragPoints * PointScale())
                return;

            var hotspot = Pick(pos);
            if (hotspot != null)
                OpenCard(hotspot);
        }

        /// <summary>Chooses the hotspot for a screen position, or null. See <see cref="PickAt"/>.</summary>
        GuideHotspot Pick(Vector2 screenPos)
        {
            var cam = Camera.main;
            if (cam == null || m_Monument == null)
                return null;
            return PickAt(cam, screenPos, m_Monument, m_Hotspots, k_ToleranceScreenPoints * PointScale());
        }

        /// <summary>
        /// The whole pick: nearest tappable volume along the camera ray; if the ray hits nothing, or its nearest
        /// hit is an occluder (plain tomb or plinth), the nearest hotspot whose projected collider centre is within
        /// <paramref name="tolerancePx"/> of the tap. Behind an occluder hit a candidate only counts when its nearest
        /// point to the camera is closer than that hit, so a front minaret beside a plinth hit passes and a rear
        /// minaret seen through the tomb is rejected.
        /// </summary>
        public static GuideHotspot PickAt(Camera cam, Vector2 screenPos, MonumentLayers monument, GuideHotspot[] hotspots, float tolerancePx)
        {
            var best = PickAlongRay(cam.ScreenPointToRay(screenPos), monument, out var blocked, out var occluderDistance);
            if (!blocked && best != null)
                return best;

            var limit = blocked ? occluderDistance : float.MaxValue;
            var camPos = cam.transform.position;
            var bestDistance = float.MaxValue;
            foreach (var h in hotspots)
            {
                if (h == null || h.isOccluder || !IsTappable(h, monument) || !h.TryGetComponent<Collider>(out var col))
                    continue;
                var sp = cam.WorldToScreenPoint(col.bounds.center);
                if (sp.z <= 0f)
                    continue;
                var d = Vector2.Distance(screenPos, sp);
                // Half a pixel of slack for float rounding at exactly the tolerance.
                if (d > tolerancePx + 0.5f || d >= bestDistance)
                    continue;
                if (blocked && Vector3.Distance(camPos, col.ClosestPoint(camPos)) >= limit)
                    continue;
                best = h;
                bestDistance = d;
            }
            return best;
        }

        static bool IsTappable(GuideHotspot h, MonumentLayers monument) =>
            h.transform.IsChildOf(monument.transform) && monument.IsGroupVisible(h.group);

        /// <summary>
        /// Nearest hotspot volume hit by <paramref name="ray"/> among the monument's volumes whose group is visible.
        /// Occluder volumes (no part id) take part: when the nearest hit is one, <paramref name="blocked"/> is true
        /// and null is returned. Volumes in front of an occluder (pishtaq boxes, chhatris, dome) win when nearer.
        /// </summary>
        public static GuideHotspot PickAlongRay(Ray ray, MonumentLayers monument, out bool blocked) =>
            PickAlongRay(ray, monument, out blocked, out _);

        /// <summary>As above; <paramref name="occluderDistance"/> is the distance along the ray to the occluder hit when blocked.</summary>
        public static GuideHotspot PickAlongRay(Ray ray, MonumentLayers monument, out bool blocked, out float occluderDistance)
        {
            blocked = false;
            occluderDistance = float.MaxValue;
            GuideHotspot nearest = null;
            var nearestDistance = float.MaxValue;
            foreach (var hit in Physics.RaycastAll(ray, 100f, ~0, QueryTriggerInteraction.Collide))
            {
                if (hit.distance < nearestDistance && hit.collider.TryGetComponent<GuideHotspot>(out var h) && IsTappable(h, monument))
                {
                    nearest = h;
                    nearestDistance = hit.distance;
                }
            }
            if (nearest != null && nearest.isOccluder)
            {
                blocked = true;
                occluderDistance = nearestDistance;
                return null;
            }
            return nearest;
        }

        // ---- card ---------------------------------------------------------------------------------------

        void OpenCard(GuideHotspot hotspot)
        {
            var part = m_Parsed != null ? m_Parsed.Find(hotspot.partId) : null;
            if (part == null || part.facts == null || part.facts.Length == 0)
            {
                Debug.LogWarning($"GuideController: no content for part '{hotspot.partId}'.", this);
                return;
            }

            if (part != m_Part)
            {
                ClearHighlight(); // switching parts: restore the old one first
                m_Part = part;
                m_Page0 = 0;
                m_Highlighted = hotspot.renderers;
                m_HighlightStart = Time.unscaledTime;
                GuideHighlight.Apply(m_Highlighted, k_PeakTint);
                m_Title.text = part.title;
                SetupChips(part);
                ShowPage();
            }
            m_CardPanel.SetActive(true);
        }

        void ShowPage()
        {
            m_Request++;
            m_Question = -1;
            m_Loading = false;
            var facts = m_Part.facts;
            m_Page0 = Mathf.Clamp(m_Page0, 0, facts.Length - 1);
            m_Body.text = facts[m_Page0];
            m_Page.text = $"{m_Page0 + 1} / {facts.Length}";
            SetEnabled(m_BackButton, m_Page0 > 0);
            SetEnabled(m_NextButton, m_Page0 < facts.Length - 1);
        }

        /// <summary>Interactable plus a dimmed label: the button tint alone is nearly invisible on a translucent button.</summary>
        static void SetEnabled(Button button, bool on)
        {
            button.interactable = on;
            var label = button.GetComponentInChildren<TMPro.TMP_Text>(true);
            if (label != null)
                label.alpha = on ? 1f : 0.3f;
        }

        void OnNext()
        {
            if (m_Part == null)
                return;
            if (m_Question < 0) m_Page0++; // from an answer, Next returns to the fact that was showing
            ShowPage();
        }

        void OnBack()
        {
            if (m_Part == null)
                return;
            if (m_Question < 0) m_Page0--;
            ShowPage();
        }

        // ---- questions ----------------------------------------------------------------------------------

        void SetupChips(GuidePart part)
        {
            if (m_QuestionChips == null)
                return;
            for (var i = 0; i < m_QuestionChips.Length; i++)
            {
                var chip = m_QuestionChips[i];
                if (chip == null) continue;
                var has = part.questions != null && i < part.questions.Length && part.questions[i] != null
                          && !string.IsNullOrEmpty(part.questions[i].q);
                chip.gameObject.SetActive(has);
                var label = chip.GetComponentInChildren<TMP_Text>(true);
                if (has && label != null) label.text = part.questions[i].q;
            }
        }

        void OnQuestion(int i)
        {
            if (m_Part == null || m_Part.questions == null || i < 0 || i >= m_Part.questions.Length || m_Part.questions[i] == null)
                return;
            if (m_Loading && m_Question == i)
                return; // same question already being asked: don't spend another request
            m_Request++;
            m_Loading = false;
            m_Question = i;
            // Both enabled: either one returns to the fact.
            SetEnabled(m_BackButton, true);
            SetEnabled(m_NextButton, true);
            if (Application.isPlaying && GeminiClient.HasKey)
            {
                ShowAnswer(m_Part.questions[i].q, k_TagLoading, k_LoadingBody);
                m_Loading = true;
                RequestAnswer(m_Part, i, m_Request);
            }
            else
                ShowAnswer(m_Part.questions[i].q, k_TagOffline, m_Part.questions[i].answer);
        }

        async void RequestAnswer(GuidePart part, int i, int request)
        {
            string text = null;
            try { text = await GeminiClient.Generate(AnswerPrompt(part, part.questions[i].q), 200, 0.3f); }
            catch (Exception e) { Debug.LogWarning($"GuideController: question request failed: {e.Message}"); }
            if (this == null || request != m_Request || part != m_Part)
                return; // destroyed, or the card moved on meanwhile
            m_Loading = false;
            try
            {
                text = GeminiClient.CleanText(text, m_Body.font, k_AnswerMaxLines, false);
                if (string.IsNullOrEmpty(text)) ShowAnswer(part.questions[i].q, k_TagOffline, part.questions[i].answer);
                else ShowAnswer(part.questions[i].q, k_TagAI, text);
            }
            catch (Exception e) { Debug.LogWarning($"GuideController: showing the answer failed: {e.Message}"); }
        }

        void ShowAnswer(string question, string tag, string answer)
        {
            m_Body.text = AnswerText(question, answer);
            m_Page.text = tag;
        }

        /// <summary>Body text for an answer: the question in gold on its own line, then the answer. Public for the render check.</summary>
        public static string AnswerText(string question, string answer) =>
            $"<color=#FBBF24><b>{question}</b></color>\n{answer}";

        static string AnswerPrompt(GuidePart part, string question)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("You are a friendly guide at the Taj Mahal in Agra, India, talking to a visitor who is looking at a model of it. ")
              .Append($"They are looking at this part: {part.title}. What you have told them so far:\n");
            foreach (var f in part.facts)
                sb.Append("- ").Append(f).Append('\n');
            sb.Append($"Their question: {question}\n")
              .Append("Answer in 2-3 sentences, at most 50 words, plain English, no markdown. ")
              .Append("Stay consistent with the facts above. If unsure, say so briefly rather than guessing.");
            return sb.ToString();
        }

        /// <summary>Hides the card and restores the part's colours. The controls panel returns (still locked).</summary>
        public void CloseCard()
        {
            m_Request++;
            m_Question = -1;
            m_Loading = false;
            ClearHighlight();
            m_Part = null;
            if (m_CardPanel != null)
                m_CardPanel.SetActive(false);
        }

        // ---- highlight ----------------------------------------------------------------------------------

        void UpdateHighlightPulse()
        {
            if (m_Highlighted == null)
                return;
            var e = Time.unscaledTime - m_HighlightStart;
            if (e > k_PulseSeconds)
            {
                // Settled: one write at the steady tint, then nothing until the highlight is cleared.
                GuideHighlight.Apply(m_Highlighted, k_SteadyTint);
                m_HighlightStart = float.PositiveInfinity;
                return;
            }
            if (float.IsInfinity(m_HighlightStart))
                return;
            var pulse = Mathf.Exp(-2.5f * e) * (0.5f + 0.5f * Mathf.Cos(e * 9f));
            GuideHighlight.Apply(m_Highlighted, k_SteadyTint + (k_PeakTint - k_SteadyTint) * pulse);
        }

        void ClearHighlight()
        {
            if (m_Highlighted != null)
                GuideHighlight.Clear(m_Highlighted);
            m_Highlighted = null;
        }
    }
}
