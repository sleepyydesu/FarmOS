// Scripts/UI/StatChip.cs
//
// One read-out: a picture, a short value and sometimes a second picture. Lives on
// Resources/UI/StatChip.prefab; StatChips makes and places them.
using UnityEngine;
using UnityEngine.UI;

public enum Tone { Plain, Good, Warn, Bad }

public class StatChip : MonoBehaviour
{
    public Image back;
    public Image icon;
    public Text label;
    public Image icon2;
    public HoverTip tip;

    [Header("Sizes")]
    public float height = 40f;
    public float iconSize = 30f;
    public float pad = 9f;
    public float gap = 7f;

    [Header("Text colours")]
    public Color plain = new(0.29f, 0.165f, 0.08f);
    public Color good = new(0.18f, 0.42f, 0.08f);
    public Color warn = new(0.56f, 0.29f, 0f);
    public Color bad = new(0.66f, 0.165f, 0.09f);

    public float Width { get; private set; }

    public void Set(Sprite picture, string text, string hover, Tone tone, Sprite second)
    {
        text ??= "";
        if (label.text != text) label.text = text;
        label.color = tone switch { Tone.Good => good, Tone.Warn => warn, Tone.Bad => bad, _ => plain };
        tip.text = hover;

        float x = pad;
        Put(icon, picture, ref x);
        if (text.Length > 0)
        {
            if (x > pad) x += gap;
            float w = Mathf.Ceil(label.preferredWidth);
            label.rectTransform.anchoredPosition = new Vector2(x, 0f);
            label.rectTransform.sizeDelta = new Vector2(w, height);
            x += w;
        }
        if (second != null && x > pad) x += gap;
        Put(icon2, second, ref x);
        Width = x + pad + (text.Length > 0 && second == null ? 3f : 0f);
        ((RectTransform)transform).sizeDelta = new Vector2(Width, height);
    }

    private void Put(Image image, Sprite sprite, ref float x)
    {
        image.enabled = sprite != null;
        if (sprite == null) return;
        image.sprite = sprite;
        image.rectTransform.anchoredPosition = new Vector2(x, 0f);
        image.rectTransform.sizeDelta = new Vector2(iconSize, iconSize);
        x += iconSize;
    }

    /// <summary>Puts a picture and a button's centred label side by side in the middle.</summary>
    public static void Centre(Image picture, Text text, Sprite sprite, float space = 8f)
    {
        picture.enabled = sprite != null;
        picture.sprite = sprite;
        float w = sprite != null ? picture.rectTransform.sizeDelta.x + space : 0f;
        float lift = text.rectTransform.offsetMin.y;
        text.rectTransform.offsetMin = new Vector2(w, lift);
        text.rectTransform.offsetMax = new Vector2(0f, text.rectTransform.offsetMax.y);
        picture.rectTransform.anchoredPosition = new Vector2(-(text.preferredWidth + space) * 0.5f, lift * 0.5f);
    }
}
