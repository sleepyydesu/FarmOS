// Scripts/Python/LaptopUI.cs
// Bridge between the player input layer and the FarmOS desktop.
// InputManager reads LaptopUI.IsOpen to gate gameplay input while the
// laptop is up; FarmOS.OS.FarmDesktop keeps it in sync.
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class LaptopUI : MonoBehaviour
{
    /// <summary>True while the FarmOS laptop is on screen.</summary>
    public static bool IsOpen = false;

    /// <summary>True while any UI text field has keyboard focus (so Tab types instead of toggling).</summary>
    public static bool IsTypingField
    {
        get
        {
            var es = EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return false;
            var field = es.currentSelectedGameObject.GetComponent<InputField>();
            return field != null && field.isFocused;
        }
    }
}
