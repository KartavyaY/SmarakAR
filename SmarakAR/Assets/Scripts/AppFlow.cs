using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Samples.ARStarterAssets;
using UnityEngine.XR.Interaction.Toolkit.Transformers;

namespace Smarak.AR
{
    /// <summary>
    /// Top-level screens in the single AR scene: Home (opaque, full screen) and AR (the HUD; its House button, drawn by
    /// <see cref="SmarakHUD"/>, calls <see cref="ShowHome"/>).
    /// Home is drawn by <see cref="HomeScreen"/> (UI Toolkit), which polls <see cref="homeAlpha"/> and
    /// <see cref="homeFact"/>; <see cref="m_Home"/> is the old uGUI Home canvas, now only an opaque backdrop (every planner page is UI
    /// Toolkit since migration Phase 6), and fades with the same alpha.
    /// The AR session keeps running behind Home so going back to AR is instant and ARKit is never
    /// reconfigured; only placement and touch interaction are paused while Home is up:
    /// <list type="bullet">
    /// <item>the HUD root is deactivated (SmarakHUD and GuideController stop, which hides the UI Toolkit HUD screen; an
    /// open guide card is closed first),</item>
    /// <item>the tap-to-place trigger is off and <see cref="MarkerPlacer.placementPaused"/> is set, so the marker
    /// can't place a Taj behind the menu,</item>
    /// <item>a placed monument can't be dragged, pinched or twisted (grab and transformer off).</item>
    /// </list>
    /// Back in AR, SmarakHUD's own Update re-owns the spawn trigger, and the monument's grab/transformer go back
    /// to whatever the HUD's Lock state says.
    /// </summary>
    /// <remarks>
    /// Built and wired by Smarak > Build Demo HUD (HudBuilder + UiToolkitBuilder); references are serialized.
    /// Runs after the default order so SmarakHUD.Start has run before Start here deactivates the HUD.
    /// </remarks>
    [DefaultExecutionOrder(100)]
    public class AppFlow : MonoBehaviour
    {
        public enum AppScreen { Home, AR }

        [SerializeField, Tooltip("uGUI Home canvas: opaque backdrop (removed in migration Phase 7).")]
        CanvasGroup m_Home;
        [SerializeField] GameObject m_Hud;
        [SerializeField] SmarakHUD m_HudScript;
        [SerializeField] GuideController m_Guide;
        [SerializeField] MarkerPlacer m_MarkerPlacer;
        [SerializeField] ARInteractorSpawnTrigger m_SpawnTrigger;

        [SerializeField] TextAsset m_GuideContent;
        [SerializeField, Tooltip("Seconds for the Home screen to fade in or out.")]
        float m_FadeSeconds = 0.25f;

        AppScreen m_Screen = AppScreen.Home;
        float m_Target = 1f; // Home alpha we are fading towards
        bool m_ArPending;    // AR is switched on only once Home has fully faded out
        string[] m_HomeFacts;
        int m_LastFact = -1;

        public AppScreen current => m_Screen;
        /// <summary>Home opacity, 0 (AR) to 1 (Home); fades both ways. Home views show while this is above 0.</summary>
        public float homeAlpha => m_Home.alpha;
        /// <summary>The "Did you know?" fact for this visit to Home (a new one on every EnterHome), or null.</summary>
        public string homeFact { get; private set; }

        void Awake()
        {
            // iOS defaults to 30 fps; ARSession's Match Frame Rate only takes over while the session tracks. Ask for 60
            // so Home and the planner pages (UI Toolkit scrolling) never run at 30.
            Application.targetFrameRate = 60;
            var content = m_GuideContent != null ? GuideContent.Parse(m_GuideContent.text) : null;
            m_HomeFacts = content?.homeFacts ?? System.Array.Empty<string>();
        }

        void Start()
        {
            // The app always opens on Home, instantly (no fade on launch).
            EnterHome();
            m_Home.alpha = 1f;
        }

        public void ShowHome()
        {
            if (m_Screen == AppScreen.Home)
                return;
            EnterHome();
        }

        public void ShowAR()
        {
            if (m_Screen == AppScreen.AR)
                return;
            m_Screen = AppScreen.AR;
            m_Target = 0f;
            m_ArPending = true;
            // Home keeps swallowing touches while it fades (no taps reach a half-hidden HUD or the table); a second
            // Explore tap returns above. AR itself comes on in FinishAR, after the fade.
            m_Home.interactable = false;
        }

        /// <summary>
        /// Home has faded out: unpause placement and bring the HUD back. Waiting for the fade (not just a frame) also
        /// means the Explore tap's release is long gone, so the spawn trigger, which SmarakHUD re-enables as soon as the
        /// HUD comes back (OnEnable -> Bind -> Refresh) when nothing is placed, can't turn that tap into a Taj at the bottom of the screen.
        /// </summary>
        void FinishAR()
        {
            m_ArPending = false;
            m_Home.blocksRaycasts = false;
            m_Home.gameObject.SetActive(false);
            if (m_MarkerPlacer != null)
                m_MarkerPlacer.placementPaused = false;
            m_Hud.SetActive(true);
            SetMonumentMovable(m_HudScript == null || !m_HudScript.locked);
        }

        void EnterHome()
        {
            m_Screen = AppScreen.Home;
            m_Target = 1f;
            m_ArPending = false; // ShowHome during the fade-out: AR never came on
            m_Home.gameObject.SetActive(true);
            m_Home.blocksRaycasts = true;
            m_Home.interactable = true;
            ShowNextFact();

            if (m_MarkerPlacer != null)
                m_MarkerPlacer.placementPaused = true;
            if (m_SpawnTrigger != null)
                m_SpawnTrigger.enabled = false;
            SetMonumentMovable(false);
            // Close the card before the HUD goes away, so its highlight and state are cleared cleanly.
            if (m_Guide != null && m_Guide.cardOpen)
                m_Guide.CloseCard();
            m_Hud.SetActive(false);
        }

        /// <summary>"Did you know?": a random home fact, never the same one twice in a row.</summary>
        void ShowNextFact()
        {
            if (m_HomeFacts == null || m_HomeFacts.Length == 0)
                return;
            var i = Random.Range(0, m_HomeFacts.Length);
            if (m_HomeFacts.Length > 1 && i == m_LastFact)
                i = (i + 1 + Random.Range(0, m_HomeFacts.Length - 1)) % m_HomeFacts.Length;
            m_LastFact = i;
            homeFact = m_HomeFacts[i];
        }

        void Update()
        {
            if (m_Home.alpha != m_Target)
            {
                var step = m_FadeSeconds > 0f ? Time.unscaledDeltaTime / m_FadeSeconds : 1f;
                m_Home.alpha = Mathf.MoveTowards(m_Home.alpha, m_Target, step);
            }
            if (m_ArPending && m_Home.alpha <= 0f)
                FinishAR();
        }

        static void SetMonumentMovable(bool movable)
        {
            var monument = FindAnyObjectByType<MonumentLayers>();
            if (monument == null)
                return;
            if (monument.TryGetComponent<XRGrabInteractable>(out var grab))
                grab.enabled = movable;
            if (monument.TryGetComponent<ARTransformer>(out var transformer))
                transformer.enabled = movable;
        }
    }
}
