using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;

namespace Smarak.AR
{
    /// <summary>
    /// On-screen performance readout for untethered device tests (no Xcode console): frame time
    /// (average and worst over the last second), thermal state, GC count, image tracking state,
    /// plane count and the AR reconfigure counters. Holding three fingers down for 0.4 s shows or hides it.
    /// </summary>
    /// <remarks>
    /// Created from code at startup, so no scene or builder change is needed. The text is rebuilt
    /// once a second; OnGUI only draws the cached string. Off by default (<see cref="s_Enabled"/>);
    /// turn it on for a device perf test.
    /// </remarks>
    public class PerfOverlay : MonoBehaviour
    {
        // Off for the demo. Set true for a device perf test (static readonly, not const, so turning it
        // off does not leave the rest of Create() as unreachable code).
        static readonly bool s_Enabled = true; // ON for the 19 Nov route-scroll test: turn OFF before the demo build
        const float k_Window = 1f;
        const float k_HoldSeconds = 0.4f;

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int Smarak_ThermalState();
#else
        static int Smarak_ThermalState() => -1;
#endif

        static readonly string[] k_Thermal = { "Nominal", "Fair", "SERIOUS", "CRITICAL" };

        bool m_Visible = true;
        float m_ThreeSince = -1f;
        bool m_Toggled;
        float m_StartTime;
        float m_WindowStart;
        int m_Frames;
        float m_SumDt;
        float m_MaxDt;
        int m_GcAtWindowStart;
        int m_WorstThermal;
        string m_Text = "perf: warming up";
        GUIStyle m_Style;
        Texture2D m_Bg;

        ARTrackedImageManager m_Images;
        ARPlaneManager m_Planes;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (!s_Enabled || !Application.isPlaying || Application.isBatchMode)
                return;
            var go = new GameObject("Smarak PerfOverlay");
            DontDestroyOnLoad(go);
            go.AddComponent<PerfOverlay>();
        }

        void Start()
        {
            m_StartTime = m_WindowStart = Time.realtimeSinceStartup;
            m_GcAtWindowStart = System.GC.CollectionCount(0);
            m_Images = FindAnyObjectByType<ARTrackedImageManager>(FindObjectsInactive.Include);
            m_Planes = FindAnyObjectByType<ARPlaneManager>(FindObjectsInactive.Include);
        }

        void Update()
        {
            // Three-finger hold toggles once per hold (a hold, not a tap, so other touch handlers don't fire).
            if (CountTouches() >= 3)
            {
                if (m_ThreeSince < 0f)
                    m_ThreeSince = Time.unscaledTime;
                if (!m_Toggled && Time.unscaledTime - m_ThreeSince >= k_HoldSeconds)
                {
                    m_Visible = !m_Visible;
                    m_Toggled = true;
                }
            }
            else
            {
                m_ThreeSince = -1f;
                m_Toggled = false;
            }

            var dt = Time.unscaledDeltaTime;
            m_Frames++;
            m_SumDt += dt;
            if (dt > m_MaxDt)
                m_MaxDt = dt;

            var now = Time.realtimeSinceStartup;
            if (now - m_WindowStart < k_Window)
                return;

            var thermal = Smarak_ThermalState();
            if (thermal > m_WorstThermal)
                m_WorstThermal = thermal;
            var gc = System.GC.CollectionCount(0);
            var elapsed = now - m_StartTime;
            if (m_Images == null)
                m_Images = FindAnyObjectByType<ARTrackedImageManager>(FindObjectsInactive.Include);
            if (m_Planes == null)
                m_Planes = FindAnyObjectByType<ARPlaneManager>(FindObjectsInactive.Include);

            var img = m_Images == null ? "none"
                : !m_Images.enabled ? "OFF"
                : $"on live:{m_Images.currentMaxNumberOfMovingImages}";
            var planes = m_Planes == null ? 0 : m_Planes.trackables.count;

            m_Text =
                $"{(int)(elapsed / 60f):00}:{(int)(elapsed % 60f):00}  " +
                $"{m_Frames / m_SumDt:0} fps (target {Application.targetFrameRate})  avg {m_SumDt / m_Frames * 1000f:0.0} ms  worst {m_MaxDt * 1000f:0} ms\n" +
                $"heat {ThermalName(thermal)} (worst {ThermalName(m_WorstThermal)})  gc +{gc - m_GcAtWindowStart}\n" +
                $"trk {ARSession.state}/{ARSession.notTrackingReason}\n" +
                $"img {img}  planes {planes}  re-apply img {MarkerPlacer.liveTrackingReapplyCount}  " +
                $"light {LightEstimator.reassertCount} (saw {LightEstimator.lastSeenRequest})";

            m_WindowStart = now;
            m_Frames = 0;
            m_SumDt = 0f;
            m_MaxDt = 0f;
            m_GcAtWindowStart = gc;
        }

        static string ThermalName(int state) =>
            state >= 0 && state < k_Thermal.Length ? k_Thermal[state] : "n/a";

        static int CountTouches()
        {
            var screen = Touchscreen.current;
            if (screen == null)
                return 0;
            var n = 0;
            foreach (var t in screen.touches)
            {
                if (t.press.isPressed)
                    n++;
            }
            return n;
        }

        void OnGUI()
        {
            if (!m_Visible)
                return;
            if (m_Style == null)
            {
                m_Bg = new Texture2D(1, 1);
                m_Bg.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.55f));
                m_Bg.Apply();
                m_Style = new GUIStyle(GUI.skin.label)
                {
                    fontSize = Mathf.RoundToInt(Screen.height * 0.014f),
                    wordWrap = false,
                    padding = new RectOffset(8, 8, 6, 6),
                };
                m_Style.normal.textColor = Color.white;
                m_Style.normal.background = m_Bg;
            }

            // Left edge, a little below the middle: clear of the banner (top) and the controls (bottom).
            var area = Screen.safeArea;
            var width = area.width * 0.96f; // long lines clip at the right edge;
            var height = m_Style.fontSize * 5.8f;
            var y = Screen.height - (area.yMin + area.height * 0.42f);
            GUI.Label(new Rect(area.xMin + area.width * 0.02f, y, width, height), m_Text, m_Style);
        }

        void OnDestroy()
        {
            if (m_Bg != null)
                Destroy(m_Bg);
        }
    }
}
