// Scripts/UI/HoverTip.cs
//
// Says what a picture means while the mouse is on it. Put it on anything the mouse
// can hit; HoverTipBubble draws the words.
using UnityEngine;
using UnityEngine.EventSystems;

public class HoverTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [TextArea] public string text;

    public static HoverTip Current { get; private set; }

    public void OnPointerEnter(PointerEventData eventData)
    {
        Current = this;
        HoverTipBubble.Wake();
    }

    public void OnPointerExit(PointerEventData eventData) { if (Current == this) Current = null; }

    private void OnDisable() { if (Current == this) Current = null; }
}
