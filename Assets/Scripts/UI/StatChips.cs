// Scripts/UI/StatChips.cs
//
// A row of StatChips that wraps when it runs out of width. Call Begin, Add for each
// read-out, then End; doing that again just updates the ones already there.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class StatChips : MonoBehaviour
{
    public StatChip chipPrefab;
    public float maxWidth = 800f;
    public float gap = 8f;
    [Tooltip("Size of the chips, 1 = as in the prefab.")]
    public float scale = 1f;
    public bool centred;
    [Tooltip("Optional: gets the height of the rows, for boards that grow to fit.")]
    public LayoutElement grows;

    private readonly List<StatChip> chips = new();
    private int used;

    public void Begin() => used = 0;

    public void Add(Stat icon, string text, string hover, Tone tone = Tone.Plain, Sprite second = null) =>
        Add(StatIcons.Of(icon), text, hover, tone, second);

    public void Add(Sprite icon, string text, string hover, Tone tone = Tone.Plain, Sprite second = null)
    {
        if (used == chips.Count) chips.Add(Instantiate(chipPrefab, transform, false));
        StatChip chip = chips[used++];
        if (!chip.gameObject.activeSelf) chip.gameObject.SetActive(true);
        chip.Set(icon, text, hover, tone, second);
    }

    public void End()
    {
        for (int i = used; i < chips.Count; i++)
            if (chips[i].gameObject.activeSelf) chips[i].gameObject.SetActive(false);

        float y = 0f, line = chipPrefab.height * scale;
        for (int first = 0; first < used;)
        {
            int next = first;
            float width = 0f;
            while (next < used)
            {
                float w = chips[next].Width * scale + (next > first ? gap : 0f);
                if (next > first && width + w > maxWidth) break;
                width += w;
                next++;
            }
            float x = centred ? (maxWidth - width) * 0.5f : 0f;
            for (; first < next; first++)
            {
                var r = (RectTransform)chips[first].transform;
                r.localScale = new Vector3(scale, scale, 1f);
                r.anchoredPosition = new Vector2(x, -y);
                x += chips[first].Width * scale + gap;
            }
            y += line + gap;
        }

        if (grows == null) return;
        float h = Mathf.Max(0f, y - gap);
        if (!Mathf.Approximately(grows.preferredHeight, h)) grows.minHeight = grows.preferredHeight = h;
    }
}
