// Scripts/UI/Shell/ShellTooltip.cs
// Shows a label while the pointer is over this object (dock icons).
using UnityEngine;
using UnityEngine.EventSystems;

namespace FarmOS.Shell
{
    public class ShellTooltip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public GameObject tooltip;

        private void OnEnable()  { if (tooltip != null) tooltip.SetActive(false); }
        private void OnDisable() { if (tooltip != null) tooltip.SetActive(false); }

        public void OnPointerEnter(PointerEventData _) { if (tooltip != null) tooltip.SetActive(true); }
        public void OnPointerExit(PointerEventData _)  { if (tooltip != null) tooltip.SetActive(false); }
    }
}
