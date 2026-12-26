// Scripts/UI/Shell/PauseBoard.cs
// The wooden board that Esc puts over the game. Raises nothing itself: DesktopShell
// passes its buttons on as events and PauseMenu does the work.
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class PauseBoard : MonoBehaviour
    {
        public CanvasGroup group;          // shade + board
        public RectTransform board;
        public Text titleText;
        public Button resumeButton;
        public Button saveButton;
        public Button laptopButton;
        public Button settingsButton;
        public Button saveAndQuitButton;
        public Button quitButton;
        public Text quitLabel;
        public Text statusText;

        private const string QuitIdle = "Quit without saving";
        private bool quitArmed;
        private Coroutine anim, disarm;

        public void SetStatus(string message) => statusText.text = message ?? "";

        public void Show(string title)
        {
            titleText.text = title;
            Disarm();
            gameObject.SetActive(true);
            if (anim != null) StopCoroutine(anim);
            anim = StartCoroutine(CoShow());
        }

        public void Hide()
        {
            Disarm();
            anim = null;
            gameObject.SetActive(false);
        }

        /// <summary>
        /// True on the second click within 3 s. Quitting without saving can't be
        /// undone and sits right under the other buttons.
        /// </summary>
        public bool ConfirmQuit()
        {
            if (quitArmed) return true;
            quitArmed = true;
            quitLabel.text = "Click again to lose unsaved progress";
            disarm = StartCoroutine(CoDisarm());
            return false;
        }

        private IEnumerator CoDisarm()
        {
            yield return ShellAnim.Wait(3f);
            disarm = null;
            Disarm();
        }

        private void Disarm()
        {
            if (disarm != null) StopCoroutine(disarm);
            disarm = null;
            quitArmed = false;
            quitLabel.text = QuitIdle;
        }

        private IEnumerator CoShow()
        {
            yield return ShellAnim.Tween(0.28f, k =>
            {
                group.alpha = Mathf.Clamp01(k * 2f);
                float s = Mathf.LerpUnclamped(0.82f, 1f, k);
                board.localScale = new Vector3(s, s, 1f);
            }, ShellAnim.EaseOutBack);
            anim = null;
        }
    }
}
