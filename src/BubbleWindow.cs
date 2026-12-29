using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Bubbly
{
    internal sealed class BubbleWindow : Window
    {
        public const double WindowExtent = 78.0;
        private const int HotkeyId = 0x4242;

        private readonly Border _hitSurface;
        private readonly ScaleTransform _bounceScale;
        private readonly Ellipse _statusDot;
        private readonly DispatcherTimer _topmostTimer;
        private readonly MenuItem _buddyMenuHeader;
        private readonly MenuItem _captureMenu;

        private bool _mouseDown;
        private bool _dragged;
        private NativeMethods.POINT _downScreenPx;
        private double _downWinLeft;
        private double _downWinTop;

        public event Action BubbleClicked;
        public event Action<Rect> BubbleMoved;
        public event Action<double, double> BubbleDragFinished;
        public event Action HotkeyTogglePressed;
        public event Action SettingsRequested;
        public event Action<bool> CapturePrivacyToggled;
        public event Action HideRequested;
        public event Action ResetPositionRequested;
        public event Action ExitRequested;

        public bool HasCustomBubbleImage { get; private set; }

        public BubbleWindow()
        {
            Width = WindowExtent;
            Height = WindowExtent;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;

            var root = new Grid
            {
                Width = WindowExtent,
                Height = WindowExtent,
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand
            };

            _bounceScale = new ScaleTransform(1.0, 1.0);
            _hitSurface = new Border
            {
                Width = 68,
                Height = 68,
                CornerRadius = new CornerRadius(34),
                // Nearly-invisible hit surface so clicking/dragging anywhere around the character is reliable.
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _bounceScale
            };

            ImageSource bubbleBmp = LoadEmbeddedBubbleImage();
            if (bubbleBmp != null)
            {
                HasCustomBubbleImage = true;
                var img = new Image
                {
                    Source = bubbleBmp,
                    Width = 66,
                    Height = 66,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Effect = new DropShadowEffect
                    {
                        Color = Colors.Black,
                        BlurRadius = 10,
                        ShadowDepth = 2,
                        Opacity = 0.45
                    }
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                _hitSurface.Child = img;
            }
            else
            {
                // Fallback vector bubble if built in isolation without embedded PNG.
                var fallback = new Border
                {
                    Width = 52,
                    Height = 52,
                    CornerRadius = new CornerRadius(26),
                    Background = new SolidColorBrush(Color.FromArgb(245, 248, 238, 223)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(181, 148, 114)),
                    BorderThickness = new Thickness(1.5)
                };
                _hitSurface.Child = fallback;
            }

            _statusDot = new Ellipse
            {
                Width = 13,
                Height = 13,
                Fill = new SolidColorBrush(Color.FromRgb(245, 158, 11)),
                Stroke = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                StrokeThickness = 2.0,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 6, 6),
                IsHitTestVisible = false
            };

            root.Children.Add(_hitSurface);
            root.Children.Add(_statusDot);
            Content = root;

            _buddyMenuHeader = new MenuItem { Header = "Buddy: Connecting...", IsEnabled = false };
            _captureMenu = new MenuItem
            {
                Header = "Hide from Screen Share & Capture",
                IsCheckable = true,
                IsChecked = NativeMethods.GlobalHideFromCapture
            };
            _captureMenu.Click += (s, e) =>
            {
                var h = CapturePrivacyToggled;
                if (h != null) h(_captureMenu.IsChecked);
            };
            var settingsMenu = new MenuItem { Header = "Settings..." };
            settingsMenu.Click += (s, e) => { var h = SettingsRequested; if (h != null) h(); };
            var hideMenu = new MenuItem { Header = "Hide Bubble (Ctrl+Alt+B)" };
            hideMenu.Click += (s, e) => { var h = HideRequested; if (h != null) h(); };
            var resetMenu = new MenuItem { Header = "Reset Position" };
            resetMenu.Click += (s, e) => { var h = ResetPositionRequested; if (h != null) h(); };
            var exitMenu = new MenuItem { Header = "Exit Bubbly" };
            exitMenu.Click += (s, e) => { var h = ExitRequested; if (h != null) h(); };

            var ctxMenu = new ContextMenu();
            ctxMenu.Items.Add(_buddyMenuHeader);
            ctxMenu.Items.Add(new Separator());
            ctxMenu.Items.Add(_captureMenu);
            ctxMenu.Items.Add(settingsMenu);
            ctxMenu.Items.Add(hideMenu);
            ctxMenu.Items.Add(resetMenu);
            ctxMenu.Items.Add(new Separator());
            ctxMenu.Items.Add(exitMenu);
            ContextMenu = ctxMenu;

            MouseEnter += (s, e) => AnimateScale(1.07, 120);
            MouseLeave += (s, e) => AnimateScale(1.0, 140);
            MouseLeftButtonDown += OnBubbleMouseDown;
            MouseMove += OnBubbleMouseMove;
            MouseLeftButtonUp += OnBubbleMouseUp;
            LostMouseCapture += (s, e) =>
            {
                _mouseDown = false;
                _dragged = false;
            };

            _topmostTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            _topmostTimer.Tick += (s, e) =>
            {
                if (IsVisible)
                    NativeMethods.AssertTopMostNoActivate(this);
            };
            _topmostTimer.Start();

            SourceInitialized += OnSourceInitialized;
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible)
                {
                    NativeMethods.ApplyCaptureExclusion(this);
                    NativeMethods.AssertTopMostNoActivate(this);
                }
            };
            Closed += (s, e) =>
            {
                _topmostTimer.Stop();
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                    NativeMethods.UnregisterHotKey(hwnd, HotkeyId);
            };
        }

        public static ImageSource LoadEmbeddedBubbleImage()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream stream = asm.GetManifestResourceStream("Bubbly.bubble.png"))
                {
                    if (stream != null)
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.StreamSource = stream;
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        bmp.Freeze();
                        return bmp;
                    }
                }
            }
            catch
            {
            }

            try
            {
                string localFile = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "image.png");
                if (File.Exists(localFile))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(localFile, UriKind.Absolute);
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
            }
            catch
            {
            }

            return null;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            NativeMethods.ApplyOverlayStyles(this, noActivate: true, clickThrough: false);
            NativeMethods.ApplyCaptureExclusion(this);

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.RegisterHotKey(
                    hwnd,
                    HotkeyId,
                    NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT,
                    NativeMethods.VK_B);

                HwndSource source = HwndSource.FromHwnd(hwnd);
                if (source != null)
                    source.AddHook(WndProc);
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
            {
                handled = true;
                var h = HotkeyTogglePressed;
                if (h != null) h();
            }
            return IntPtr.Zero;
        }

        public Rect GetBubbleBoundsDip()
        {
            return new Rect(Left, Top, WindowExtent, WindowExtent);
        }

        public void PlaceDefaultOrSaved(double savedLeft, double savedTop)
        {
            if (double.IsNaN(savedLeft) || double.IsNaN(savedTop))
            {
                NativeMethods.POINT pt;
                Rect work = SystemParameters.WorkArea;
                if (NativeMethods.GetCursorPos(out pt))
                {
                    DpiScale dpi = VisualTreeHelper.GetDpi(this);
                    work = NativeMethods.GetWorkAreaDipForWindow(
                        this,
                        pt.X / dpi.DpiScaleX,
                        pt.Y / dpi.DpiScaleY);
                }
                Left = work.Right - WindowExtent - 18;
                Top = work.Bottom - WindowExtent - 24;
            }
            else
            {
                Left = savedLeft;
                Top = savedTop;
                ClampToNearestWorkArea();
            }
        }

        public void ResetToCorner()
        {
            Rect work = SystemParameters.WorkArea;
            Left = work.Right - WindowExtent - 18;
            Top = work.Bottom - WindowExtent - 24;
            var moved = BubbleMoved;
            if (moved != null) moved(GetBubbleBoundsDip());
            var done = BubbleDragFinished;
            if (done != null) done(Left, Top);
        }

        public void ClampToNearestWorkArea()
        {
            Rect work = NativeMethods.GetWorkAreaDipForWindow(this, Left + WindowExtent / 2, Top + WindowExtent / 2);
            Left = Math.Max(work.Left - 8, Math.Min(Left, work.Right - WindowExtent + 8));
            Top = Math.Max(work.Top - 8, Math.Min(Top, work.Bottom - WindowExtent + 8));
        }

        public void SetCapturePrivacyChecked(bool hidden)
        {
            _captureMenu.IsChecked = hidden;
        }

        public void UpdateIndicator(ConnectionPhase phase, bool buddyOnline, string statusText)
        {
            Color dotColor;
            if (phase == ConnectionPhase.Unconfigured || phase == ConnectionPhase.AuthError)
            {
                dotColor = Color.FromRgb(239, 68, 68);
            }
            else if (phase == ConnectionPhase.Connecting || phase == ConnectionPhase.Reconnecting)
            {
                dotColor = Color.FromRgb(245, 158, 11);
            }
            else
            {
                dotColor = buddyOnline
                    ? Color.FromRgb(34, 197, 94)
                    : Color.FromRgb(100, 116, 139);
            }

            _statusDot.Fill = new SolidColorBrush(dotColor);
            _buddyMenuHeader.Header = statusText ?? "Bubbly";
            ToolTip = statusText ?? "Bubbly";
        }

        public void TriggerIncomingPulse()
        {
            var bounce = new DoubleAnimationUsingKeyFrames();
            bounce.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            bounce.KeyFrames.Add(new EasingDoubleKeyFrame(1.14, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(130))));
            bounce.KeyFrames.Add(new EasingDoubleKeyFrame(IsMouseOver ? 1.07 : 1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300))));
            _bounceScale.BeginAnimation(ScaleTransform.ScaleXProperty, bounce);
            _bounceScale.BeginAnimation(ScaleTransform.ScaleYProperty, bounce);
        }

        private void AnimateScale(double target, int durationMs)
        {
            var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(durationMs))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            _bounceScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
            _bounceScale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
        }

        private void OnBubbleMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            _mouseDown = true;
            _dragged = false;
            NativeMethods.GetCursorPos(out _downScreenPx);
            _downWinLeft = Left;
            _downWinTop = Top;
            CaptureMouse();
            e.Handled = true;
        }

        private void OnBubbleMouseMove(object sender, MouseEventArgs e)
        {
            if (!_mouseDown) return;

            NativeMethods.POINT curPx;
            if (!NativeMethods.GetCursorPos(out curPx)) return;

            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            double dx = (curPx.X - _downScreenPx.X) / dpi.DpiScaleX;
            double dy = (curPx.Y - _downScreenPx.Y) / dpi.DpiScaleY;

            if (!_dragged && Math.Sqrt(dx * dx + dy * dy) > 5.0)
                _dragged = true;

            if (_dragged)
            {
                double vLeft = SystemParameters.VirtualScreenLeft;
                double vTop = SystemParameters.VirtualScreenTop;
                double vRight = vLeft + SystemParameters.VirtualScreenWidth;
                double vBottom = vTop + SystemParameters.VirtualScreenHeight;

                Left = Math.Max(vLeft, Math.Min(_downWinLeft + dx, vRight - WindowExtent));
                Top = Math.Max(vTop, Math.Min(_downWinTop + dy, vBottom - WindowExtent));

                var moved = BubbleMoved;
                if (moved != null) moved(GetBubbleBoundsDip());
            }
        }

        private void OnBubbleMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_mouseDown) return;
            _mouseDown = false;
            ReleaseMouseCapture();

            if (_dragged)
            {
                ClampToNearestWorkArea();
                var moved = BubbleMoved;
                if (moved != null) moved(GetBubbleBoundsDip());
                var finished = BubbleDragFinished;
                if (finished != null) finished(Left, Top);
            }
            else
            {
                var clicked = BubbleClicked;
                if (clicked != null) clicked();
            }
        }
    }
}
