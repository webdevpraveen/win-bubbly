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
        public const double FullWindowHeight = 110.0;
        private const int HotkeyId = 0x4242;

        private readonly Border _hitSurface;
        private readonly Border _hoverBridge;
        private readonly Button _pingButton;
        private readonly RotateTransform _bellRotate;
        private readonly ScaleTransform _bounceScale;
        private readonly TranslateTransform _bounceTranslate;
        private readonly Ellipse _statusDot;
        private readonly DispatcherTimer _topmostTimer;
        private readonly DispatcherTimer _hoverHideTimer;
        private readonly MenuItem _buddyMenuHeader;
        private readonly MenuItem _captureMenu;

        private bool _mouseDown;
        private bool _dragged;
        private bool _pingVisible;
        private NativeMethods.POINT _downScreenPx;
        private double _downWinLeft;
        private double _downWinTop;

        public event Action BubbleClicked;
        public event Action PingClicked;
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
            Height = FullWindowHeight;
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
                Height = FullWindowHeight,
                Background = Brushes.Transparent
            };

            // Top 78x78 slot holds the monkey bubble + status dot
            var monkeySlot = new Grid
            {
                Width = WindowExtent,
                Height = WindowExtent,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Center,
                Cursor = Cursors.Hand
            };

            _bounceScale = new ScaleTransform(1.0, 1.0);
            _bounceTranslate = new TranslateTransform(0, 0);
            var monkeyTransforms = new TransformGroup();
            monkeyTransforms.Children.Add(_bounceScale);
            monkeyTransforms.Children.Add(_bounceTranslate);

            _hitSurface = new Border
            {
                Width = 68,
                Height = 68,
                CornerRadius = new CornerRadius(34),
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = monkeyTransforms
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

            monkeySlot.Children.Add(_hitSurface);
            monkeySlot.Children.Add(_statusDot);
            root.Children.Add(monkeySlot);

            // Invisible hover bridge between monkey bottom and pink bell button so hover doesn't drop across the gap
            _hoverBridge = new Border
            {
                Width = 42,
                Height = 18,
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 66, 0, 0),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            root.Children.Add(_hoverBridge);

            // Pink circular ringing-bell ping button shown below logo on hover
            _bellRotate = new RotateTransform(0);
            var bellIcon = new System.Windows.Shapes.Path
            {
                Width = 16,
                Height = 16,
                Stretch = Stretch.Uniform,
                Fill = Brushes.White,
                RenderTransformOrigin = new Point(0.5, 0.2),
                RenderTransform = _bellRotate,
                // Ringing bell silhouette with sound waves
                Data = Geometry.Parse(
                    "M12,22C13.1,22 14,21.1 14,20H10C10,21.1 10.9,22 12,22Z " +
                    "M18,16V11C18,7.93 16.36,5.36 13.5,4.68V4C13.5,3.17 12.83,2.5 12,2.5C11.17,2.5 10.5,3.17 10.5,4V4.68C7.63,5.36 6,7.92 6,11V16L4,18V19H20V18L18,16Z " +
                    "M4.6,9.2L3.1,8.3C3.9,6.6 5.1,5.2 6.6,4.2L7.5,5.6C6.3,6.4 5.3,7.7 4.6,9.2Z " +
                    "M19.4,9.2C18.7,7.7 17.7,6.4 16.5,5.6L17.4,4.2C18.9,5.2 20.1,6.6 20.9,8.3L19.4,9.2Z")
            };

            _pingButton = new Button
            {
                Width = 30,
                Height = 30,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 4),
                ToolTip = "Ring Buddy's bubble",
                Cursor = Cursors.Hand,
                Opacity = 0,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
                Content = bellIcon,
                Style = ComposeWindow.CreateFlatRoundedButtonStyle(
                    Color.FromRgb(236, 72, 153),   // vibrant pink #EC4899
                    Color.FromRgb(244, 114, 182),  // lighter pink hover #F472B6
                    15,
                    Color.FromRgb(252, 231, 243)), // soft pink-white rim #FCE7F3
                Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(157, 23, 77),
                    BlurRadius = 8,
                    ShadowDepth = 1.5,
                    Opacity = 0.45
                }
            };
            _pingButton.Click += (s, e) =>
            {
                e.Handled = true;
                WiggleBellIcon();
                var h = PingClicked;
                if (h != null) h();
            };
            root.Children.Add(_pingButton);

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

            _hoverHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            _hoverHideTimer.Tick += (s, e) =>
            {
                _hoverHideTimer.Stop();
                if (!monkeySlot.IsMouseOver && !_pingButton.IsMouseOver && !_hoverBridge.IsMouseOver)
                {
                    AnimateScale(1.0, 140);
                    SetPingButtonVisible(false);
                }
            };

            monkeySlot.MouseEnter += (s, e) =>
            {
                _hoverHideTimer.Stop();
                AnimateScale(1.07, 120);
                if (!_mouseDown) SetPingButtonVisible(true);
            };
            monkeySlot.MouseLeave += (s, e) => _hoverHideTimer.Start();

            _hoverBridge.MouseEnter += (s, e) => _hoverHideTimer.Stop();
            _hoverBridge.MouseLeave += (s, e) => _hoverHideTimer.Start();

            _pingButton.MouseEnter += (s, e) => _hoverHideTimer.Stop();
            _pingButton.MouseLeave += (s, e) => _hoverHideTimer.Start();

            monkeySlot.MouseLeftButtonDown += OnBubbleMouseDown;
            monkeySlot.MouseMove += OnBubbleMouseMove;
            monkeySlot.MouseLeftButtonUp += OnBubbleMouseUp;
            monkeySlot.LostMouseCapture += (s, e) =>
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
                else
                {
                    _hoverHideTimer.Stop();
                    SetPingButtonVisible(false);
                }
            };
            Closed += (s, e) =>
            {
                _topmostTimer.Stop();
                _hoverHideTimer.Stop();
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                    NativeMethods.UnregisterHotKey(hwnd, HotkeyId);
            };
        }

        private void SetPingButtonVisible(bool visible)
        {
            if (_pingVisible == visible) return;
            _pingVisible = visible;

            if (visible)
            {
                _hoverBridge.Visibility = Visibility.Visible;
                _hoverBridge.IsHitTestVisible = true;
                _pingButton.Visibility = Visibility.Visible;
                _pingButton.IsHitTestVisible = true;
                var fade = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(130))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                _pingButton.BeginAnimation(OpacityProperty, fade);
            }
            else
            {
                _hoverBridge.IsHitTestVisible = false;
                _hoverBridge.Visibility = Visibility.Collapsed;
                _pingButton.IsHitTestVisible = false;
                var fade = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(140));
                fade.Completed += (s, e) =>
                {
                    if (!_pingVisible)
                        _pingButton.Visibility = Visibility.Collapsed;
                };
                _pingButton.BeginAnimation(OpacityProperty, fade);
            }
        }

        private void WiggleBellIcon()
        {
            var anim = new DoubleAnimationUsingKeyFrames();
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(-20, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(60))));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(20, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(-14, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220))));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(10, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300))));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380))));
            _bellRotate.BeginAnimation(RotateTransform.AngleProperty, anim);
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
                Top = work.Bottom - FullWindowHeight - 6;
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
            Top = work.Bottom - FullWindowHeight - 6;
            var moved = BubbleMoved;
            if (moved != null) moved(GetBubbleBoundsDip());
            var done = BubbleDragFinished;
            if (done != null) done(Left, Top);
        }

        public void ClampToNearestWorkArea()
        {
            Rect work = NativeMethods.GetWorkAreaDipForWindow(this, Left + WindowExtent / 2, Top + WindowExtent / 2);
            Left = Math.Max(work.Left - 8, Math.Min(Left, work.Right - WindowExtent + 8));
            Top = Math.Max(work.Top - 8, Math.Min(Top, work.Bottom - FullWindowHeight + 4));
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
            bounce.KeyFrames.Add(new EasingDoubleKeyFrame(_hitSurface.IsMouseOver ? 1.07 : 1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300))));
            _bounceScale.BeginAnimation(ScaleTransform.ScaleXProperty, bounce);
            _bounceScale.BeginAnimation(ScaleTransform.ScaleYProperty, bounce);
        }

        public void TriggerPingBounce()
        {
            // Distinct cute jump-and-squash bounce when Buddy rings the bell
            var jump = new DoubleAnimationUsingKeyFrames();
            jump.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            jump.KeyFrames.Add(new EasingDoubleKeyFrame(-16, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(130))));
            jump.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(270))));
            jump.KeyFrames.Add(new EasingDoubleKeyFrame(-9, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(390))));
            jump.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(510))));
            jump.KeyFrames.Add(new EasingDoubleKeyFrame(-3, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(580))));
            jump.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(650))));
            _bounceTranslate.BeginAnimation(TranslateTransform.YProperty, jump);

            var scale = new DoubleAnimationUsingKeyFrames();
            scale.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            scale.KeyFrames.Add(new EasingDoubleKeyFrame(1.18, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(130))));
            scale.KeyFrames.Add(new EasingDoubleKeyFrame(0.92, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(270))));
            scale.KeyFrames.Add(new EasingDoubleKeyFrame(1.10, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(390))));
            scale.KeyFrames.Add(new EasingDoubleKeyFrame(_hitSurface.IsMouseOver ? 1.07 : 1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(650))));
            _bounceScale.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
            _bounceScale.BeginAnimation(ScaleTransform.ScaleYProperty, scale);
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
            ((UIElement)sender).CaptureMouse();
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
            {
                _dragged = true;
                SetPingButtonVisible(false);
            }

            if (_dragged)
            {
                double vLeft = SystemParameters.VirtualScreenLeft;
                double vTop = SystemParameters.VirtualScreenTop;
                double vRight = vLeft + SystemParameters.VirtualScreenWidth;
                double vBottom = vTop + SystemParameters.VirtualScreenHeight;

                Left = Math.Max(vLeft, Math.Min(_downWinLeft + dx, vRight - WindowExtent));
                Top = Math.Max(vTop, Math.Min(_downWinTop + dy, vBottom - FullWindowHeight));

                var moved = BubbleMoved;
                if (moved != null) moved(GetBubbleBoundsDip());
            }
        }

        private void OnBubbleMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_mouseDown) return;
            _mouseDown = false;
            ((UIElement)sender).ReleaseMouseCapture();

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
