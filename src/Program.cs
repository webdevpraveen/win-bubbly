using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Bubbly
{
    internal static class Program
    {
        private static string _configPath = AppConfig.DefaultConfigPath;
        private static string _profileKey = "default";
        private static bool _launchedAtStartup;
        private static AppConfig _config;
        private static FirebaseSyncService _sync;
        private static BubbleWindow _bubble;
        private static FloatingBannerWindow _banner;
        private static LiveReactionsWindow _reactions;
        private static ComposeWindow _compose;
        private static TrayService _tray;
        private static SettingsWindow _openSettings;
        private static OverlayMessage _lastReceived;
        private static long _lastReceivedUtcMs;

        [STAThread]
        public static int Main(string[] args)
        {
            NativeMethods.EnsurePerMonitorDpiAwareness();
            ParseArgs(args);

            string mutexName = @"Local\BubblyDesktopOverlay_" + _profileKey;
            string wakeEventName = @"Local\BubblyDesktopOverlay_Wake_" + _profileKey;

            bool createdNew;
            using (var mutex = new Mutex(true, mutexName, out createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        using (EventWaitHandle wake = EventWaitHandle.OpenExisting(wakeEventName))
                        {
                            wake.Set();
                        }
                    }
                    catch
                    {
                    }
                    return 0;
                }

                using (var wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, wakeEventName))
                {
                    try
                    {
                        return RunApplication(wakeEvent);
                    }
                    catch (Exception ex)
                    {
                        LogError("StartupFatal", ex);
                        try
                        {
                            MessageBox.Show(
                                "Bubbly failed to start:\n\n" + ex.Message + "\n\nLog saved to %APPDATA%\\Bubbly\\bubbly.log",
                                "Bubbly Error",
                                MessageBoxButton.OK,
                                MessageBoxImage.Error);
                        }
                        catch
                        {
                        }
                        return 1;
                    }
                }
            }
        }

        private static void ParseArgs(string[] args)
        {
            if (args == null) return;
            foreach (string raw in args)
            {
                if (string.Equals(raw, "--autostart", StringComparison.OrdinalIgnoreCase))
                {
                    _launchedAtStartup = true;
                }
                else if (raw.StartsWith("--profile=", StringComparison.OrdinalIgnoreCase))
                {
                    string p = raw.Substring("--profile=".Length).Trim();
                    if (!string.IsNullOrEmpty(p))
                    {
                        _profileKey = p;
                        _configPath = AppConfig.ProfileConfigPath(p);
                    }
                }
                else if (raw.StartsWith("--config=", StringComparison.OrdinalIgnoreCase))
                {
                    string path = raw.Substring("--config=".Length).Trim().Trim('"');
                    if (!string.IsNullOrEmpty(path))
                    {
                        _configPath = Path.GetFullPath(path);
                        _profileKey = Math.Abs(_configPath.ToLowerInvariant().GetHashCode()).ToString();
                    }
                }
            }
        }

        private static int RunApplication(EventWaitHandle wakeEvent)
        {
            var app = new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown
            };
            app.DispatcherUnhandledException += (s, e) =>
            {
                LogError("DispatcherUnhandledException", e.Exception);
                e.Handled = true;
            };
            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                LogError("UnobservedTaskException", e.Exception);
                e.SetObserved();
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                LogError("UnhandledException", e.ExceptionObject as Exception);
            };

            _config = AppConfig.Load(_configPath);
            if (_config.SetupCompleted && _config.IsConfigured && _profileKey == "default")
            {
                // Keep Windows Startup path aligned if user moved the portable .exe.
                AppConfig.SyncStartupRegistration(_config.AutoStart, GetCurrentExePath());
            }

            _sync = new FirebaseSyncService();
            _bubble = new BubbleWindow();
            _banner = new FloatingBannerWindow();
            _reactions = new LiveReactionsWindow();
            _compose = new ComposeWindow();
            _tray = new TrayService();

            _bubble.PlaceDefaultOrSaved(_config.BubbleLeft, _config.BubbleTop);

            _compose.SendTextHandler = text => _sync.SendTextAsync(text);
            _compose.SendReactionHandler = emoji => _sync.EnqueueReaction(emoji);
            _compose.IsBuddyOnlineProvider = () =>
                _sync.State.IsBuddyOnline(_config.BuddyRole, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            _compose.TypingStateChanged = isTyping =>
            {
                var unused = _sync.SetTypingAsync(isTyping);
            };
            _compose.SettingsRequested += OpenSettings;

            _bubble.BubbleClicked += OnBubbleClicked;
            _bubble.BubbleMoved += bounds =>
            {
                _banner.RepositionToAnchor(bounds);
                _reactions.RepositionToAnchor(bounds);
                _compose.PositionNearBubble(bounds);
            };
            _bubble.BubbleDragFinished += (left, top) =>
            {
                _config.BubbleLeft = left;
                _config.BubbleTop = top;
                _config.Save(_configPath);
            };
            _bubble.HotkeyTogglePressed += ToggleBubbleVisibility;
            _bubble.SettingsRequested += OpenSettings;
            _bubble.HideRequested += HideOverlay;
            _bubble.ResetPositionRequested += () => _bubble.ResetToCorner();
            _bubble.ExitRequested += () => app.Shutdown();

            _tray.OpenComposeRequested += () =>
            {
                EnsureBubbleVisible();
                _compose.ShowNearBubble(_bubble.GetBubbleBoundsDip());
            };
            _tray.ToggleVisibilityRequested += ToggleBubbleVisibility;
            _tray.ResetPositionRequested += () =>
            {
                EnsureBubbleVisible();
                _bubble.ResetToCorner();
            };
            _tray.SettingsRequested += OpenSettings;
            _tray.ExitRequested += () => app.Shutdown();

            _sync.StateChanged += () => app.Dispatcher.BeginInvoke(new Action(RefreshStatusUi));
            _sync.MessageReceived += msg => app.Dispatcher.BeginInvoke(new Action(() => OnIncomingMessage(msg)));

            var statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            statusTimer.Tick += (s, e) => RefreshStatusUi();
            statusTimer.Start();

            // Listen for second-instance wake signal.
            RegisteredWaitHandle waitReg = ThreadPool.RegisterWaitForSingleObject(
                wakeEvent,
                (state, timedOut) => app.Dispatcher.BeginInvoke(new Action(() =>
                {
                    EnsureBubbleVisible();
                    _bubble.TriggerIncomingPulse();
                    if (!_config.SetupCompleted || !_config.IsConfigured)
                        OpenSettings();
                    else
                        _compose.ShowNearBubble(_bubble.GetBubbleBoundsDip());
                })),
                null,
                -1,
                false);

            EventHandler displayHandler = (s, e) => app.Dispatcher.BeginInvoke(new Action(() =>
            {
                _bubble.ClampToNearestWorkArea();
                Rect b = _bubble.GetBubbleBoundsDip();
                _banner.RepositionToAnchor(b);
                _reactions.RepositionToAnchor(b);
                _compose.PositionNearBubble(b);
            }));

            SystemEvents.DisplaySettingsChanged += displayHandler;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.SessionEnding += OnSessionEnding;
            app.Exit += (s, e) =>
            {
                statusTimer.Stop();
                waitReg.Unregister(null);
                SystemEvents.DisplaySettingsChanged -= displayHandler;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                SystemEvents.SessionEnding -= OnSessionEnding;
                _sync.Stop(markOfflineSync: true);
                _sync.Dispose();
                _tray.Dispose();
            };

            _bubble.Show();
            if (_config.SetupCompleted && _config.IsConfigured)
                _sync.Start(_config);
            else
                _sync.Start(null);
            RefreshStatusUi();

            if ((!_config.SetupCompleted || !_config.IsConfigured) && !_launchedAtStartup)
            {
                OpenSettings();
            }

            return app.Run();
        }

        private static void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend)
                _sync.OnSystemSuspend();
            else if (e.Mode == PowerModes.Resume)
                _sync.OnSystemResume();
        }

        private static void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            if (_sync != null)
                _sync.Stop(markOfflineSync: true);
        }

        private static void OnBubbleClicked()
        {
            if (_compose.IsVisible)
            {
                _compose.Hide();
                return;
            }
            if (_compose.WasJustDeactivated)
                return;

            if (!_config.SetupCompleted || !_config.IsConfigured)
            {
                OpenSettings();
                return;
            }

            _compose.ShowNearBubble(_bubble.GetBubbleBoundsDip());
        }

        private static void OnIncomingMessage(OverlayMessage msg)
        {
            if (msg == null) return;

            _lastReceived = msg;
            _lastReceivedUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _config.LastDeliveredMsgId = msg.Id;
            try { _config.Save(_configPath); } catch { }

            if (_bubble.IsVisible)
            {
                _bubble.TriggerIncomingPulse();
                if (string.Equals(msg.Kind, "reaction", StringComparison.OrdinalIgnoreCase))
                {
                    _reactions.SpawnBurst(
                        string.IsNullOrEmpty(msg.Reaction) ? "\u2764\uFE0F" : msg.Reaction,
                        msg.BurstCount,
                        _bubble.GetBubbleBoundsDip());
                }
                else
                {
                    _banner.ShowIncoming(msg, _bubble.GetBubbleBoundsDip(), _config.AutoFadeSeconds, _config.IncomingFontSize);
                }
            }

            RefreshStatusUi();
        }

        private static void RefreshStatusUi()
        {
            if (_sync == null || _config == null) return;

            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            ConnectionPhase phase = _sync.Phase;
            bool buddyOnline = false;
            bool buddyTyping = false;
            string statusText;

            if (!_config.SetupCompleted || phase == ConnectionPhase.Unconfigured)
            {
                statusText = "Setup needed (click bubble)";
            }
            else if (phase == ConnectionPhase.AuthError)
            {
                statusText = "Firebase Rules / Auth Error";
            }
            else if (phase == ConnectionPhase.Connecting)
            {
                statusText = "Connecting to Buddy...";
            }
            else if (phase == ConnectionPhase.Reconnecting)
            {
                statusText = "Reconnecting...";
            }
            else
            {
                buddyOnline = _sync.State.IsBuddyOnline(_config.BuddyRole, nowMs);
                buddyTyping = _sync.State.IsBuddyTyping(_config.BuddyRole, nowMs);
                statusText = _sync.State.FormatBuddyStatusText(_config.BuddyRole, nowMs);
            }

            _bubble.UpdateIndicator(phase, buddyOnline, statusText);
            _compose.UpdateStatus(phase, buddyOnline, buddyTyping, statusText, _lastReceived, _lastReceivedUtcMs);
            _tray.UpdateStatus("You: User " + _config.Role + " | " + statusText, _bubble.IsVisible);
        }

        private static void ToggleBubbleVisibility()
        {
            if (_bubble.IsVisible)
                HideOverlay();
            else
                EnsureBubbleVisible();
        }

        private static void HideOverlay()
        {
            _compose.Hide();
            _banner.HideImmediately();
            _reactions.HideImmediately();
            _bubble.Hide();
            RefreshStatusUi();
        }

        private static void EnsureBubbleVisible()
        {
            if (!_bubble.IsVisible)
            {
                _bubble.Show();
                _bubble.ClampToNearestWorkArea();
            }
            NativeMethods.ApplyCaptureExclusion(_bubble);
            NativeMethods.AssertTopMostNoActivate(_bubble);
            RefreshStatusUi();
        }

        private static void OpenSettings()
        {
            if (_openSettings != null)
            {
                _openSettings.Activate();
                return;
            }

            var win = new SettingsWindow(_config);
            _openSettings = win;
            win.ConfigSaved += updated =>
            {
                _sync.Stop(markOfflineSync: true);
                _config = updated;
                _config.Save(_configPath);
                if (_profileKey == "default")
                    AppConfig.SyncStartupRegistration(_config.AutoStart, GetCurrentExePath());
                _sync.Start(_config);
                RefreshStatusUi();
            };
            win.Closed += (s, e) => _openSettings = null;
            win.Show();
            win.Activate();
        }

        private static string GetCurrentExePath()
        {
            try
            {
                return Assembly.GetExecutingAssembly().Location;
            }
            catch
            {
                return "";
            }
        }

        private static void LogError(string tag, Exception ex)
        {
            if (ex == null) return;
            try
            {
                string logDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Bubbly");
                if (!Directory.Exists(logDir))
                    Directory.CreateDirectory(logDir);
                string logFile = Path.Combine(logDir, "bubbly.log");
                File.AppendAllText(
                    logFile,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + tag + "] " + ex.ToString() + Environment.NewLine);
            }
            catch
            {
            }
        }
    }
}
