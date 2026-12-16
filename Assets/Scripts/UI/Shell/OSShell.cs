// Scripts/UI/Shell/OSShell.cs
// The one OS shell for the whole game: boot screen, login, desktop, windows.
//
// It's a PREFAB (Assets/Resources/UI/OSShell.prefab, made by
// FarmOS ▸ UI ▸ Build OS Shell, edited in prefab mode) created once and kept
// alive across scene loads, so the main menu, the in-game desktop (Esc) and
// the laptop apps are all the same UI. MainMenu drives it as the menu;
// PauseMenu drives it as the in-game desktop.
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

namespace FarmOS.Shell
{
    public class OSShell : MonoBehaviour
    {
        public const string PrefabPath = "UI/OSShell";   // under a Resources folder

        public static OSShell Instance { get; private set; }

        public BootScreen boot;
        public DesktopShell desktop;

        [Header("Sprites used by runtime-built pieces")]
        public Sprite noBatteryIcon;

        /// <summary>The shell, created hidden on first use and kept for the rest of the run.</summary>
        public static OSShell Ensure()
        {
            if (Instance != null) return Instance;

            var prefab = Resources.Load<GameObject>(PrefabPath);
            if (prefab == null)
            {
                Debug.LogError($"[OSShell] Missing Resources/{PrefabPath}.prefab. Run FarmOS ▸ UI ▸ Build OS Shell.");
                return null;
            }

            EnsureEventSystem();
            GameObject go = Instantiate(prefab);
            go.name = "OSShell";
            DontDestroyOnLoad(go);

            Instance = go.GetComponent<OSShell>();
            Instance.boot.gameObject.SetActive(false);
            Instance.desktop.HideInstant();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private static void EnsureEventSystem()
        {
            if (FindFirstObjectByType<EventSystem>() != null) return;
            var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            DontDestroyOnLoad(es);
        }
    }
}
