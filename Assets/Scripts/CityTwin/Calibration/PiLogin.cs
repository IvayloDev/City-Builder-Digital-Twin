using System;
using System.IO;
using UnityEngine;

namespace CityTwin.Calibration
{
    /// <summary>
    /// The sensor Pis' login for the help page. The password lives only in a file on the game PC (typed in once by
    /// staff): the project is public, so it must never be in the code, a scene or the build.
    /// </summary>
    internal static class PiLogin
    {
        public const string User = "pi";
        private static string FilePath => Path.Combine(Application.persistentDataPath, "pi_login.txt");

        private static string _password;

        /// <summary>The saved password, or null when none was entered on this PC yet.</summary>
        public static string Password
        {
            get
            {
                if (_password == null)
                {
                    try { _password = File.Exists(FilePath) ? File.ReadAllText(FilePath).Trim() : ""; }
                    catch (Exception e)
                    {
                        _password = "";
                        Debug.LogWarning($"[PiLogin] Could not read the saved login: {e.Message}");
                    }
                }
                return _password.Length > 0 ? _password : null;
            }
        }

        public static bool Save(string password)
        {
            password = (password ?? "").Trim();
            try
            {
                File.WriteAllText(FilePath, password);
                _password = password;
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[PiLogin] Could not save the login: {e.Message}");
                return false;
            }
        }
    }
}
