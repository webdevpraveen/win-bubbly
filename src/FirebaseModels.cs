using System;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace Bubbly
{
    public sealed class PresenceInfo
    {
        public bool Online { get; set; }
        public long TimestampMs { get; set; }
        public long TypingTimestampMs { get; set; }
        public string Name { get; set; }

        public PresenceInfo()
        {
            Name = "";
        }
    }

    public sealed class OverlayMessage
    {
        public string Id { get; set; }
        public string Sender { get; set; }
        public string Kind { get; set; } // "text" | "reaction"
        public string Text { get; set; }
        public string Reaction { get; set; }
        public long TimestampMs { get; set; }

        public OverlayMessage()
        {
            Id = "";
            Sender = "";
            Kind = "text";
            Text = "";
            Reaction = "";
        }

        public bool IsPing
        {
            get
            {
                return !string.IsNullOrEmpty(Id) &&
                    Id.StartsWith("ping-", StringComparison.OrdinalIgnoreCase);
            }
        }

        public string DisplaySummary
        {
            get
            {
                if (string.Equals(Kind, "reaction", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrEmpty(Reaction)) return "";
                    int count = BurstCount;
                    return count > 1 ? Reaction + " \u00D7" + count : Reaction;
                }
                return Text ?? "";
            }
        }

        public int BurstCount
        {
            get
            {
                if (string.IsNullOrEmpty(Id)) return 1;
                int colon = Id.LastIndexOf(':');
                if (colon <= 0 || colon >= Id.Length - 1) return 1;
                int parsed;
                if (int.TryParse(Id.Substring(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                    return Math.Max(1, Math.Min(25, parsed));
                return 1;
            }
        }
    }

    public enum ConnectionPhase
    {
        Unconfigured,
        Connecting,
        Connected,
        Reconnecting,
        AuthError
    }

    public sealed class RoomState
    {
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();

        public PresenceInfo PresenceA { get; private set; }
        public PresenceInfo PresenceB { get; private set; }
        public OverlayMessage MessageToA { get; private set; }
        public OverlayMessage MessageToB { get; private set; }
        public long ServerClockOffsetMs { get; private set; }

        public RoomState()
        {
            PresenceA = new PresenceInfo();
            PresenceB = new PresenceInfo();
        }

        public void UpdateServerClockOffset(long serverTimestampMs, long localUtcNowMs)
        {
            if (serverTimestampMs > 0)
                ServerClockOffsetMs = serverTimestampMs - localUtcNowMs;
        }

        public long EstimateServerNowMs(long localUtcNowMs)
        {
            return localUtcNowMs + ServerClockOffsetMs;
        }

        public PresenceInfo GetPresence(string role)
        {
            return string.Equals(role, "B", StringComparison.OrdinalIgnoreCase) ? PresenceB : PresenceA;
        }

        public OverlayMessage GetInboxFor(string role)
        {
            return string.Equals(role, "B", StringComparison.OrdinalIgnoreCase) ? MessageToB : MessageToA;
        }

        public bool IsBuddyOnline(string buddyRole, long localUtcNowMs, long staleThresholdMs = 45000)
        {
            PresenceInfo p = GetPresence(buddyRole);
            if (p == null || !p.Online || p.TimestampMs <= 0) return false;
            long serverNow = EstimateServerNowMs(localUtcNowMs);
            return (serverNow - p.TimestampMs) <= staleThresholdMs;
        }

        public bool IsBuddyTyping(string buddyRole, long localUtcNowMs, long typingWindowMs = 5500)
        {
            if (!IsBuddyOnline(buddyRole, localUtcNowMs)) return false;
            PresenceInfo p = GetPresence(buddyRole);
            if (p == null || p.TypingTimestampMs <= 0) return false;
            long serverNow = EstimateServerNowMs(localUtcNowMs);
            return (serverNow - p.TypingTimestampMs) <= typingWindowMs;
        }

        public string ResolveBuddyName(string buddyRole, string localBuddyOverride)
        {
            if (!string.IsNullOrWhiteSpace(localBuddyOverride))
                return localBuddyOverride.Trim();
            PresenceInfo p = GetPresence(buddyRole);
            if (p != null && !string.IsNullOrWhiteSpace(p.Name))
                return p.Name.Trim();
            return "Buddy (User " + buddyRole + ")";
        }

        public string FormatBuddyStatusText(string buddyRole, long localUtcNowMs)
        {
            return FormatBuddyStatusText(buddyRole, "", localUtcNowMs);
        }

        public string FormatBuddyStatusText(string buddyRole, string localBuddyOverride, long localUtcNowMs)
        {
            string label = ResolveBuddyName(buddyRole, localBuddyOverride);
            PresenceInfo p = GetPresence(buddyRole);
            if (IsBuddyTyping(buddyRole, localUtcNowMs))
                return label + "  \u25CF typing...";

            if (IsBuddyOnline(buddyRole, localUtcNowMs))
                return label + "  \u25CF Online";

            if (p == null || p.TimestampMs <= 0)
                return label + "  \u25CB Offline";

            long elapsedMs = Math.Max(0, EstimateServerNowMs(localUtcNowMs) - p.TimestampMs);
            return label + "  \u25CB Offline \u00B7 " + FormatRelativeTime(elapsedMs);
        }

        public static string FormatElapsedSeconds(long elapsedMs)
        {
            long totalSec = Math.Max(0, elapsedMs / 1000);
            if (totalSec < 60) return totalSec + "s ago";
            long mins = totalSec / 60;
            long remSec = totalSec % 60;
            if (mins < 60) return mins + "m " + remSec + "s ago";
            long hrs = mins / 60;
            long remMins = mins % 60;
            if (hrs < 24) return hrs + "h " + remMins + "m ago";
            long days = hrs / 24;
            return days + "d ago";
        }

        public static string FormatRelativeTime(long elapsedMs)
        {
            return FormatElapsedSeconds(elapsedMs);
        }

        /// <summary>
        /// Applies a Firebase RTDB SSE event payload (`{"path":"...","data":...}`).
        /// Returns true if state changed meaningfully.
        /// </summary>
        public bool ApplySseData(string eventName, string rawJsonData)
        {
            if (string.Equals(eventName, "keep-alive", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.IsNullOrWhiteSpace(rawJsonData) || rawJsonData == "null")
                return false;

            var envelope = _json.Deserialize<Dictionary<string, object>>(rawJsonData);
            if (envelope == null || !envelope.ContainsKey("path"))
                return false;

            string path = (envelope["path"] as string) ?? "/";
            object data = envelope.ContainsKey("data") ? envelope["data"] : null;
            bool isPatch = string.Equals(eventName, "patch", StringComparison.OrdinalIgnoreCase);

            ApplyAtPath(path, data, isPatch);
            return true;
        }

        private void ApplyAtPath(string path, object data, bool isPatch)
        {
            string norm = (path ?? "/").Trim('/');
            if (norm.Length == 0)
            {
                var root = data as Dictionary<string, object>;
                if (root == null)
                {
                    if (!isPatch)
                    {
                        PresenceA = new PresenceInfo();
                        PresenceB = new PresenceInfo();
                        MessageToA = null;
                        MessageToB = null;
                    }
                    return;
                }
                if (root.ContainsKey("presence") || !isPatch)
                    ApplyPresenceMap(root.ContainsKey("presence") ? root["presence"] : null, isPatch);
                if (root.ContainsKey("toA") || !isPatch)
                    MessageToA = ParseMessage(root.ContainsKey("toA") ? root["toA"] : null);
                if (root.ContainsKey("toB") || !isPatch)
                    MessageToB = ParseMessage(root.ContainsKey("toB") ? root["toB"] : null);
                return;
            }

            string[] parts = norm.Split('/');
            string top = parts[0];

            if (top == "presence")
            {
                if (parts.Length == 1)
                {
                    ApplyPresenceMap(data, isPatch);
                }
                else if (parts.Length == 2)
                {
                    SetPresenceForRole(parts[1], data, isPatch);
                }
                else if (parts.Length >= 3)
                {
                    PresenceInfo target = GetPresence(parts[1]);
                    if (parts[2] == "online")
                        target.Online = ConvertToBool(data);
                    else if (parts[2] == "ts")
                        target.TimestampMs = ConvertToLong(data);
                    else if (parts[2] == "typingTs")
                        target.TypingTimestampMs = ConvertToLong(data);
                    else if (parts[2] == "name")
                        target.Name = data != null ? data.ToString().Trim() : "";
                }
            }
            else if (top == "toA")
            {
                if (parts.Length == 1)
                    MessageToA = ParseMessage(data);
            }
            else if (top == "toB")
            {
                if (parts.Length == 1)
                    MessageToB = ParseMessage(data);
            }
        }

        private void ApplyPresenceMap(object data, bool isPatch)
        {
            var map = data as Dictionary<string, object>;
            if (map == null)
            {
                if (!isPatch)
                {
                    PresenceA = new PresenceInfo();
                    PresenceB = new PresenceInfo();
                }
                return;
            }

            if (map.ContainsKey("A") || !isPatch)
                SetPresenceForRole("A", map.ContainsKey("A") ? map["A"] : null, isPatch);
            if (map.ContainsKey("B") || !isPatch)
                SetPresenceForRole("B", map.ContainsKey("B") ? map["B"] : null, isPatch);
        }

        private void SetPresenceForRole(string role, object data, bool isPatch)
        {
            PresenceInfo current = string.Equals(role, "B", StringComparison.OrdinalIgnoreCase) ? PresenceB : PresenceA;
            var dict = data as Dictionary<string, object>;
            if (dict == null)
            {
                if (!isPatch)
                {
                    current.Online = false;
                    current.TimestampMs = 0;
                    current.TypingTimestampMs = 0;
                    current.Name = "";
                }
                return;
            }

            if (dict.ContainsKey("online"))
                current.Online = ConvertToBool(dict["online"]);
            if (dict.ContainsKey("ts"))
                current.TimestampMs = ConvertToLong(dict["ts"]);
            if (dict.ContainsKey("typingTs"))
                current.TypingTimestampMs = ConvertToLong(dict["typingTs"]);
            else if (!isPatch)
                current.TypingTimestampMs = 0;
            if (dict.ContainsKey("name"))
                current.Name = dict["name"] != null ? dict["name"].ToString().Trim() : "";
            else if (!isPatch)
                current.Name = "";
        }

        private static OverlayMessage ParseMessage(object data)
        {
            var dict = data as Dictionary<string, object>;
            if (dict == null) return null;

            return new OverlayMessage
            {
                Id = dict.ContainsKey("id") ? (dict["id"] as string ?? "") : "",
                Sender = dict.ContainsKey("sender") ? (dict["sender"] as string ?? "") : "",
                Kind = dict.ContainsKey("kind") ? (dict["kind"] as string ?? "text") : "text",
                Text = dict.ContainsKey("text") ? (dict["text"] as string ?? "") : "",
                Reaction = dict.ContainsKey("reaction") ? (dict["reaction"] as string ?? "") : "",
                TimestampMs = dict.ContainsKey("ts") ? ConvertToLong(dict["ts"]) : 0
            };
        }

        private static bool ConvertToBool(object obj)
        {
            if (obj is bool) return (bool)obj;
            if (obj == null) return false;
            bool parsed;
            return bool.TryParse(obj.ToString(), out parsed) && parsed;
        }

        private static long ConvertToLong(object obj)
        {
            if (obj == null) return 0;
            if (obj is long) return (long)obj;
            if (obj is int) return (int)obj;
            if (obj is double) return (long)(double)obj;
            if (obj is decimal) return (long)(decimal)obj;
            long parsed;
            return long.TryParse(Convert.ToString(obj, CultureInfo.InvariantCulture), out parsed) ? parsed : 0;
        }
    }
}
