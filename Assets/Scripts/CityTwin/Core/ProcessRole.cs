using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CityTwin.Core
{
    /// <summary>
    /// Which job this process has. Normally the game. With -videoWindow it is only the second window that fills the
    /// chosen monitor with the game's picture (<see cref="CityTwin.Calibration.VideoOutViewer"/>), so everything that
    /// belongs to the game (input ports, sound, logs, staff buttons) must stay off: check <see cref="IsVideoWindow"/>.
    /// The player setting "Force Single Instance" is off because of that second window; the game still opens only once,
    /// guarded here.
    /// </summary>
    public static class ProcessRole
    {
        public const string VideoWindowOption = "-videoWindow";
        public const string ParentOption = "-parentPid";

        private static bool? _isVideoWindow;

        public static bool IsVideoWindow =>
            _isVideoWindow ??= !Application.isEditor && HasOption(Environment.GetCommandLineArgs(), VideoWindowOption);

        public static bool HasOption(string[] args, string name)
        {
            if (args == null) return false;
            foreach (var a in args)
                if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>The value after an option ("-parentPid 42"), or null.</summary>
        public static string OptionValue(string[] args, string name)
        {
            if (args == null) return null;
            for (int i = 0; i + 1 < args.Length; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private const string GameMutex = "Local\\CityTwin.Game";
        private const int ErrorAlreadyExists = 183;
        private static IntPtr _mutex; // held until the process ends

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void OpenOnlyOnce()
        {
            if (IsVideoWindow) return;
            _mutex = CreateMutexW(IntPtr.Zero, false, GameMutex);
            if (_mutex == IntPtr.Zero || Marshal.GetLastWin32Error() != ErrorAlreadyExists) return;
            Debug.Log("[ProcessRole] The game is already running; showing that window instead.");
            ShowRunningGame();
            GameQuit.KillProcess();
        }

        private static void ShowRunningGame()
        {
            uint me = GetCurrentProcessId();
            IntPtr window = IntPtr.Zero;
            while ((window = FindWindowExW(IntPtr.Zero, window, "UnityWndClass", Application.productName)) != IntPtr.Zero)
            {
                GetWindowThreadProcessId(window, out uint owner);
                if (owner == me) continue;
                SetForegroundWindow(window);
                return;
            }
        }

        /// <summary>Give this process's window a title of its own, so it isn't taken for the game's.</summary>
        public static void RenameWindow(string title)
        {
            IntPtr window = WindowOf(GetCurrentProcessId());
            if (window != IntPtr.Zero) SetWindowTextW(window, title);
        }

        /// <summary>Hand the keyboard back to another process's game window.</summary>
        public static void Focus(int processId)
        {
            IntPtr window = WindowOf((uint)processId);
            if (window != IntPtr.Zero) SetForegroundWindow(window);
        }

        private static IntPtr WindowOf(uint process)
        {
            IntPtr window = IntPtr.Zero;
            while ((window = FindWindowExW(IntPtr.Zero, window, "UnityWndClass", null)) != IntPtr.Zero)
            {
                GetWindowThreadProcessId(window, out uint owner);
                if (owner == process) return window;
            }
            return IntPtr.Zero;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateMutexW(IntPtr attributes, bool owner, string name);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(IntPtr window, string title);
#else
        public static void RenameWindow(string title) { }
        public static void Focus(int processId) { }
#endif
    }
}
