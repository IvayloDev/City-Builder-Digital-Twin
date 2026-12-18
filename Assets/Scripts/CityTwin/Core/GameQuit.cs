using System;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CityTwin.Core
{
    /// <summary>
    /// Quitting that always ends the process. Alt+F4 only closes the focused window: on the projector display that
    /// window can't close the game, which kept running in the background and locked the build folder. Here Alt+F4 is
    /// caught in any of the game's windows, and once a quit starts a watchdog ends the process if shutdown hangs
    /// (NDI senders, OSC sockets, extra displays).
    /// </summary>
    public sealed class GameQuit : MonoBehaviour
    {
        private const int WatchdogMilliseconds = 1500;
        private static int _watchdogStarted;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (CityTwin.Core.ProcessRole.IsVideoWindow) return;
            if (FindFirstObjectByType<GameQuit>() != null) return;
            var go = new GameObject("GameQuit");
            DontDestroyOnLoad(go);
            go.AddComponent<GameQuit>();
            Application.quitting -= OnQuitting;
            Application.quitting += OnQuitting;
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.f4Key.wasPressedThisFrame && (kb.leftAltKey.isPressed || kb.rightAltKey.isPressed))
                QuitNow("Alt+F4");
        }

        /// <summary>Close the game: every window, every play area, the whole process.</summary>
        public static void QuitNow(string reason)
        {
            Debug.Log($"[GameQuit] Quit ({reason}).");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            PlayerPrefs.Save();
            StartWatchdog();
            Application.Quit();
#endif
        }

        private static void OnQuitting()
        {
#if !UNITY_EDITOR
            StartWatchdog();
#endif
        }

        // A background thread never keeps the process alive; it only acts when the normal shutdown stalls.
        private static void StartWatchdog()
        {
            if (Interlocked.Exchange(ref _watchdogStarted, 1) == 1) return;
            var thread = new Thread(() =>
            {
                Thread.Sleep(WatchdogMilliseconds);
                KillProcess();
            }) { IsBackground = true, Name = "GameQuit watchdog" };
            thread.Start();
        }

        /// <summary>End this process at once, saving nothing.</summary>
        internal static void KillProcess()
        {
            try
            {
#if UNITY_STANDALONE_WIN
                TerminateProcess(GetCurrentProcess(), 0);
#else
                System.Diagnostics.Process.GetCurrentProcess().Kill();
#endif
            }
            catch (Exception)
            {
                Environment.Exit(0);
            }
        }

#if UNITY_STANDALONE_WIN
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] private static extern bool TerminateProcess(IntPtr process, uint exitCode);
#endif
    }
}
