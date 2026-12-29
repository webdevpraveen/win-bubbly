using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Bubbly
{
    public sealed class AppConfig
    {
        public string FirebaseUrl { get; set; }
        public string RoomCode { get; set; }
        public string Role { get; set; } // "A" or "B"
        public string MyName { get; set; }
        public string BuddyName { get; set; }
        public bool SetupCompleted { get; set; }
        public bool AutoStart { get; set; }
        public bool SoundEnabled { get; set; }
        public bool HideFromCapture { get; set; }
        public int AutoFadeSeconds { get; set; }
        public int IncomingFontSize { get; set; }
        public double BubbleLeft { get; set; }
        public double BubbleTop { get; set; }
        public string LastDeliveredMsgId { get; set; }

        public AppConfig()
        {
            FirebaseUrl = "";
            RoomCode = "";
            Role = "A";
            MyName = "";
            BuddyName = "";
            SetupCompleted = false;
            AutoStart = true;
            SoundEnabled = true;
            HideFromCapture = true;
            AutoFadeSeconds = 9;
            IncomingFontSize = 18;
            BubbleLeft = double.NaN;
            BubbleTop = double.NaN;
            LastDeliveredMsgId = "";
        }

        public string BuddyRole
        {
            get { return string.Equals(Role, "A", StringComparison.OrdinalIgnoreCase) ? "B" : "A"; }
        }

        public bool IsConfigured
        {
            get
            {
                return !string.IsNullOrWhiteSpace(NormalizeFirebaseUrl(FirebaseUrl)) &&
                    IsValidRoomCode(RoomCode);
            }
        }

        public static string DefaultConfigPath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Bubbly");
                return Path.Combine(dir, "config.json");
            }
        }

        public static string HistoryPathForConfig(string configPath)
        {
            if (string.IsNullOrWhiteSpace(configPath))
                return Path.Combine(Path.GetDirectoryName(DefaultConfigPath), "history.json");

            string dir = Path.GetDirectoryName(configPath);
            string file = Path.GetFileNameWithoutExtension(configPath);
            string suffix = "";
            if (file.StartsWith("config.", StringComparison.OrdinalIgnoreCase))
                suffix = file.Substring(6); // ".profile"
            return Path.Combine(dir ?? "", "history" + suffix + ".json");
        }

        public static string ProfileConfigPath(string profile)
        {
            string safe = SanitizeProfileName(profile);
            if (string.IsNullOrEmpty(safe)) return DefaultConfigPath;
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Bubbly");
            return Path.Combine(dir, "config." + safe + ".json");
        }

        private static string SanitizeProfileName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var sb = new StringBuilder();
            foreach (char ch in raw.Trim())
            {
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '-')
                    sb.Append(ch);
            }
            return sb.ToString();
        }

        public static AppConfig Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    var serializer = new JavaScriptSerializer();
                    var cfg = serializer.Deserialize<AppConfig>(json);
                    if (cfg != null)
                    {
                        cfg.Role = string.Equals(cfg.Role, "B", StringComparison.OrdinalIgnoreCase) ? "B" : "A";
                        if (cfg.AutoFadeSeconds < 3 || cfg.AutoFadeSeconds > 60)
                            cfg.AutoFadeSeconds = 9;
                        if (cfg.IncomingFontSize < 12 || cfg.IncomingFontSize > 36)
                            cfg.IncomingFontSize = 18;
                        cfg.FirebaseUrl = NormalizeFirebaseUrl(cfg.FirebaseUrl);
                        if (cfg.MyName == null) cfg.MyName = "";
                        if (cfg.BuddyName == null) cfg.BuddyName = "";
                        if (json.IndexOf("\"SoundEnabled\"", StringComparison.OrdinalIgnoreCase) < 0)
                            cfg.SoundEnabled = true;
                        if (json.IndexOf("\"HideFromCapture\"", StringComparison.OrdinalIgnoreCase) < 0)
                            cfg.HideFromCapture = true;
                        if (json.IndexOf("\"SetupCompleted\"", StringComparison.OrdinalIgnoreCase) < 0 && cfg.IsConfigured)
                            cfg.SetupCompleted = true;
                        return cfg;
                    }
                }
            }
            catch
            {
                // Fall back to fresh default config if file is unreadable or corrupt.
            }
            return new AppConfig();
        }

        public void Save(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            FirebaseUrl = NormalizeFirebaseUrl(FirebaseUrl);
            Role = string.Equals(Role, "B", StringComparison.OrdinalIgnoreCase) ? "B" : "A";

            var serializer = new JavaScriptSerializer();
            string json = serializer.Serialize(this);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, json, Encoding.UTF8);
            try
            {
                if (File.Exists(path))
                    File.Replace(tmp, path, null);
                else
                    File.Move(tmp, path);
            }
            catch
            {
                File.Copy(tmp, path, true);
                try { File.Delete(tmp); } catch { }
            }
        }

        public static string NormalizeFirebaseUrl(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim();
            if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                s = "https://" + s;
            }
            if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                s = "https://" + s.Substring(7);

            s = s.TrimEnd('/');
            if (s.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(0, s.Length - 5).TrimEnd('/');

            Uri uri;
            if (!Uri.TryCreate(s, UriKind.Absolute, out uri)) return "";
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return "";
            if (string.IsNullOrWhiteSpace(uri.Host)) return "";
            return uri.GetLeftPart(UriPartial.Authority);
        }

        public static bool IsValidRoomCode(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return false;
            string trimmed = code.Trim();
            if (trimmed.Length < 6 || trimmed.Length > 64) return false;
            foreach (char ch in trimmed)
            {
                if (ch == '.' || ch == '$' || ch == '#' || ch == '[' || ch == ']' || ch == '/' || char.IsControl(ch) || char.IsWhiteSpace(ch))
                    return false;
            }
            return true;
        }

        public static string GenerateRoomCode()
        {
            const string alphabet = "abcdefghjkmnpqrstuvwxyz23456789";
            byte[] bytes = new byte[12];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(bytes);

            var sb = new StringBuilder("room-", 17);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (i == 4 || i == 8) sb.Append('-');
                sb.Append(alphabet[bytes[i] % alphabet.Length]);
            }
            return sb.ToString();
        }

        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "Bubbly";

        public static void SyncStartupRegistration(bool enable, string exePath)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null) return;
                    if (enable && !string.IsNullOrWhiteSpace(exePath))
                    {
                        key.SetValue(RunValueName, "\"" + exePath + "\" --autostart", RegistryValueKind.String);
                    }
                    else
                    {
                        if (key.GetValue(RunValueName) != null)
                            key.DeleteValue(RunValueName, false);
                    }
                }
            }
            catch
            {
                // Registry write failures should not crash the overlay.
            }
        }
    }
}
