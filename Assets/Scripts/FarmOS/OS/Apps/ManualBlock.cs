// FarmOS — one piece of a manual page: a heading, a paragraph, a tip, some code or a link.
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.OS.Apps
{
    public class ManualBlock : MonoBehaviour
    {
        public Text text;
        [Tooltip("Links only.")]
        public Button button;
    }
}
