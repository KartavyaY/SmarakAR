using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Smarak.AR
{
    /// <summary>
    /// Time-of-day lighting presets for the HUD's "Time of day" chips: Live (ARKit light estimation, the default),
    /// Dawn, Noon, Sunset and Moonlight. A preset sets the sun's direction, colour and intensity, the Trilight
    /// ambient, and a translucent screen tint that pushes the camera feed towards that time of day; changes blend
    /// over <see cref="k_BlendSeconds"/>.
    /// </summary>
    /// <remarks>
    /// Ownership: once Live has settled, <see cref="LightEstimator"/> owns intensity, colour temperature and the ambient
    /// probe. Leaving Live, this component snapshots what the estimator had on screen, disables it and blends from
    /// there; returning to Live, it blends to the authored look with the estimator still off and only enables it when
    /// the blend ends (the estimator restarts from the authored look and eases to the room). So nothing pops.
    /// Never touches shadowStrength or the shadow type: the HUD's Shadows slider owns those.
    /// Lives on the Directional Light, next to LightEstimator. Added and wired by Smarak > Build Demo HUD (HudBuilder).
    /// The tint is an image on its own camera-space canvas 15 m out, behind anything placed, so it tints only the
    /// camera feed; the Taj keeps its preset lighting. UI blends in linear space, so alphas are tuned for that.
    /// </remarks>
    [RequireComponent(typeof(Light))]
    public class TimeOfDay : MonoBehaviour
    {
        public enum Preset { Live, Dawn, Noon, Sunset, Moon }

        struct Look
        {
            public Vector2 sun;          // elevation, yaw (degrees)
            public Color colour;         // sun colour (gamma)
            public float intensity;      // x authored intensity
            public Color sky, equator, ground;
            public Color tint;           // screen tint, alpha = strength
        }

        const float k_BlendSeconds = 1.2f;

        [SerializeField] LightEstimator m_Estimator;
        [SerializeField, Tooltip("One per Preset, in enum order.")] Button[] m_Chips;
        [SerializeField, Tooltip("Sky tint image on the far camera-space canvas (behind the Taj), raycast target off.")] Image m_Tint;

        [Header("Chip colours (match the HUD)")]
        [SerializeField] Color m_ChipOn = new Color(0.93f, 0.80f, 0.55f);
        [SerializeField] Color m_ChipOff = new Color(1f, 1f, 1f, 0.16f);
        [SerializeField] Color m_TextOn = new Color(0.16f, 0.12f, 0.06f);
        [SerializeField] Color m_TextOff = Color.white;

        Light m_Light;
        float m_BaseIntensity;
        Color m_BaseColor;
        bool m_BaseUseKelvin;
        float m_BaseKelvin;
        Look m_Authored;
        Look m_From, m_To;
        float m_T = 1f;
        Preset m_Preset = Preset.Live;
        UnityEngine.Events.UnityAction[] m_Handlers;

        public Preset preset => m_Preset;

        void Awake()
        {
            m_Light = GetComponent<Light>();
            var e = m_Light.transform.eulerAngles;
            m_Authored = new Look
            {
                sun = new Vector2(e.x, e.y),
                colour = m_Light.color, // the scene light is authored without colour temperature (LightingBuilder)
                intensity = 1f,
                sky = RenderSettings.ambientSkyColor,
                equator = RenderSettings.ambientEquatorColor,
                ground = RenderSettings.ambientGroundColor,
                tint = Color.clear,
            };
            m_BaseIntensity = m_Light.intensity;
            m_BaseColor = m_Light.color;
            m_BaseUseKelvin = m_Light.useColorTemperature;
            m_BaseKelvin = m_Light.colorTemperature;
            m_From = m_To = m_Authored;
        }

        void OnEnable()
        {
            m_Handlers = new UnityEngine.Events.UnityAction[m_Chips.Length];
            for (var i = 0; i < m_Chips.Length; i++)
            {
                var p = (Preset)i;
                m_Handlers[i] = () => Select(p);
                m_Chips[i].onClick.AddListener(m_Handlers[i]);
            }
            UpdateChips();
            ApplyTint(m_To.tint);
        }

        void OnDisable()
        {
            for (var i = 0; i < m_Chips.Length; i++)
                if (m_Chips[i] != null)
                    m_Chips[i].onClick.RemoveListener(m_Handlers[i]);
        }

        public void Select(Preset p)
        {
            if (p == m_Preset)
                return;
            m_From = Current(); // as on screen now, even mid-blend
            if (m_Estimator != null && m_Estimator.enabled)
            {
                // Settled Live: start from what the estimator has on screen (its intensity and ambient scale; its
                // colour temperature stays within 4500-7500 K, close to the authored white), then take over.
                m_From.colour = m_Authored.colour;
                m_From.intensity = m_BaseIntensity > 0f ? m_Light.intensity / m_BaseIntensity : 1f;
                var a = m_Estimator.ambientScale;
                m_From.sky = m_Authored.sky * a; m_From.equator = m_Authored.equator * a; m_From.ground = m_Authored.ground * a;
                m_Estimator.enabled = false; // its OnDisable restores the authored look; Update overwrites it this frame
            }
            m_Preset = p;
            m_To = LookFor(p);
            m_T = 0f;
            m_Light.useColorTemperature = false; // preset colours carry their own warmth
            UpdateChips();
            Apply(); // no one-frame flash of the estimator's restored values
        }

        void Update()
        {
            if (m_T >= 1f)
                return;
            m_T = Mathf.Min(1f, m_T + Time.unscaledDeltaTime / k_BlendSeconds);
            Apply();
            if (m_T >= 1f && m_Preset == Preset.Live)
            {
                // Back at the authored look: hand over to the estimator, which restarts from it and eases to the room.
                m_Light.color = m_BaseColor;
                m_Light.colorTemperature = m_BaseKelvin;
                m_Light.useColorTemperature = m_BaseUseKelvin;
                m_Light.intensity = m_BaseIntensity;
                if (m_Estimator != null)
                    m_Estimator.enabled = true;
            }
        }

        void Apply()
        {
            var k = Mathf.SmoothStep(0f, 1f, m_T);
            var look = Blend(m_From, m_To, k);
            m_Light.transform.rotation = Quaternion.Slerp(Rot(m_From.sun), Rot(m_To.sun), k);
            ApplyTint(look.tint);
            m_Light.color = look.colour;
            m_Light.intensity = m_BaseIntensity * look.intensity;
            RenderSettings.ambientProbe = LightEstimator.TrilightProbe(look.sky, look.equator, look.ground);
        }

        /// <summary>What is on screen right now, so a new blend starts where the last one is (even mid-blend).</summary>
        Look Current()
        {
            var look = Blend(m_From, m_To, Mathf.SmoothStep(0f, 1f, m_T));
            var e = m_Light.transform.eulerAngles;
            look.sun = new Vector2(e.x, e.y);
            return look;
        }

        static Quaternion Rot(Vector2 sun) => Quaternion.Euler(sun.x, sun.y, 0f);

        static Look Blend(Look a, Look b, float k) => new Look
        {
            sun = b.sun, // rotation is slerped separately
            colour = Color.Lerp(a.colour, b.colour, k),
            intensity = Mathf.Lerp(a.intensity, b.intensity, k),
            sky = Color.Lerp(a.sky, b.sky, k),
            equator = Color.Lerp(a.equator, b.equator, k),
            ground = Color.Lerp(a.ground, b.ground, k),
            tint = Color.Lerp(a.tint, b.tint, k),
        };

        void ApplyTint(Color c)
        {
            if (m_Tint == null)
                return;
            m_Tint.color = c;
            m_Tint.enabled = c.a > 0.001f;
        }

        void UpdateChips()
        {
            for (var i = 0; i < m_Chips.Length; i++)
            {
                if (m_Chips[i] == null)
                    continue;
                var on = i == (int)m_Preset;
                m_Chips[i].image.color = on ? m_ChipOn : m_ChipOff;
                var label = m_Chips[i].GetComponentInChildren<TMP_Text>(true);
                if (label != null)
                    label.color = on ? m_TextOn : m_TextOff;
            }
        }

        /// <summary>
        /// The presets. Sun yaw is relative to the scene, not real compass directions (the Taj's facing comes from
        /// the marker); low suns are placed to rake across the front at the default viewing angle.
        /// </summary>
        Look LookFor(Preset p) => PresetLook(p, out var look) ? look : m_Authored;

        /// <summary>A preset's values, for the editor render check. False for Live (that is the estimator's look).</summary>
        public static bool GetPreset(Preset p, out Vector2 sun, out Color colour, out float intensity,
                                     out Color sky, out Color equator, out Color ground, out Color tint)
        {
            var ok = PresetLook(p, out var l);
            sun = l.sun; colour = l.colour; intensity = l.intensity;
            sky = l.sky; equator = l.equator; ground = l.ground; tint = l.tint;
            return ok;
        }

        static bool PresetLook(Preset p, out Look look)
        {
            look = default;
            switch (p)
            {
                case Preset.Dawn:
                    look = new Look
                    {
                        sun = new Vector2(12f, 100f), colour = new Color(1f, 0.74f, 0.62f), intensity = 0.85f,
                        sky = new Color(0.56f, 0.50f, 0.62f), equator = new Color(0.58f, 0.46f, 0.44f), ground = new Color(0.30f, 0.25f, 0.24f),
                        tint = new Color(0.95f, 0.55f, 0.55f, 0.20f),
                    };
                    return true;
                case Preset.Noon:
                    look = new Look
                    {
                        sun = new Vector2(78f, 30f), colour = new Color(1f, 0.99f, 0.96f), intensity = 1.2f,
                        sky = new Color(0.70f, 0.72f, 0.75f), equator = new Color(0.60f, 0.59f, 0.56f), ground = new Color(0.42f, 0.40f, 0.36f),
                        tint = new Color(1f, 1f, 0.95f, 0.06f),
                    };
                    return true;
                case Preset.Sunset:
                    look = new Look
                    {
                        sun = new Vector2(8f, 250f), colour = new Color(1f, 0.66f, 0.40f), intensity = 0.95f,
                        sky = new Color(0.50f, 0.40f, 0.44f), equator = new Color(0.60f, 0.42f, 0.30f), ground = new Color(0.30f, 0.21f, 0.15f),
                        tint = new Color(1f, 0.50f, 0.15f, 0.26f),
                    };
                    return true;
                case Preset.Moon:
                    look = new Look
                    {
                        sun = new Vector2(40f, 200f), colour = new Color(0.80f, 0.87f, 1f), intensity = 1.25f,
                        sky = new Color(0.46f, 0.52f, 0.68f), equator = new Color(0.36f, 0.40f, 0.52f), ground = new Color(0.16f, 0.18f, 0.24f),
                        tint = new Color(0.02f, 0.04f, 0.16f, 0.78f),
                    };
                    return true;
                default:
                    return false;
            }
        }
    }
}
