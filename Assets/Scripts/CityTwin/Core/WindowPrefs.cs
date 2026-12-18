using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CityTwin.Core
{
    /// <summary>
    /// Unity remembers the window's size, place and full-screen mode in the registry, per program. The second window of
    /// "Video out" is the same program, so it overwrites them and the next game start would open like that window.
    /// The game keeps a copy of its own values and puts them back. Built Windows game only.
    /// </summary>
    public static class WindowPrefs
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private const string Prefix = "Screenmanager ";
        private static readonly UIntPtr CurrentUser = new UIntPtr(0x80000001u);
        private const uint ReadWrite = 0x20019 | 0x20006; // KEY_READ | KEY_WRITE

        private static Dictionary<string, (uint type, byte[] data)> _own;

        /// <summary>Copy the game's values. Call before the second window opens for the first time; later calls do nothing.</summary>
        public static void Remember()
        {
            if (_own != null) return;
            PlayerPrefs.Save(); // on the very first run they are not written yet
            _own = Read();
        }

        /// <summary>Put back every value that is no longer the game's own.</summary>
        public static void Restore()
        {
            if (_own == null || _own.Count == 0) return;
            var now = Read();
            if (!Open(out UIntPtr key)) return;
            foreach (var own in _own)
            {
                if (now.TryGetValue(own.Key, out var current) && Same(current.data, own.Value.data)) continue;
                RegSetValueExW(key, own.Key, 0, own.Value.type, own.Value.data, (uint)own.Value.data.Length);
            }
            RegCloseKey(key);
        }

        private static bool Open(out UIntPtr key) =>
            RegOpenKeyExW(CurrentUser, $"Software\\{Application.companyName}\\{Application.productName}", 0, ReadWrite, out key) == 0;

        private static Dictionary<string, (uint type, byte[] data)> Read()
        {
            var values = new Dictionary<string, (uint type, byte[] data)>();
            if (!Open(out UIntPtr key)) return values;
            var name = new char[512];
            var data = new byte[1024];
            for (uint i = 0; ; i++)
            {
                uint nameLength = (uint)name.Length, dataLength = (uint)data.Length;
                int result = RegEnumValueW(key, i, name, ref nameLength, IntPtr.Zero, out uint type, data, ref dataLength);
                if (result == ErrorMoreData) continue; // a long value of something else
                if (result != 0) break;
                string text = new string(name, 0, (int)nameLength);
                if (!text.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                var copy = new byte[dataLength];
                Array.Copy(data, copy, dataLength);
                values[text] = (type, copy);
            }
            RegCloseKey(key);
            return values;
        }

        private static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private const int ErrorMoreData = 234;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int RegOpenKeyExW(UIntPtr parent, string path, uint options, uint access, out UIntPtr key);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int RegEnumValueW(UIntPtr key, uint index, [Out] char[] name, ref uint nameLength, IntPtr reserved, out uint type, [Out] byte[] data, ref uint dataLength);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int RegSetValueExW(UIntPtr key, string name, uint reserved, uint type, byte[] data, uint dataLength);
        [DllImport("advapi32.dll")] private static extern int RegCloseKey(UIntPtr key);
#else
        public static void Remember() { }
        public static void Restore() { }
#endif
    }
}
