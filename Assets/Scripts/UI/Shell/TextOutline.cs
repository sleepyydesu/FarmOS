// Scripts/UI/Shell/TextOutline.cs
// The thick dark outline around cartoon text. Unity's own Outline component draws
// four copies, which turns into a cross shape at this thickness; this one draws a
// full ring, plus an optional second ring lower down for a chunky drop edge.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    [RequireComponent(typeof(Text))]
    public class TextOutline : BaseMeshEffect
    {
        public Color color = new Color(0.29f, 0.165f, 0.08f);
        [Min(0f)] public float width = 4f;
        [Tooltip("Extra outline below the text, in px.")]
        [Min(0f)] public float drop = 0f;
        [Range(8, 32)] public int steps = 16;

        private static readonly List<UIVertex> source = new List<UIVertex>();
        private static readonly List<UIVertex> result = new List<UIVertex>();

        public override void ModifyMesh(VertexHelper vh)
        {
            if (!IsActive() || width <= 0f || vh.currentVertCount == 0) return;

            source.Clear();
            result.Clear();
            vh.GetUIVertexStream(source);

            if (drop > 0f) AddRing(-drop);
            AddRing(0f);
            result.AddRange(source);

            vh.Clear();
            vh.AddUIVertexTriangleStream(result);
        }

        private void AddRing(float y)
        {
            for (int s = 0; s < steps; s++)
            {
                float a = s * Mathf.PI * 2f / steps;
                var offset = new Vector3(Mathf.Cos(a) * width, Mathf.Sin(a) * width + y, 0f);
                for (int i = 0; i < source.Count; i++)
                {
                    UIVertex v = source[i];
                    v.position += offset;
                    Color32 c = color;
                    c.a = (byte)(c.a * v.color.a / 255);
                    v.color = c;
                    result.Add(v);
                }
            }
        }
    }
}
