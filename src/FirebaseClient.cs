using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Bubbly
{
    public sealed class FirebaseSyncService : IDisposable
    {
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly HttpClient _restClient;
        private readonly object _stateLock = new object();
        private readonly Queue<string> _reactionQueue = new Queue<string>();
        private readonly object _typingLock = new object();
        private bool _reactionWorkerRunning;
        private bool _isCurrentlyTypingSent;
        private DateTime _lastTypingSentUtc = DateTime.MinValue;

        private CancellationTokenSource _cts;
        private Task _runnerTask;
        private AppConfig _config;
        private string _lastDeliveredMsgId = "";
        private ConnectionPhase _phase = ConnectionPhase.Unconfigured;
        private string _lastError = "";

        public RoomState State { get; private set; }

        public ConnectionPhase Phase
        {
            get { lock (_stateLock) return _phase; }
        }

        public string LastError
        {
            get { lock (_stateLock) return _lastError; }
        }

        public event Action StateChanged;
        public event Action<OverlayMessage> MessageReceived;

        static FirebaseSyncService()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
            }
            catch
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            ServicePointManager.DefaultConnectionLimit = 16;
            ServicePointManager.Expect100Continue = false;
        }

        public FirebaseSyncService()
        {
            State = new RoomState();
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            _restClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(10)
            };
        }

        public void Start(AppConfig config)
        {
            Stop(markOfflineSync: false);

            _config = config;
            _lastDeliveredMsgId = config != null ? (config.LastDeliveredMsgId ?? "") : "";
            State = new RoomState();

            if (config == null || !config.IsConfigured)
            {
                SetPhase(ConnectionPhase.Unconfigured, "Setup required");
                return;
            }

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            SetPhase(ConnectionPhase.Connecting, "");
            _runnerTask = Task.Run(() => RunLoopsAsync(config, token), token);
        }

        public void Stop(bool markOfflineSync)
        {
            var cts = _cts;
            _cts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
                cts.Dispose();
            }
            lock (_reactionQueue)
            {
                _reactionQueue.Clear();
                _reactionWorkerRunning = false;
            }
            lock (_typingLock)
            {
                _isCurrentlyTypingSent = false;
                _lastTypingSentUtc = DateTime.MinValue;
            }

            if (markOfflineSync && _config != null && _config.IsConfigured)
            {
                SendPresenceSync(_config, false);
            }
        }

        public void OnSystemSuspend()
        {
            if (_config != null && _config.IsConfigured)
            {
                SendPresenceSync(_config, false);
            }
        }

        public void OnSystemResume()
        {
            if (_config != null && _config.IsConfigured)
            {
                Start(_config);
            }
        }

        private async Task RunLoopsAsync(AppConfig cfg, CancellationToken ct)
        {
            Task heartbeatTask = HeartbeatLoopAsync(cfg, ct);
            Task streamTask = StreamLoopAsync(cfg, ct);
            await Task.WhenAll(heartbeatTask, streamTask).ConfigureAwait(false);
        }

        private async Task HeartbeatLoopAsync(AppConfig cfg, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await SendPresenceAsync(cfg, true, ct).ConfigureAwait(false);
                }
                catch
                {
                    // StreamLoop handles overall connectivity state.
                }

                try
                {
                    await Task.Delay(15000, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        private async Task StreamLoopAsync(AppConfig cfg, CancellationToken ct)
        {
            int backoffMs = 1000;

            while (!ct.IsCancellationRequested)
            {
                HttpClient sseClient = null;
                HttpResponseMessage response = null;
                try
                {
                    var handler = new HttpClientHandler
                    {
                        AllowAutoRedirect = true
                    };
                    sseClient = new HttpClient(handler)
                    {
                        Timeout = Timeout.InfiniteTimeSpan
                    };

                    string url = BuildRoomUrl(cfg.FirebaseUrl, cfg.RoomCode, "");
                    using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                    {
                        req.Headers.Accept.Clear();
                        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
                        req.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };

                        using (var connectTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                        {
                            connectTimeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
                            response = await sseClient.SendAsync(
                                req,
                                HttpCompletionOption.ResponseHeadersRead,
                                connectTimeoutCts.Token).ConfigureAwait(false);
                        }

                        if (response.StatusCode == HttpStatusCode.Unauthorized ||
                            response.StatusCode == HttpStatusCode.Forbidden)
                        {
                            SetPhase(ConnectionPhase.AuthError, "Permission denied (" + (int)response.StatusCode + "). Check Firebase Rules.");
                            await Task.Delay(15000, ct).ConfigureAwait(false);
                            continue;
                        }

                        response.EnsureSuccessStatusCode();
                        backoffMs = 1000;
                        SetPhase(ConnectionPhase.Connected, "");
                        var unused = Task.Run(() => SendPresenceSafeAsync(cfg, ct), ct);

                        using (Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var reader = new StreamReader(stream, Encoding.UTF8))
                        {
                            string currentEvent = "";
                            var dataBuilder = new StringBuilder();

                            while (!ct.IsCancellationRequested)
                            {
                                Task<string> readTask = reader.ReadLineAsync();
                                Task completed;
                                using (var lineCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                                {
                                    Task timeoutTask = Task.Delay(50000, lineCts.Token);
                                    completed = await Task.WhenAny(readTask, timeoutTask).ConfigureAwait(false);
                                    lineCts.Cancel();
                                }

                                if (completed != readTask)
                                {
                                    // Stream stalled (e.g. Wi-Fi silently dropped); dispose to force reconnect.
                                    break;
                                }

                                string line = await readTask.ConfigureAwait(false);
                                if (line == null)
                                    break;

                                if (line.Length == 0)
                                {
                                    if (currentEvent.Length > 0)
                                    {
                                        string payload = dataBuilder.ToString().Trim();
                                        bool authRevoked = HandleSseFrame(cfg, currentEvent, payload);
                                        currentEvent = "";
                                        dataBuilder.Clear();
                                        if (authRevoked)
                                        {
                                            SetPhase(ConnectionPhase.AuthError, "Firebase permission revoked. Check Rules.");
                                            await Task.Delay(15000, ct).ConfigureAwait(false);
                                            break;
                                        }
                                    }
                                    continue;
                                }

                                if (line.StartsWith("event:", StringComparison.OrdinalIgnoreCase))
                                {
                                    currentEvent = line.Substring(6).Trim();
                                }
                                else if (line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                                {
                                    if (dataBuilder.Length > 0) dataBuilder.Append('\n');
                                    dataBuilder.Append(line.Substring(5).TrimStart());
                                }
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) break;
                    SetPhase(ConnectionPhase.Reconnecting, ex.Message);
                }
                finally
                {
                    try { if (response != null) response.Dispose(); } catch { }
                    try { if (sseClient != null) sseClient.Dispose(); } catch { }
                }

                if (ct.IsCancellationRequested) break;

                if (Phase != ConnectionPhase.AuthError)
                    SetPhase(ConnectionPhase.Reconnecting, "Reconnecting...");

                try
                {
                    await Task.Delay(backoffMs, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                backoffMs = Math.Min(backoffMs * 2, 15000);
            }
        }

        private bool HandleSseFrame(AppConfig cfg, string eventName, string payload)
        {
            if (string.Equals(eventName, "cancel", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(eventName, "auth_revoked", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(eventName, "keep-alive", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            OverlayMessage newlyArrived = null;
            bool changed;

            lock (_stateLock)
            {
                changed = State.ApplySseData(eventName, payload);
                if (changed)
                {
                    OverlayMessage inbox = State.GetInboxFor(cfg.Role);
                    if (inbox != null &&
                        !string.IsNullOrEmpty(inbox.Id) &&
                        !string.Equals(inbox.Sender, cfg.Role, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(inbox.Id, _lastDeliveredMsgId, StringComparison.Ordinal))
                    {
                        _lastDeliveredMsgId = inbox.Id;
                        newlyArrived = inbox;
                    }
                }
            }

            if (changed)
                RaiseStateChanged();

            if (newlyArrived != null)
            {
                var handler = MessageReceived;
                if (handler != null)
                    handler(newlyArrived);
            }

            return false;
        }

        public async Task<bool> SetTypingAsync(bool isTyping)
        {
            AppConfig cfg = _config;
            if (cfg == null || !cfg.IsConfigured) return false;

            DateTime now = DateTime.UtcNow;
            lock (_typingLock)
            {
                if (isTyping)
                {
                    if (_isCurrentlyTypingSent && (now - _lastTypingSentUtc).TotalMilliseconds < 2500)
                        return true;
                    _isCurrentlyTypingSent = true;
                    _lastTypingSentUtc = now;
                }
                else
                {
                    if (!_isCurrentlyTypingSent)
                        return true;
                    _isCurrentlyTypingSent = false;
                    _lastTypingSentUtc = DateTime.MinValue;
                }
            }

            try
            {
                string url = BuildRoomUrl(cfg.FirebaseUrl, cfg.RoomCode, "/presence/" + cfg.Role);
                var payload = new Dictionary<string, object>
                {
                    { "online", true },
                    { "name", (cfg.MyName ?? "").Trim() },
                    { "ts", new Dictionary<string, object> { { ".sv", "timestamp" } } },
                    { "typingTs", isTyping ? (object)new Dictionary<string, object> { { ".sv", "timestamp" } } : 0 }
                };
                string body = _json.Serialize(payload);
                using (var content = new StringContent(body, Encoding.UTF8, "application/json"))
                {
                    HttpResponseMessage resp = await _restClient.PutAsync(url, content).ConfigureAwait(false);
                    return resp.IsSuccessStatusCode;
                }
            }
            catch
            {
                return false;
            }
        }

        public async Task<string> SendTextAsync(string text)
        {
            AppConfig cfg = _config;
            if (cfg == null || !cfg.IsConfigured) return null;
            string cleaned = (text ?? "").Trim();
            if (cleaned.Length == 0) return null;
            if (cleaned.Length > 500) cleaned = cleaned.Substring(0, 500);

            var unused = SetTypingAsync(false);
            string msgId = Guid.NewGuid().ToString("N");
            var payload = new Dictionary<string, object>
            {
                { "id", msgId },
                { "sender", cfg.Role },
                { "kind", "text" },
                { "text", cleaned },
                { "ts", new Dictionary<string, object> { { ".sv", "timestamp" } } }
            };
            bool ok = await PutInboxAsync(cfg, payload).ConfigureAwait(false);
            return ok ? msgId : null;
        }

        public bool EnqueueReaction(string emoji)
        {
            AppConfig cfg = _config;
            CancellationTokenSource cts = _cts;
            if (cfg == null || !cfg.IsConfigured || cts == null) return false;
            if (string.IsNullOrWhiteSpace(emoji)) return false;

            string trimmed = emoji.Trim();
            CancellationToken ct = cts.Token;
            lock (_reactionQueue)
            {
                _reactionQueue.Enqueue(trimmed);
                if (!_reactionWorkerRunning)
                {
                    _reactionWorkerRunning = true;
                    Task.Run(() => DrainReactionQueueAsync(cfg, ct), ct);
                }
            }
            return true;
        }

        private async Task DrainReactionQueueAsync(AppConfig cfg, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                string emoji = null;
                int count = 0;

                lock (_reactionQueue)
                {
                    if (_reactionQueue.Count == 0)
                    {
                        _reactionWorkerRunning = false;
                        return;
                    }
                    emoji = _reactionQueue.Dequeue();
                    count = 1;
                    while (_reactionQueue.Count > 0 && count < 25 && string.Equals(_reactionQueue.Peek(), emoji, StringComparison.Ordinal))
                    {
                        _reactionQueue.Dequeue();
                        count++;
                    }
                }

                await SendReactionBurstAsync(cfg, emoji, count).ConfigureAwait(false);
            }

            lock (_reactionQueue)
            {
                _reactionWorkerRunning = false;
            }
        }

        private async Task<bool> SendReactionBurstAsync(AppConfig cfg, string emoji, int count)
        {
            string msgId = Guid.NewGuid().ToString("N").Substring(0, 16) + ":" + Math.Max(1, Math.Min(25, count));
            var payload = new Dictionary<string, object>
            {
                { "id", msgId },
                { "sender", cfg.Role },
                { "kind", "reaction" },
                { "reaction", emoji },
                { "ts", new Dictionary<string, object> { { ".sv", "timestamp" } } }
            };
            return await PutInboxAsync(cfg, payload).ConfigureAwait(false);
        }

        public async Task<bool> SendPingAsync()
        {
            AppConfig cfg = _config;
            if (cfg == null || !cfg.IsConfigured) return false;

            string msgId = "ping-" + Guid.NewGuid().ToString("N").Substring(0, 16);
            var payload = new Dictionary<string, object>
            {
                { "id", msgId },
                { "sender", cfg.Role },
                { "kind", "reaction" },
                { "reaction", "\uD83D\uDD14" },
                { "ts", new Dictionary<string, object> { { ".sv", "timestamp" } } }
            };
            return await PutInboxAsync(cfg, payload).ConfigureAwait(false);
        }

        public async Task<bool> SendReactionAsync(string emoji)
        {
            AppConfig cfg = _config;
            if (cfg == null || !cfg.IsConfigured) return false;
            if (string.IsNullOrWhiteSpace(emoji)) return false;

            return await SendReactionBurstAsync(cfg, emoji.Trim(), 1).ConfigureAwait(false);
        }

        private async Task<bool> PutInboxAsync(AppConfig cfg, Dictionary<string, object> payload)
        {
            try
            {
                string target = "to" + cfg.BuddyRole;
                string url = BuildRoomUrl(cfg.FirebaseUrl, cfg.RoomCode, "/" + target);
                string body = _json.Serialize(payload);
                using (var content = new StringContent(body, Encoding.UTF8, "application/json"))
                {
                    HttpResponseMessage resp = await _restClient.PutAsync(url, content).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        SetPhase(
                            resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden
                                ? ConnectionPhase.AuthError
                                : Phase,
                            "Send failed: HTTP " + (int)resp.StatusCode);
                        return false;
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                SetPhase(Phase, "Send error: " + ex.Message);
                return false;
            }
        }

        private async Task SendPresenceSafeAsync(AppConfig cfg, CancellationToken ct)
        {
            try
            {
                await SendPresenceAsync(cfg, true, ct).ConfigureAwait(false);
            }
            catch
            {
            }
        }

        private async Task SendPresenceAsync(AppConfig cfg, bool online, CancellationToken ct)
        {
            string url = BuildRoomUrl(cfg.FirebaseUrl, cfg.RoomCode, "/presence/" + cfg.Role);
            var payload = new Dictionary<string, object>
            {
                { "online", online },
                { "name", (cfg.MyName ?? "").Trim() },
                { "ts", new Dictionary<string, object> { { ".sv", "timestamp" } } }
            };
            if (!online)
                payload["typingTs"] = 0;

            string body = _json.Serialize(payload);
            using (var req = new HttpRequestMessage(new HttpMethod("PATCH"), url))
            using (var content = new StringContent(body, Encoding.UTF8, "application/json"))
            {
                req.Content = content;
                HttpResponseMessage resp = await _restClient.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    string respText = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    UpdateClockOffsetFromResponse(cfg.Role, respText);
                }
            }
        }

        private void SendPresenceSync(AppConfig cfg, bool online)
        {
            try
            {
                string url = BuildRoomUrl(cfg.FirebaseUrl, cfg.RoomCode, "/presence/" + cfg.Role);
                var payload = new Dictionary<string, object>
                {
                    { "online", online },
                    { "name", (cfg.MyName ?? "").Trim() },
                    { "typingTs", 0 },
                    { "ts", new Dictionary<string, object> { { ".sv", "timestamp" } } }
                };
                string body = _json.Serialize(payload);

                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "PUT";
                req.ContentType = "application/json";
                req.Timeout = 1500;
                req.ReadWriteTimeout = 1500;
                byte[] bytes = Encoding.UTF8.GetBytes(body);
                req.ContentLength = bytes.Length;
                using (Stream s = req.GetRequestStream())
                {
                    s.Write(bytes, 0, bytes.Length);
                }
                using (WebResponse resp = req.GetResponse())
                {
                    // Flushed cleanly.
                }
            }
            catch
            {
                // Best-effort offline ping during shutdown/sleep.
            }
        }

        private void UpdateClockOffsetFromResponse(string myRole, string jsonText)
        {
            try
            {
                var dict = _json.Deserialize<Dictionary<string, object>>(jsonText);
                if (dict != null && dict.ContainsKey("ts") && dict["ts"] != null)
                {
                    long serverTs = Convert.ToInt64(dict["ts"]);
                    long localNow = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    lock (_stateLock)
                    {
                        State.UpdateServerClockOffset(serverTs, localNow);
                        PresenceInfo me = State.GetPresence(myRole);
                        me.Online = true;
                        me.TimestampMs = serverTs;
                    }
                    RaiseStateChanged();
                }
            }
            catch
            {
                // Ignore parse issues on echo body.
            }
        }

        public static async Task<Tuple<bool, string>> TestConnectionAsync(string rawUrl, string roomCode)
        {
            string url = AppConfig.NormalizeFirebaseUrl(rawUrl);
            if (string.IsNullOrEmpty(url))
                return Tuple.Create(false, "Invalid Firebase Realtime Database HTTPS URL.");
            if (!AppConfig.IsValidRoomCode(roomCode))
                return Tuple.Create(false, "Room Code must be 6-64 characters without spaces or / . $ # [ ]");

            try
            {
                using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) })
                {
                    string probeUrl = BuildRoomUrl(url, roomCode.Trim(), "/presence");
                    HttpResponseMessage resp = await client.GetAsync(probeUrl).ConfigureAwait(false);
                    if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
                        return Tuple.Create(false, "HTTP " + (int)resp.StatusCode + " Permission Denied. Paste firebase-rules.json in Firebase Console > Realtime Database > Rules.");
                    if (resp.StatusCode == HttpStatusCode.NotFound)
                        return Tuple.Create(false, "HTTP 404 Not Found. Check that Realtime Database is created and URL is exact.");
                    if (!resp.IsSuccessStatusCode)
                        return Tuple.Create(false, "HTTP " + (int)resp.StatusCode + " " + resp.ReasonPhrase);

                    return Tuple.Create(true, "Connected to Firebase room successfully!");
                }
            }
            catch (Exception ex)
            {
                return Tuple.Create(false, "Network error: " + ex.Message);
            }
        }

        public static string BuildRoomUrl(string baseUrl, string roomCode, string subPath)
        {
            string cleanBase = (baseUrl ?? "").TrimEnd('/');
            string cleanRoom = Uri.EscapeDataString((roomCode ?? "").Trim());
            string cleanSub = string.IsNullOrEmpty(subPath) ? "" : subPath;
            return cleanBase + "/rooms/" + cleanRoom + cleanSub + ".json";
        }

        private void SetPhase(ConnectionPhase phase, string err)
        {
            lock (_stateLock)
            {
                _phase = phase;
                _lastError = err ?? "";
            }
            RaiseStateChanged();
        }

        private void RaiseStateChanged()
        {
            var handler = StateChanged;
            if (handler != null) handler();
        }

        public void Dispose()
        {
            Stop(markOfflineSync: false);
            _restClient.Dispose();
        }
    }
}
