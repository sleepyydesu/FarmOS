// Scripts/UI/Shell/ContinueWidget.cs
// The big green button on the main menu: carries on with the last-played world,
// or starts the first one on a fresh install.
using System;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class ContinueWidget : MonoBehaviour
    {
        public Button button;
        public Text titleText;
        public Text detailText;

        private Action onClick;

        private void Awake() => button.onClick.AddListener(() => onClick?.Invoke());

        public void Bind(SaveHeader recent, Action resume, Action newWorld)
        {
            bool has = recent != null;
            onClick = has ? resume : newWorld;
            titleText.text = has ? "Continue" : "New farm";
            detailText.text = has ? $"{recent.worldName}, {recent.PlayTimeShort} played" : "Start your first world";
        }
    }
}
