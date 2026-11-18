using UnityEngine;

namespace Smarak.AR
{
    /// <summary>
    /// Tints renderers toward a warm gold with a MaterialPropertyBlock (never touches the shared materials).
    /// Works per material slot, so multi-material meshes keep each slot's own colour as the starting point.
    /// </summary>
    public static class GuideHighlight
    {
        static readonly int k_BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly Color k_Gold = new Color(1.0f, 0.78f, 0.30f);
        static readonly MaterialPropertyBlock s_Block = new MaterialPropertyBlock();

        /// <summary>Tints every slot of every renderer: base colour lerped toward gold by <paramref name="amount"/> (0..1).</summary>
        public static void Apply(Renderer[] renderers, float amount)
        {
            if (renderers == null)
                return;
            amount = Mathf.Clamp01(amount);
            foreach (var r in renderers)
            {
                if (r == null)
                    continue;
                var mats = r.sharedMaterials;
                for (var i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null || !m.HasProperty(k_BaseColorId))
                        continue;
                    r.GetPropertyBlock(s_Block, i);
                    s_Block.SetColor(k_BaseColorId, Color.Lerp(m.GetColor(k_BaseColorId), k_Gold, amount));
                    r.SetPropertyBlock(s_Block, i);
                }
            }
        }

        /// <summary>Clears the property block of every slot (tolerates renderers that were destroyed).</summary>
        public static void Clear(Renderer[] renderers)
        {
            if (renderers == null)
                return;
            foreach (var r in renderers)
            {
                if (r == null)
                    continue;
                var count = r.sharedMaterials.Length;
                for (var i = 0; i < count; i++)
                    r.SetPropertyBlock(null, i);
            }
        }
    }
}
