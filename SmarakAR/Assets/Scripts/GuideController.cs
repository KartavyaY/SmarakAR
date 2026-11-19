using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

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
    /// View (UI Toolkit migration Phase 3): the card is "hud-card" in Screens/Hud.uxml, inside the HUD screen of the
    /// "Smarak UI" UIDocument. All card state lives in fields; <see cref="Render"/> pushes it into the elements, which
    /// are looked up by name once the document's tree exists (retried from Update) and released on disable.
    /// </remarks>
    public class GuideController : MonoBehaviour
    {
        [SerializeField] TextAsset m_Content;
        [SerializeField, Tooltip("The \"Smarak UI\" UIDocument (Root.uxml); the card is in its HUD screen.")]
        UIDocument m_Ui;

        // Element names in Hud.uxml (checked by UiToolkitBuilder).
        public const string k_Card = "hud-card", k_Title = "hud-card-title", k_Close = "hud-card-close",
            k_CloseIcon = "hud-card-close-icon", k_Question = "hud-card-question", k_Body = "hud-card-body",
            k_Chips = "hud-card-chips", k_Back = "hud-card-back", k_BackIcon = "hud-card-back-icon",
            k_Tag = "hud-card-tag", k_Next = "hud-card-next", k_NextIcon = "hud-card-next-icon",
            k_TagAIClass = "hud-card__tag--ai";
        /// <summary>Question chip i (0 or 1) and its label.</summary>
        public static string ChipName(int i) => $"hud-card-q{i}";
        public static string ChipLabelName(int i) => $"hud-card-q{i}-label";
        public const int k_ChipCount = 2;

        /// <summary>Every element <see cref="Bind"/> needs, for the builder's check.</summary>
        public static readonly string[] k_Required = { k_Card, k_Title, k_Close, k_CloseIcon, k_Question, k_Body, k_Chips,
            k_Back, k_BackIcon, k_Tag, k_Next, k_NextIcon, ChipName(0), ChipLabelName(0), ChipName(1), ChipLabelName(1) };

        /// <summary>Page label while an answer shows. Public so the editor render check uses the same strings.</summary>
        public const string k_TagAI = "Guide AI", k_TagOffline = "Offline", k_TagLoading = "\u2026";
        public const string k_LoadingBody = "Asking Gemini\u2026";
        const int k_AnswerMaxLines = 4;
        public const int k_MaxAnswerWords = 60; // prompt asks for 50; 60 still fits the 172 pt box (UiRenderCheck)

        const string k_HotspotsName = "Hotspots";
        const float k_MaxTapSeconds = 0.6f;
        const float k_DragPoints = 20f;
        const float k_ToleranceScreenPoints = 25f;
        const float k_PulseSeconds = 2.5f;
        const float k_SteadyTint = 0.40f;
        const float k_PeakTint = 0.90f;

        GuideContent m_Parsed;
        bool m_ParseTried;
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
        bool m_CardOpen;
        string m_AnswerTag, m_AnswerBody; // what shows while m_Question >= 0

        // View (null until Bind succeeds; cleared on disable).
        VisualElement m_Card;
        Label m_Title, m_Question0, m_Body, m_Tag;
        Button m_CloseButton, m_BackButton, m_NextButton;
        readonly Button[] m_Chips = new Button[k_ChipCount];
        readonly Label[] m_ChipLabels = new Label[k_ChipCount];
        System.Action[] m_ChipActions;
        bool m_BindErrorLogged;

        bool m_TapActive;
        bool m_TapOverUI;
        bool m_TapDragged;
        float m_TapStartTime;
        Vector2 m_TapStart;

        /// <summary>True while a guide card is on screen (the HUD hides its controls panel meanwhile).</summary>
        public bool cardOpen => m_CardOpen && bound; // unbound (broken UXML): never hide the sheet for an invisible card

        bool bound => m_Card != null;

        /// <summary>Parsed lazily, so the edit-mode render check (no Awake) can drive the card too.</summary>
        GuideContent content
        {
            get
            {
                if (m_Parsed == null && !m_ParseTried)
                {
                    m_ParseTried = true;
                    m_Parsed = m_Content != null ? GuideContent.Parse(m_Content.text) : null;
                    if (m_Parsed == null)
                        Debug.LogWarning("GuideController: GuideContent.json missing or invalid; the guide is disabled.", this);
                }
                return m_Parsed;
            }
        }

        void OnEnable() => Bind();

        void OnDisable()
        {
            m_TapActive = false;
            // Drop any pending reply and put the fact back, so the card never sits on "Asking Gemini...".
            if (m_Part != null && m_Question >= 0)
                ShowPage();
            m_Request++;
            m_Loading = false;
            // The highlight lives on the monument's renderers: never leave it behind.
            ClearHighlight();
            Unbind();
        }

        /// <summary>Icon glyphs (private-use code points can't live in UXML). Also called by the builder and render check.</summary>
        public static void Populate(VisualElement root)
        {
            root.Q<Label>(k_CloseIcon).text = Icons.Close;
            root.Q<Label>(k_BackIcon).text = Icons.Back;
            root.Q<Label>(k_NextIcon).text = Icons.Forward;
        }

        /// <summary>Finds the card elements, hooks them up and renders the current state. Retried from Update until the tree exists.</summary>
        bool Bind()
        {
            if (bound)
                return true;
            var root = m_Ui != null ? m_Ui.rootVisualElement : null;
            var card = root?.Q(k_Card);
            if (card == null)
            {
                if (m_Ui == null && !m_BindErrorLogged)
                {
                    m_BindErrorLogged = true;
                    Debug.LogError("GuideController: no UIDocument wired (run Smarak > Build Demo HUD); the card can't show.", this);
                }
                return false;
            }
            foreach (var name in k_Required)
                if (root.Q(name) == null)
                {
                    if (!m_BindErrorLogged) { m_BindErrorLogged = true; Debug.LogError($"GuideController: Hud.uxml has no '{name}'", this); }
                    return false; // nothing registered yet, so a retry can't double up handlers
                }

            Populate(root);
            m_Title = root.Q<Label>(k_Title);
            m_Question0 = root.Q<Label>(k_Question);
            m_Body = root.Q<Label>(k_Body);
            m_Tag = root.Q<Label>(k_Tag);
            m_CloseButton = root.Q<Button>(k_Close);
            m_BackButton = root.Q<Button>(k_Back);
            m_NextButton = root.Q<Button>(k_Next);
            m_ChipActions = new System.Action[k_ChipCount];
            for (var i = 0; i < k_ChipCount; i++)
            {
                var index = i;
                m_Chips[i] = root.Q<Button>(ChipName(i));
                m_ChipLabels[i] = root.Q<Label>(ChipLabelName(i));
                m_ChipActions[i] = () => OnQuestion(index);
                m_Chips[i].clicked += m_ChipActions[i];
            }
            m_CloseButton.clicked += CloseCard;
            m_BackButton.clicked += OnBack;
            m_NextButton.clicked += OnNext;
            m_Card = card;
            Render();
            return true;
        }

        void Unbind()
        {
            if (!bound)
                return;
            m_Card.style.display = DisplayStyle.None;
            m_CloseButton.clicked -= CloseCard;
            m_BackButton.clicked -= OnBack;
            m_NextButton.clicked -= OnNext;
            for (var i = 0; i < k_ChipCount; i++)
                m_Chips[i].clicked -= m_ChipActions[i];
            m_Card = null;
        }

        /// <summary>Pushes the card state (open, part, page or answer) into the view. No-op while unbound.</summary>
        void Render()
        {
            if (!bound)
                return;
            var show = m_CardOpen && m_Part != null;
            m_Card.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show)
                return;

            m_Title.text = m_Part.title;
            for (var i = 0; i < k_ChipCount; i++)
            {
                var q = m_Part.questions != null && i < m_Part.questions.Length ? m_Part.questions[i] : null;
                var has = q != null && !string.IsNullOrEmpty(q.q);
                m_Chips[i].style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
                if (has) m_ChipLabels[i].text = q.q;
            }

            var facts = m_Part.facts;
            if (m_Question < 0)
            {
                m_Question0.style.display = DisplayStyle.None;
                m_Body.text = facts[m_Page0];
                m_Tag.text = $"{m_Page0 + 1} / {facts.Length}";
                m_BackButton.SetEnabled(m_Page0 > 0);
                m_NextButton.SetEnabled(m_Page0 < facts.Length - 1);
            }
            else
            {
                // Both enabled: either one returns to the fact.
                m_Question0.style.display = DisplayStyle.Flex;
                m_Question0.text = m_Part.questions[m_Question].q;
                m_Body.text = m_AnswerBody;
                m_Tag.text = m_AnswerTag;
                m_BackButton.SetEnabled(true);
                m_NextButton.SetEnabled(true);
            }
            m_Tag.EnableInClassList(k_TagAIClass, m_Question >= 0 && m_AnswerTag == k_TagAI);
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
            if (!bound)
                Bind();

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

        void OpenCard(GuideHotspot hotspot) => Open(hotspot.partId, hotspot.renderers);

        /// <summary>Opens (or re-shows) the card for a part and tints <paramref name="renderers"/>. The render check calls it.</summary>
        bool Open(string partId, Renderer[] renderers)
        {
            var part = content != null ? content.Find(partId) : null;
            if (part == null || part.facts == null || part.facts.Length == 0)
            {
                Debug.LogWarning($"GuideController: no content for part '{partId}'.", this);
                return false;
            }

            if (part != m_Part)
            {
                ClearHighlight(); // switching parts: restore the old one first
                m_Part = part;
                m_Page0 = 0;
                m_Highlighted = renderers;
                m_HighlightStart = Time.unscaledTime;
                GuideHighlight.Apply(m_Highlighted, k_PeakTint);
                ShowPage();
            }
            m_CardOpen = true;
            Render();
            return true;
        }

        void ShowPage()
        {
            m_Request++;
            m_Question = -1;
            m_Loading = false;
            m_Page0 = Mathf.Clamp(m_Page0, 0, m_Part.facts.Length - 1);
            Render();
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

        void OnQuestion(int i)
        {
            if (m_Part == null || m_Part.questions == null || i < 0 || i >= m_Part.questions.Length || m_Part.questions[i] == null)
                return;
            if (m_Question == i)
                return; // same question already asked or showing: don't spend another request
            m_Request++;
            m_Loading = false;
            m_Question = i;
            if (Application.isPlaying && GeminiClient.HasKey)
            {
                ShowAnswer(k_TagLoading, k_LoadingBody);
                m_Loading = true;
                RequestAnswer(m_Part, i, m_Request);
            }
            else
                ShowAnswer(k_TagOffline, m_Part.questions[i].answer);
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
                // Drop what the body font (Inter + its Material Symbols fallback) can't draw; unbound: keep everything.
                var font = bound ? m_Body.resolvedStyle.unityFontDefinition.fontAsset : null;
                // tryAddCharacter: Inter is a dynamic atlas, so a glyph not drawn yet must be added, not dropped.
                text = CapWords(GeminiClient.CleanText(text, c => font == null || font.HasCharacter(c, true, true), k_AnswerMaxLines, false));
                if (string.IsNullOrEmpty(text)) ShowAnswer(k_TagOffline, part.questions[i].answer);
                else ShowAnswer(k_TagAI, text);
            }
            catch (Exception e) { Debug.LogWarning($"GuideController: showing the answer failed: {e.Message}"); }
        }

        /// <summary>
        /// The text box clips (USS has no multi-line ellipsis), so a reply over <see cref="k_MaxAnswerWords"/> words is cut at its
        /// last full sentence inside the cap, or at the cap with an ellipsis. Public for the render check.
        /// </summary>
        public static string CapWords(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length <= k_MaxAnswerWords)
                return text;
            var cut = string.Join(" ", words, 0, k_MaxAnswerWords);
            var end = cut.LastIndexOfAny(new[] { '.', '!', '?' });
            return end > cut.Length / 2 ? cut.Substring(0, end + 1) : cut.TrimEnd(',', ';', ':') + "\u2026";
        }

        /// <summary>An answer for the current question: the question shows in amber above it, the tag in the nav row.</summary>
        void ShowAnswer(string tag, string answer)
        {
            m_AnswerTag = tag;
            m_AnswerBody = answer;
            Render();
        }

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

        /// <summary>Hides the card and restores the part's colours. The controls sheet returns (still locked).</summary>
        public void CloseCard()
        {
            m_Request++;
            m_Question = -1;
            m_Loading = false;
            ClearHighlight();
            m_Part = null;
            m_CardOpen = false;
            Render();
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
