// FarmOS — one file or folder in the Code app's list.
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.OS.Apps
{
    public class FileRow : MonoBehaviour
    {
        public Button button;
        public Image background;
        public RectTransform inner;     // pushed right by the folder depth
        public Image arrow, icon;
        public Text label;
        [Space]
        public Sprite openArrow, closedArrow, folderIcon, fileIcon;
        public Color selectedColor = Color.white, plainColor = new Color(1f, 1f, 1f, 0f);
        public float indent = 20f;

        public void Bind(string name, bool folder, bool expanded, int depth, bool selected, bool open)
        {
            background.color = selected ? selectedColor : plainColor;
            inner.offsetMin = new Vector2(depth * indent, 0f);
            arrow.enabled = folder;
            arrow.sprite = expanded ? openArrow : closedArrow;
            icon.sprite = folder ? folderIcon : fileIcon;
            label.text = name;
            label.color = open ? FarmUI.Good : FarmUI.Ink;
        }
    }
}
