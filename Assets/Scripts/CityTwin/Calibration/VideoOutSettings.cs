using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace CityTwin.Calibration
{
    /// <summary>A monitor as Windows places it on the desktop.</summary>
    public readonly struct MonitorInfo
    {
        public readonly string Name;
        public readonly int X, Y, Width, Height;

        public MonitorInfo(string name, int x, int y, int width, int height)
        {
            Name = name ?? "";
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        /// <summary>Name and place: two identical projectors have the same name, and the order in the list can change.</summary>
        public string Key => $"{Name}@{X},{Y}";

        public static MonitorInfo From(DisplayInfo d) => new MonitorInfo(d.name, d.workArea.x, d.workArea.y, d.width, d.height);

        public static List<MonitorInfo> ReadAll(List<DisplayInfo> raw)
        {
            raw.Clear();
            Screen.GetDisplayLayout(raw);
            var list = new List<MonitorInfo>(raw.Count);
            foreach (var d in raw) list.Add(From(d));
            return list;
        }

        /// <summary>
        /// The monitor for the video window: the saved one, else one with the same name (moved on the desktop), else the
        /// first that isn't the staff screen. -1 when only the staff screen is connected. Never the staff screen itself:
        /// the picture would cover the controls.
        /// </summary>
        public static int Pick(IReadOnlyList<MonitorInfo> monitors, string savedKey, string staffKey)
        {
            int at = savedKey != null ? savedKey.LastIndexOf('@') : -1;
            string savedName = at > 0 ? savedKey.Substring(0, at) : null;
            int sameName = -1, first = -1;
            for (int i = 0; i < monitors.Count; i++)
            {
                if (monitors[i].Key == staffKey) continue;
                if (monitors[i].Key == savedKey) return i;
                if (sameName < 0 && savedName != null && monitors[i].Name == savedName) sameName = i;
                if (first < 0) first = i;
            }
            return sameName >= 0 ? sameName : first;
        }
    }

    /// <summary>
    /// Small text files ("key=value" lines) between the game and its video window, in the player's data folder: the game
    /// writes what to show and where, the window answers with what it is doing. The order file also remembers the chosen
    /// monitor for the next start.
    /// </summary>
    public static class VideoOutFiles
    {
        /// <summary>Target that means a small window on the staff screen instead of a monitor.</summary>
        public const string TestWindow = "window";

        public static string OrderPath => Path.Combine(Application.persistentDataPath, "video_out.txt");
        public static string StatusPath => Path.Combine(Application.persistentDataPath, "video_out_status.txt");

        public static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public static string Write(params (string key, string value)[] lines)
        {
            var sb = new StringBuilder();
            foreach (var (key, value) in lines) sb.Append(key).Append('=').Append(value).Append('\n');
            return sb.ToString();
        }

        public static Dictionary<string, string> Read(string text)
        {
            var values = new Dictionary<string, string>();
            if (text == null) return values;
            foreach (var line in text.Split('\n'))
            {
                int eq = line.IndexOf('=');
                if (eq > 0) values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return values;
        }

        public static long Number(Dictionary<string, string> values, string key) =>
            values.TryGetValue(key, out string v) && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) ? n : 0;

        public static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

        /// <summary>Null when there is no file, or the other process is writing it right now (the next poll gets it).</summary>
        public static string TryLoad(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream))
                    return reader.ReadToEnd();
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public static bool TrySave(string path, string text)
        {
            try
            {
                File.WriteAllText(path, text);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
