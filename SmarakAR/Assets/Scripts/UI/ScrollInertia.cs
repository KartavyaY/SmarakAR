using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Smarak.AR
{
    /// <summary>
    /// Per-frame flick glide for a vertical UI Toolkit <see cref="ScrollView"/>. The built-in inertia runs on a ~30 ms
    /// scheduler tick, so a flick looks choppy on a 60 fps phone even though the frame rate is fine. This turns the
    /// built-in deceleration off and glides in <see cref="Tick"/>, called every frame by the owner: while a finger is
    /// down it measures how fast the content moves; on release it keeps moving at that speed, slowing like iOS
    /// (velocity x 0.135 per second, the UIScrollView "normal" rate), and stops at either end or when slow.
    /// Dragging itself is still the ScrollView's own (it follows the pointer events).
    /// </summary>
    public sealed class ScrollInertia
    {
        const float k_DecelPerSecond = 0.135f; // iOS normal deceleration (0.998 per ms)
        const float k_MinGlide = 60f;          // pt/s: slower releases just stop
        const float k_StopSpeed = 8f;          // pt/s: glide ends below this
        const float k_StaleRelease = 0.08f;    // s: finger held still this long before lifting = no glide

        readonly ScrollView m_View;
        float m_Velocity;      // pt/s, + = content moving up (offset growing)
        float m_LastOffset;
        float m_SinceMove;     // s since the offset last changed while touching
        bool m_WasTouching;
        bool m_Gliding;

        public ScrollInertia(ScrollView view)
        {
            m_View = view;
            m_View.scrollDecelerationRate = 0f; // no built-in glide (its elastic edge bounce stays)
            m_LastOffset = view.scrollOffset.y;
        }

        public bool gliding => m_Gliding;
        public float velocity => m_Velocity;

        /// <summary>Highest scroll offset: content height minus the viewport (0 when it all fits).</summary>
        public float maxOffset => Mathf.Max(0f, m_View.contentContainer.layout.height - m_View.contentViewport.layout.height);

        /// <summary>A finger on the screen (or the mouse button, in the editor).</summary>
        public static bool PointerDown()
        {
            var touch = Touchscreen.current;
            if (touch != null && touch.primaryTouch.press.isPressed) return true;
            var mouse = Mouse.current;
            return mouse != null && mouse.leftButton.isPressed;
        }

        /// <summary>Stops any glide (e.g. a new route was drawn and the list jumped to the top).</summary>
        public void Stop()
        {
            m_Gliding = false;
            m_Velocity = 0f;
            m_LastOffset = m_View.scrollOffset.y;
        }

        /// <summary>Call once per frame. <paramref name="touching"/>: a finger (or the mouse button) is down.</summary>
        public void Tick(bool touching, float dt)
        {
            if (dt <= 0f)
                return;
            var y = m_View.scrollOffset.y;
            if (touching)
            {
                m_Gliding = false; // a new touch catches the list
                var moved = y - m_LastOffset;
                if (!Mathf.Approximately(moved, 0f))
                {
                    // Smoothed, so one uneven pointer event doesn't decide the flick speed.
                    m_Velocity = Mathf.Lerp(m_Velocity, moved / dt, 0.6f);
                    m_SinceMove = 0f;
                }
                else
                    m_SinceMove += dt;
            }
            else if (m_WasTouching)
            {
                // Released: glide only after a real flick (moving fast, and moving right up to the release).
                m_Gliding = m_SinceMove < k_StaleRelease && Mathf.Abs(m_Velocity) >= k_MinGlide;
                if (!m_Gliding) m_Velocity = 0f;
            }

            if (m_Gliding)
            {
                var max = maxOffset;
                var next = y + m_Velocity * dt;
                m_Velocity *= Mathf.Pow(k_DecelPerSecond, dt);
                if (next <= 0f || next >= max)
                {
                    next = Mathf.Clamp(next, 0f, max);
                    m_Gliding = false;
                    m_Velocity = 0f;
                }
                else if (Mathf.Abs(m_Velocity) < k_StopSpeed)
                {
                    m_Gliding = false;
                    m_Velocity = 0f;
                }
                if (y >= 0f && y <= max) // never fight the elastic bounce-back past an edge
                    m_View.scrollOffset = new Vector2(m_View.scrollOffset.x, next);
                else
                    m_Gliding = false;
            }
            m_LastOffset = m_View.scrollOffset.y;
            m_WasTouching = touching;
        }
    }
}
