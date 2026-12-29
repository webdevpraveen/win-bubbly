using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Bubbly
{
    internal sealed class TrayService : IDisposable
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private readonly NotifyIcon _notifyIcon;
        private readonly Icon _trayIcon;
        private readonly IntPtr _rawIconHandle;
        private readonly ToolStripMenuItem _statusItem;
        private readonly ToolStripMenuItem _toggleVisibilityItem;
        private readonly ToolStripMenuItem _captureItem;

        public event Action OpenComposeRequested;
        public event Action ToggleVisibilityRequested;
        public event Action<bool> CapturePrivacyToggled;
        public event Action ResetPositionRequested;
        public event Action SettingsRequested;
        public event Action ExitRequested;

        public TrayService()
        {
            _trayIcon = CreateBubbleIcon(out _rawIconHandle);
            _statusItem = new ToolStripMenuItem("Bubbly · Starting...") { Enabled = false };
            _toggleVisibilityItem = new ToolStripMenuItem("Show / Hide Bubble (Ctrl+Alt+B)");
            _toggleVisibilityItem.Click += (s, e) => { var h = ToggleVisibilityRequested; if (h != null) h(); };

            _captureItem = new ToolStripMenuItem("Hide from Screen Share & Capture")
            {
                CheckOnClick = true,
                Checked = NativeMethods.GlobalHideFromCapture
            };
            _captureItem.Click += (s, e) =>
            {
                var h = CapturePrivacyToggled;
                if (h != null) h(_captureItem.Checked);
            };

            var openItem = new ToolStripMenuItem("Open Chat / React");
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            openItem.Click += (s, e) => { var h = OpenComposeRequested; if (h != null) h(); };

            var resetItem = new ToolStripMenuItem("Reset Bubble Position");
            resetItem.Click += (s, e) => { var h = ResetPositionRequested; if (h != null) h(); };

            var settingsItem = new ToolStripMenuItem("Settings...");
            settingsItem.Click += (s, e) => { var h = SettingsRequested; if (h != null) h(); };

            var exitItem = new ToolStripMenuItem("Exit Bubbly");
            exitItem.Click += (s, e) => { var h = ExitRequested; if (h != null) h(); };

            var menu = new ContextMenuStrip();
            menu.Items.Add(_statusItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(openItem);
            menu.Items.Add(_toggleVisibilityItem);
            menu.Items.Add(_captureItem);
            menu.Items.Add(resetItem);
            menu.Items.Add(settingsItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            _notifyIcon = new NotifyIcon
            {
                Icon = _trayIcon,
                Text = "Bubbly Overlay",
                ContextMenuStrip = menu,
                Visible = true
            };
            _notifyIcon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    var h = OpenComposeRequested;
                    if (h != null) h();
                }
            };
        }

        public void SetCapturePrivacyChecked(bool hidden)
        {
            _captureItem.Checked = hidden;
        }

        public void UpdateStatus(string statusText, bool bubbleVisible)
        {
            string safe = statusText ?? "Bubbly";
            _statusItem.Text = safe;
            _toggleVisibilityItem.Text = bubbleVisible
                ? "Hide Bubble (Ctrl+Alt+B)"
                : "Show Bubble (Ctrl+Alt+B)";
            // NotifyIcon.Text limit is 63 chars on Windows.
            _notifyIcon.Text = safe.Length > 63 ? safe.Substring(0, 60) + "..." : safe;
        }

        private static Icon CreateBubbleIcon(out IntPtr hIcon)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream stream = asm.GetManifestResourceStream("Bubbly.bubble.png"))
                {
                    if (stream != null)
                    {
                        using (var srcBmp = new Bitmap(stream))
                        using (var resized = new Bitmap(32, 32))
                        using (var g = Graphics.FromImage(resized))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            g.Clear(Color.Transparent);
                            g.DrawImage(srcBmp, 0, 0, 32, 32);
                            hIcon = resized.GetHicon();
                            return Icon.FromHandle(hIcon);
                        }
                    }
                }
            }
            catch
            {
            }

            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (var bg = new LinearGradientBrush(
                    new Rectangle(2, 2, 28, 28),
                    Color.FromArgb(255, 37, 99, 235),
                    Color.FromArgb(255, 124, 58, 237),
                    45f))
                {
                    g.FillEllipse(bg, 2, 2, 28, 28);
                }

                using (var pen = new Pen(Color.FromArgb(220, 255, 255, 255), 1.6f))
                {
                    g.DrawEllipse(pen, 2.5f, 2.5f, 27, 27);
                }

                using (var white = new SolidBrush(Color.White))
                {
                    g.FillEllipse(white, 9, 10, 14, 10);
                    g.FillPolygon(white, new[]
                    {
                        new Point(11, 18),
                        new Point(10, 23),
                        new Point(16, 19)
                    });
                }

                hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        public void Dispose()
        {
            try
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                _trayIcon.Dispose();
                if (_rawIconHandle != IntPtr.Zero)
                    DestroyIcon(_rawIconHandle);
            }
            catch
            {
            }
        }
    }
}
