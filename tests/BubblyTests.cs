using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;

namespace Bubbly.Tests
{
    internal static class BubblyTests
    {
        [DllImport("user32.dll")]
        static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight,
            IntPtr hdcSrc, int nXSrc, int nYSrc, int dwRop);

        const int SRCCOPY = 0x00CC0020;
        const int CAPTUREBLT = 0x40000000;

        static int _passed = 0;

        static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("ASSERTION FAILED: " + msg);
            _passed++;
        }

        [STAThread]
        static int Main()
        {
            try
            {
                TestConfigNormalizationAndRoundTrip();
                TestMessageHistoryOneHourRetention();
                TestRoomStateSseParsingAndPresence();
                TestEmojiJsonAndBuildUrls();
                TestLiveWindowsCaptureExclusionAndLayout();
                Console.WriteLine("ALL TESTS PASSED (" + _passed + " assertions).");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
        }

        static void TestConfigNormalizationAndRoundTrip()
        {
            Assert(AppConfig.NormalizeFirebaseUrl("my-app-default-rtdb.firebaseio.com/") == "https://my-app-default-rtdb.firebaseio.com", "Prepend https & trim slash");
            Assert(AppConfig.NormalizeFirebaseUrl("https://db.asia-southeast1.firebasedatabase.app/.json") == "https://db.asia-southeast1.firebasedatabase.app", "Strip .json");
            Assert(AppConfig.NormalizeFirebaseUrl("http://test-rtdb.firebaseio.com") == "https://test-rtdb.firebaseio.com", "Upgrade http to https");
            Assert(AppConfig.NormalizeFirebaseUrl("not a url") == "", "Reject invalid url");

            Assert(AppConfig.IsValidRoomCode("room-ab12-cd34"), "Valid room code");
            Assert(!AppConfig.IsValidRoomCode("short"), "Reject short room code");
            Assert(!AppConfig.IsValidRoomCode("bad room"), "Reject spaces");
            Assert(!AppConfig.IsValidRoomCode("bad.room"), "Reject dot");
            Assert(!AppConfig.IsValidRoomCode("bad/room"), "Reject slash");

            string gen = AppConfig.GenerateRoomCode();
            Assert(AppConfig.IsValidRoomCode(gen), "Generated room code valid: " + gen);

            string tempPath = Path.Combine(Path.GetTempPath(), "bubbly_test_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var cfg = new AppConfig
                {
                    FirebaseUrl = "https://example-default-rtdb.firebaseio.com/",
                    RoomCode = "secret-room-99",
                    Role = "B",
                    MyName = "Ankit",
                    BuddyName = "Praveen",
                    SetupCompleted = true,
                    AutoStart = false,
                    SoundEnabled = false,
                    HideFromCapture = false,
                    AutoFadeSeconds = 12,
                    IncomingFontSize = 26,
                    BubbleLeft = 420.5,
                    BubbleTop = 180.25,
                    LastDeliveredMsgId = "msg123"
                };
                cfg.Save(tempPath);

                var loaded = AppConfig.Load(tempPath);
                Assert(loaded.FirebaseUrl == "https://example-default-rtdb.firebaseio.com", "Loaded URL normalized");
                Assert(loaded.RoomCode == "secret-room-99", "Loaded RoomCode");
                Assert(loaded.Role == "B", "Loaded Role");
                Assert(loaded.MyName == "Ankit", "Loaded MyName");
                Assert(loaded.BuddyName == "Praveen", "Loaded BuddyName");
                Assert(loaded.SetupCompleted, "Loaded SetupCompleted");
                Assert(loaded.BuddyRole == "A", "BuddyRole A");
                Assert(loaded.AutoStart == false, "Loaded AutoStart");
                Assert(loaded.SoundEnabled == false, "Loaded SoundEnabled");
                Assert(loaded.HideFromCapture == false, "Loaded HideFromCapture");
                Assert(loaded.AutoFadeSeconds == 12, "Loaded AutoFadeSeconds");
                Assert(loaded.IncomingFontSize == 26, "Loaded IncomingFontSize");
                Assert(Math.Abs(loaded.BubbleLeft - 420.5) < 0.01, "Loaded BubbleLeft");
                Assert(loaded.LastDeliveredMsgId == "msg123", "Loaded LastDeliveredMsgId");
                Assert(loaded.IsConfigured, "IsConfigured true");

                var fresh = new AppConfig();
                Assert(fresh.IncomingFontSize == 18, "Default IncomingFontSize is 18");
                Assert(fresh.SoundEnabled, "Default SoundEnabled true");
                Assert(fresh.HideFromCapture, "Default HideFromCapture true");
                Assert(fresh.FirebaseUrl == "", "Fresh config leaves FirebaseUrl empty for repo safety");
                Assert(fresh.RoomCode == "", "Fresh config leaves RoomCode empty until setup");
                Assert(!fresh.IsConfigured, "Fresh config is unconfigured");
                Assert(!fresh.SetupCompleted, "Fresh config prompts setup once");

                // Legacy config without SetupCompleted key preserves SetupCompleted=true when configured
                string legacyPath = tempPath + ".legacy";
                File.WriteAllText(legacyPath, "{\"FirebaseUrl\":\"https://example-default-rtdb.firebaseio.com\",\"RoomCode\":\"room-test-123\",\"Role\":\"A\"}", Encoding.UTF8);
                var legacyLoaded = AppConfig.Load(legacyPath);
                Assert(legacyLoaded.SetupCompleted, "Legacy config without SetupCompleted remains active");
                File.Delete(legacyPath);
            }
            finally
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }

            TestReactionColors();
            SoundEffects.PlaySoftChime();
        }

        static void TestMessageHistoryOneHourRetention()
        {
            string histPath = Path.Combine(Path.GetTempPath(), "bubbly_hist_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                long nowMs = 2000000000000L;
                var store = new MessageHistoryStore(histPath);
                store.AddOrDeduplicate(new ChatHistoryItem
                {
                    Id = "old1",
                    SenderRole = "B",
                    Kind = "text",
                    Text = "Expired msg",
                    TimestampUtcMs = nowMs - (65L * 60000L)
                }, nowMs);
                store.AddOrDeduplicate(new ChatHistoryItem
                {
                    Id = "new1",
                    SenderRole = "B",
                    Kind = "text",
                    Text = "Recent msg",
                    TimestampUtcMs = nowMs - 12000L
                }, nowMs);
                bool dupAdded = store.AddOrDeduplicate(new ChatHistoryItem
                {
                    Id = "new1",
                    SenderRole = "B",
                    Kind = "text",
                    Text = "Duplicate",
                    TimestampUtcMs = nowMs - 5000L
                }, nowMs);
                Assert(!dupAdded, "Duplicate message ID ignored");

                var recent = store.GetRecentItems(nowMs);
                Assert(recent.Count == 1 && recent[0].Id == "new1", "Only messages within 1 hour retained");
                Assert(RoomState.FormatElapsedSeconds(0) == "0s ago", "0s elapsed without just now");
                Assert(RoomState.FormatElapsedSeconds(18500) == "18s ago", "Seconds exact formatting");
                Assert(RoomState.FormatElapsedSeconds(135000) == "2m 15s ago", "Minutes+seconds exact formatting");
            }
            finally
            {
                if (File.Exists(histPath)) File.Delete(histPath);
                if (File.Exists(histPath + ".tmp")) File.Delete(histPath + ".tmp");
            }
        }

        static void TestReactionColors()
        {
            var panel = new System.Windows.Controls.StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(250, 243, 232))
            };
            panel.Children.Add(ReactionVisuals.CreateReactionElement(ReactionVisuals.EmojiThumbsUp, 64, false));
            panel.Children.Add(ReactionVisuals.CreateReactionElement(ReactionVisuals.EmojiThumbsDown, 64, false));
            panel.Children.Add(ReactionVisuals.CreateReactionElement(ReactionVisuals.EmojiHeart, 64, false));

            panel.Measure(new System.Windows.Size(256, 80));
            panel.Arrange(new Rect(0, 0, 192, 64));
            panel.UpdateLayout();

            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(192, 64, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(panel);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));

            string previewPath = Path.Combine(
                @"C:\Users\iampr\.gemini\antigravity\brain\9d0c0a7f-7110-4442-a47b-6ff81e28badb\scratch",
                "preview_reactions.png");
            using (var fs = File.Create(previewPath))
            {
                enc.Save(fs);
            }

            using (var bmp = new Bitmap(previewPath))
            {
                int yellow0 = 0, yellow1 = 0, red2 = 0;
                for (int y = 0; y < 64; y++)
                {
                    for (int x = 0; x < 64; x++)
                    {
                        var c = bmp.GetPixel(x, y);
                        if (c.R > 200 && c.G > 140 && c.B < 110) yellow0++;
                    }
                    for (int x = 64; x < 128; x++)
                    {
                        var c = bmp.GetPixel(x, y);
                        if (c.R > 200 && c.G > 140 && c.B < 110) yellow1++;
                    }
                    for (int x = 128; x < 192; x++)
                    {
                        var c = bmp.GetPixel(x, y);
                        if (c.R > 165 && c.G < 80 && c.B < 100) red2++;
                    }
                }
                Assert(yellow0 > 400, "Thumbs Up renders bright yellow pixels (" + yellow0 + ")");
                Assert(yellow1 > 400, "Thumbs Down renders bright yellow pixels (" + yellow1 + ")");
                Assert(red2 > 400, "Heart renders bright red pixels (" + red2 + ")");
            }
        }

        static void TestRoomStateSseParsingAndPresence()
        {
            var state = new RoomState();
            long localNow = 1000000000000L;
            state.UpdateServerClockOffset(1000000005000L, localNow); // +5s offset

            // Empty room snapshot
            state.ApplySseData("put", "{\"path\":\"/\",\"data\":null}");
            Assert(!state.IsBuddyOnline("B", localNow), "Empty room buddy offline");

            // Full snapshot with online buddy + incoming message
            long serverNow = localNow + 5000L;
            string snapshot = "{\"path\":\"/\",\"data\":{\"presence\":{\"A\":{\"online\":true,\"ts\":" + serverNow +
                "},\"B\":{\"online\":true,\"ts\":" + (serverNow - 10000) +
                "}},\"toA\":{\"id\":\"m1\",\"sender\":\"B\",\"kind\":\"text\",\"text\":\"Kya haal hai?\",\"ts\":" + serverNow + "}}}";
            state.ApplySseData("put", snapshot);

            Assert(state.IsBuddyOnline("B", localNow), "Buddy B online within 45s");
            Assert(state.GetInboxFor("A") != null && state.GetInboxFor("A").Text == "Kya haal hai?", "Inbox text parsed");
            Assert(state.FormatBuddyStatusText("B", localNow).Contains("Buddy (User B)") && state.FormatBuddyStatusText("B", localNow).Contains("Online"), "Formatted status Buddy Online");

            state.ApplySseData("put", "{\"path\":\"/presence/B/name\",\"data\":\"Ankit\"}");
            Assert(state.ResolveBuddyName("B", "") == "Ankit", "Synced Buddy name resolved from Firebase");
            Assert(state.FormatBuddyStatusText("B", "", localNow).Contains("Ankit"), "Status displays synced Buddy name");
            Assert(state.ResolveBuddyName("B", "Bhai") == "Bhai", "Local BuddyName override takes priority");

            // Stale heartbeat (>45s old) -> Offline even if online flag true
            state.ApplySseData("patch", "{\"path\":\"/presence/B\",\"data\":{\"online\":true,\"ts\":" + (serverNow - 50000) + "}}");
            Assert(!state.IsBuddyOnline("B", localNow), "Stale buddy B treated Offline");

            // Granular online=false update
            state.ApplySseData("put", "{\"path\":\"/presence/B/ts\",\"data\":" + serverNow + "}");
            Assert(state.IsBuddyOnline("B", localNow), "Fresh ts restores Online");
            Assert(!state.IsBuddyTyping("B", localNow), "Not typing initially");

            // Typing indicator active within 5.5s window, clears when 0 or expired or offline
            state.ApplySseData("put", "{\"path\":\"/presence/B/typingTs\",\"data\":" + (serverNow - 1500) + "}");
            Assert(state.IsBuddyTyping("B", localNow), "Buddy B typing within 5.5s");
            Assert(state.FormatBuddyStatusText("B", localNow).Contains("typing..."), "Formatted status shows typing...");

            state.ApplySseData("put", "{\"path\":\"/presence/B/typingTs\",\"data\":" + (serverNow - 7000) + "}");
            Assert(!state.IsBuddyTyping("B", localNow), "Stale typingTs > 5.5s auto-expires");

            state.ApplySseData("put", "{\"path\":\"/presence/B/typingTs\",\"data\":" + serverNow + "}");
            Assert(state.IsBuddyTyping("B", localNow), "Fresh typingTs active again");
            state.ApplySseData("put", "{\"path\":\"/presence/B/typingTs\",\"data\":0}");
            Assert(!state.IsBuddyTyping("B", localNow), "typingTs=0 clears typing indicator");

            state.ApplySseData("put", "{\"path\":\"/presence/B/typingTs\",\"data\":" + serverNow + "}");
            state.ApplySseData("put", "{\"path\":\"/presence/B/online\",\"data\":false}");
            Assert(!state.IsBuddyOnline("B", localNow), "Explicit online=false immediate Offline");
            Assert(!state.IsBuddyTyping("B", localNow), "Offline buddy never shows typing");

            // Reaction burst incoming ("abc:4")
            state.ApplySseData("put", "{\"path\":\"/toA\",\"data\":{\"id\":\"msgburst:4\",\"sender\":\"B\",\"kind\":\"reaction\",\"reaction\":\"\\u2764\\uFE0F\",\"ts\":" + serverNow + "}}");
            Assert(state.GetInboxFor("A").Kind == "reaction", "Reaction kind parsed");
            Assert(state.GetInboxFor("A").BurstCount == 4, "BurstCount parsed as 4");
            Assert(state.GetInboxFor("A").DisplaySummary == "\u2764\uFE0F \u00D74", "DisplaySummary shows x4");

            // Single & ping detection
            state.ApplySseData("put", "{\"path\":\"/toA\",\"data\":{\"id\":\"ping-0123456789abcdef\",\"sender\":\"B\",\"kind\":\"reaction\",\"reaction\":\"\\uD83D\\uDD14\",\"ts\":" + serverNow + "}}");
            Assert(state.GetInboxFor("A").IsPing, "Ping id detected via IsPing");

            // Reaction single & burst clamp
            state.ApplySseData("put", "{\"path\":\"/toA\",\"data\":{\"id\":\"m2\",\"sender\":\"B\",\"kind\":\"reaction\",\"reaction\":\"\\u2764\\uFE0F\",\"ts\":" + serverNow + "}}");
            Assert(!state.GetInboxFor("A").IsPing, "Normal reaction is not Ping");
            Assert(state.GetInboxFor("A").BurstCount == 1, "Single reaction BurstCount=1");
            Assert(state.GetInboxFor("A").DisplaySummary == "\u2764\uFE0F", "Heart emoji parsed");
        }

        static void TestEmojiJsonAndBuildUrls()
        {
            string url = FirebaseSyncService.BuildRoomUrl("https://demo.firebaseio.com", "my-room-1", "/toB");
            Assert(url == "https://demo.firebaseio.com/rooms/my-room-1/toB.json", "BuildRoomUrl exact");
        }

        static void TestLiveWindowsCaptureExclusionAndLayout()
        {
            var app = new Application();
            var bubble = new BubbleWindow();
            var banner = new FloatingBannerWindow();
            var reactions = new LiveReactionsWindow();
            var compose = new ComposeWindow();
            var settings = new SettingsWindow(new AppConfig());

            Assert(bubble.HasCustomBubbleImage, "Embedded image.png loaded into BubbleWindow");

            bubble.Left = 240;
            bubble.Top = 320;

            bool checkedAll = false;
            bubble.Loaded += (s, e) =>
            {
                banner.ShowIncoming(new OverlayMessage
                {
                    Id = "test1",
                    Sender = "B",
                    Kind = "text",
                    Text = "Capture exclusion test message!",
                    TimestampMs = 1
                }, bubble.GetBubbleBoundsDip(), 5, 24);

                reactions.SpawnBurst("\u2764\uFE0F", 4, bubble.GetBubbleBoundsDip());
                compose.ShowNearBubble(bubble.GetBubbleBoundsDip());
                settings.Show();

                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
                timer.Tick += async (s2, e2) =>
                {
                    timer.Stop();

                    // Verify WDA_EXCLUDEFROMCAPTURE (0x11) on every overlay window (bubble, banner, reactions, compose)
                    Window[] wins = { bubble, banner, reactions, compose };
                    foreach (Window w in wins)
                    {
                        IntPtr hwnd = new WindowInteropHelper(w).Handle;
                        uint aff = 0;
                        bool got = NativeMethods.GetWindowDisplayAffinity(hwnd, out aff);
                        Assert(got && aff == NativeMethods.WDA_EXCLUDEFROMCAPTURE,
                            "WDA_EXCLUDEFROMCAPTURE active on " + w.GetType().Name + " (got=" + got + ", aff=0x" + aff.ToString("X") + ")");
                    }
                    // SettingsWindow remains normal (not black in taskbar thumbnails / setup help)
                    uint settingsAff = 0;
                    NativeMethods.GetWindowDisplayAffinity(new WindowInteropHelper(settings).Handle, out settingsAff);
                    Assert(settingsAff == NativeMethods.WDA_NONE, "SettingsWindow stays visible in taskbar thumbnails");

                    Assert(reactions.ActiveParticleCount >= 2, "LiveReactionsWindow spawned multiple floating reaction particles (" + reactions.ActiveParticleCount + ")");

                    DpiScale dpi = System.Windows.Media.VisualTreeHelper.GetDpi(bubble);
                    int capX = (int)Math.Round(bubble.Left * dpi.DpiScaleX);
                    int capY = (int)Math.Round(bubble.Top * dpi.DpiScaleY);
                    int capW = (int)Math.Round(BubbleWindow.WindowExtent * dpi.DpiScaleX);
                    int capH = (int)Math.Round(BubbleWindow.WindowExtent * dpi.DpiScaleY);

                    settings.Left = 650;
                    settings.Top = 120;
                    compose.Hide();

                    IntPtr bHwnd = new WindowInteropHelper(bubble).Handle;
                    bool okNone = NativeMethods.SetWindowDisplayAffinity(bHwnd, NativeMethods.WDA_NONE);
                    NativeMethods.AssertTopMostNoActivate(bubble);
                    bubble.InvalidateVisual();
                    await System.Threading.Tasks.Task.Delay(350);
                    Bitmap withNone = CaptureRegion(capX, capY, capW, capH);

                    bool okExcl = NativeMethods.SetWindowDisplayAffinity(bHwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
                    bubble.InvalidateVisual();
                    await System.Threading.Tasks.Task.Delay(350);
                    Bitmap withExcluded = CaptureRegion(capX, capY, capW, capH);

                    var centerNone = withNone.GetPixel(capW / 2, capH / 2);
                    var centerExcl = withExcluded.GetPixel(capW / 2, capH / 2);
                    int diffCount = CountDifferingPixels(withNone, withExcluded);
                    withNone.Dispose();
                    withExcluded.Dispose();
                    Assert(diffCount > 100, "BitBlt detected image.png bubble when WDA_NONE and excluded it when WDA_EXCLUDEFROMCAPTURE (diffPixels=" + diffCount + ", okNone=" + okNone + ", okExcl=" + okExcl + ", cNone=" + centerNone.ToArgb().ToString("X") + ", cExcl=" + centerExcl.ToArgb().ToString("X") + ")");

                    // Verify FloatingBannerWindow is also invisible to BitBlt capture
                    int banX = (int)Math.Round(banner.Left * dpi.DpiScaleX);
                    int banY = (int)Math.Round(banner.Top * dpi.DpiScaleY);
                    int banW = Math.Max(40, (int)Math.Round(banner.ActualWidth * dpi.DpiScaleX));
                    int banH = Math.Max(20, (int)Math.Round(banner.ActualHeight * dpi.DpiScaleY));
                    IntPtr banHwnd = new WindowInteropHelper(banner).Handle;
                    NativeMethods.SetWindowDisplayAffinity(banHwnd, NativeMethods.WDA_NONE);
                    banner.InvalidateVisual();
                    await System.Threading.Tasks.Task.Delay(300);
                    Bitmap banNone = CaptureRegion(banX, banY, banW, banH);

                    NativeMethods.SetWindowDisplayAffinity(banHwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
                    banner.InvalidateVisual();
                    await System.Threading.Tasks.Task.Delay(300);
                    Bitmap banExcl = CaptureRegion(banX, banY, banW, banH);
                    int banDiff = CountDifferingPixels(banNone, banExcl);
                    banNone.Dispose();
                    banExcl.Dispose();
                    Assert(banDiff > 50, "BitBlt detected floating banner when WDA_NONE and excluded it when WDA_EXCLUDEFROMCAPTURE (diffPixels=" + banDiff + ")");

                    // Verify LiveReactionsWindow is also invisible to BitBlt capture
                    int rX = (int)Math.Round(reactions.Left * dpi.DpiScaleX);
                    int rY = (int)Math.Round(reactions.Top * dpi.DpiScaleY);
                    int rW = (int)Math.Round(reactions.ActualWidth * dpi.DpiScaleX);
                    int rH = (int)Math.Round(reactions.ActualHeight * dpi.DpiScaleY);
                    IntPtr rHwnd = new WindowInteropHelper(reactions).Handle;
                    NativeMethods.SetWindowDisplayAffinity(rHwnd, NativeMethods.WDA_NONE);
                    await System.Threading.Tasks.Task.Delay(200);
                    Bitmap rNone = CaptureRegion(rX, rY, rW, rH);

                    NativeMethods.SetWindowDisplayAffinity(rHwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
                    await System.Threading.Tasks.Task.Delay(200);
                    Bitmap rExcl = CaptureRegion(rX, rY, rW, rH);
                    int rDiff = CountDifferingPixels(rNone, rExcl);
                    rNone.Dispose();
                    rExcl.Dispose();
                    Assert(rDiff > 30, "BitBlt detected LiveReactionsWindow when WDA_NONE and excluded it when WDA_EXCLUDEFROMCAPTURE (diffPixels=" + rDiff + ")");

                    // Verify live capture privacy toggle (HideFromCapture OFF -> WDA_NONE, ON -> WDA_EXCLUDEFROMCAPTURE)
                    NativeMethods.ApplyCaptureExclusion(bubble, false);
                    uint toggledAff = 1;
                    NativeMethods.GetWindowDisplayAffinity(new WindowInteropHelper(bubble).Handle, out toggledAff);
                    Assert(toggledAff == NativeMethods.WDA_NONE, "Live toggle turns capture hiding OFF (WDA_NONE)");
                    NativeMethods.ApplyCaptureExclusion(bubble, true);
                    NativeMethods.GetWindowDisplayAffinity(new WindowInteropHelper(bubble).Handle, out toggledAff);
                    Assert(toggledAff == NativeMethods.WDA_EXCLUDEFROMCAPTURE, "Live toggle restores capture hiding ON");

                    // Render FloatingBannerWindow fog + text preview cleanly for visual inspection
                    banner.UpdateLayout();
                    var banRoot = (FrameworkElement)banner.Content;
                    var bRtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                        Math.Max(10, (int)Math.Ceiling(banner.ActualWidth)),
                        Math.Max(10, (int)Math.Ceiling(banner.ActualHeight)),
                        96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    bRtb.Render(banRoot);
                    var bEnc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    bEnc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bRtb));
                    using (var fs = File.Create(@"C:\Users\iampr\.gemini\antigravity\brain\9d0c0a7f-7110-4442-a47b-6ff81e28badb\scratch\preview_banner.png"))
                    {
                        bEnc.Save(fs);
                    }

                    // Render ComposeWindow visual tree with 1-hour history, custom name, and bottom-right seconds timestamp
                    long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    compose.SetHistory(new List<ChatHistoryItem>
                    {
                        new ChatHistoryItem { Id = "h1", SenderRole = "A", Kind = "text", Text = "Kahan ho?", TimestampUtcMs = nowMs - 145000 },
                        new ChatHistoryItem { Id = "h2", SenderRole = "B", Kind = "text", Text = "Office me hoon, call karu?", TimestampUtcMs = nowMs - 17000 }
                    }, "A", "Ankit");
                    compose.UpdateStatus(ConnectionPhase.Connected, true, false, "Ankit  \u25CF Online");
                    compose.ShowNearBubble(bubble.GetBubbleBoundsDip());
                    compose.UpdateLayout();
                    var cRoot = (FrameworkElement)compose.Content;
                    var cRtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                        (int)Math.Ceiling(compose.ActualWidth),
                        (int)Math.Ceiling(compose.ActualHeight),
                        96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    cRtb.Render(cRoot);
                    var cEnc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    cEnc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(cRtb));
                    using (var fs = File.Create(@"C:\Users\iampr\.gemini\antigravity\brain\9d0c0a7f-7110-4442-a47b-6ff81e28badb\scratch\preview_compose.png"))
                    {
                        cEnc.Save(fs);
                    }

                    // Test Ping bounce animation runs cleanly without throwing
                    bubble.TriggerPingBounce();
                    // Verify banner flips below bubble when bubble is near top edge
                    bubble.Left = 240;
                    bubble.Top = 6;
                    banner.RepositionToAnchor(bubble.GetBubbleBoundsDip());
                    Assert(banner.Top > bubble.Top, "Banner flips below bubble near top edge (banner.Top=" + banner.Top + ")");

                    checkedAll = true;
                    settings.Close();
                    compose.Close();
                    reactions.Close();
                    banner.Close();
                    bubble.Close();
                    app.Shutdown();
                };
                timer.Start();
            };

            bubble.Show();
            app.Run();
            Assert(checkedAll, "Live WPF window suite completed");
        }

        static Bitmap CaptureRegion(int x, int y, int w, int h)
        {
            var bmp = new Bitmap(w, h);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                IntPtr hdcDest = g.GetHdc();
                IntPtr hdcSrc = GetDC(IntPtr.Zero);
                BitBlt(hdcDest, 0, 0, w, h, hdcSrc, x, y, SRCCOPY | CAPTUREBLT);
                ReleaseDC(IntPtr.Zero, hdcSrc);
                g.ReleaseHdc(hdcDest);
            }
            return bmp;
        }

        static int CountDifferingPixels(Bitmap a, Bitmap b)
        {
            int diff = 0;
            for (int y = 0; y < a.Height; y++)
            {
                for (int x = 0; x < a.Width; x++)
                {
                    if (a.GetPixel(x, y).ToArgb() != b.GetPixel(x, y).ToArgb())
                        diff++;
                }
            }
            return diff;
        }
    }
}
