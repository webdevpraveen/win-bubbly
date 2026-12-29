using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Bubbly
{
    internal sealed class FloatingBannerWindow : Window
    {
        private readonly Grid _root;
        private readonly TextBlock _reactionText;
        private readonly Grid _textContainer;
        private readonly TextBlock[] _outlineLayers;
        private readonly TextBlock _foregroundText;
        private readonly DispatcherTimer _autoHideTimer;
        private readonly ScaleTransform _scaleTransform;

        private Rect _anchorBubbleBounds = Rect.Empty;
        private bool _isShowingMessage;

        public FloatingBannerWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            IsHitTestVisible = false;

            _scaleTransform = new ScaleTransform(1.0, 1.0);
            _root = new Grid
            {
                Background = Brushes.Transparent,
                Margin = new Thickness(12),
                RenderTransformOrigin = new Point(0.5, 0.8),
                RenderTransform = _scaleTransform
            };

            // Emoji / Reaction view (no outline clones so Segoe UI Emoji renders cleanly in full color)
            _reactionText = new TextBlock
            {
                FontFamily = new FontFamily("Segoe UI Emoji"),
                FontSize = 46,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 12,
                    ShadowDepth = 1.5,
                    Opacity = 0.88
                }
            };

            // Backgroundless floating text view: 4-way crisp dark halo + white text + soft shadow
            _textContainer = new Grid
            {
                MaxWidth = 340,
                Visibility = Visibility.Collapsed,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 8,
                    ShadowDepth = 1,
                    Opacity = 0.92
                }
            };

            var offsets = new[]
            {
                new Thickness(-1.4, 0, 1.4, 0),
                new Thickness(1.4, 0, -1.4, 0),
                new Thickness(0, -1.4, 0, 1.4),
                new Thickness(0, 1.4, 0, -1.4)
            };

            _outlineLayers = new TextBlock[offsets.Length];
            for (int i = 0; i < offsets.Length; i++)
            {
                _outlineLayers[i] = CreateBannerTextBlock(new SolidColorBrush(Color.FromArgb(225, 10, 14, 24)));
                _outlineLayers[i].Margin = offsets[i];
                _textContainer.Children.Add(_outlineLayers[i]);
            }

            _foregroundText = CreateBannerTextBlock(Brushes.White);
            _textContainer.Children.Add(_foregroundText);

            _root.Children.Add(_reactionText);
            _root.Children.Add(_textContainer);
            Content = _root;

            _autoHideTimer = new DispatcherTimer();
            _autoHideTimer.Tick += (s, e) => BeginFadeOut();

            SourceInitialized += (s, e) =>
            {
                NativeMethods.ApplyOverlayStyles(this, noActivate: true, clickThrough: true);
                NativeMethods.ApplyCaptureExclusion(this);
            };

            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible)
                {
                    NativeMethods.ApplyCaptureExclusion(this);
                    NativeMethods.AssertTopMostNoActivate(this);
                }
            };
        }

        private static TextBlock CreateBannerTextBlock(Brush foreground)
        {
            return new TextBlock
            {
                FontFamily = new FontFamily("Segoe UI, Segoe UI Emoji"),
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Foreground = foreground,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                LineHeight = 24
            };
        }

        public void ShowIncoming(OverlayMessage msg, Rect bubbleBoundsDip, int durationSeconds, int fontSize = 18)
        {
            if (msg == null) return;
            _anchorBubbleBounds = bubbleBoundsDip;
            _autoHideTimer.Stop();

            bool isReaction = string.Equals(msg.Kind, "reaction", StringComparison.OrdinalIgnoreCase);
            if (isReaction)
            {
                string emoji = string.IsNullOrEmpty(msg.Reaction) ? "\u2764\uFE0F" : msg.Reaction;
                _reactionText.Text = emoji;
                _reactionText.Visibility = Visibility.Visible;
                _textContainer.Visibility = Visibility.Collapsed;
            }
            else
            {
                string text = msg.Text ?? "";
                if (string.IsNullOrWhiteSpace(text)) return;

                int clampedFont = Math.Max(12, Math.Min(36, fontSize));
                double lineH = Math.Round(clampedFont * 1.32);
                _textContainer.MaxWidth = Math.Max(340, clampedFont * 18);
                for (int i = 0; i < _outlineLayers.Length; i++)
                {
                    _outlineLayers[i].FontSize = clampedFont;
                    _outlineLayers[i].LineHeight = lineH;
                    _outlineLayers[i].Text = text;
                }
                _foregroundText.FontSize = clampedFont;
                _foregroundText.LineHeight = lineH;
                _foregroundText.Text = text;
                _textContainer.Visibility = Visibility.Visible;
                _reactionText.Visibility = Visibility.Collapsed;
            }

            // Reset opacity animation before showing.
            BeginAnimation(OpacityProperty, null);
            Opacity = 0;
            _isShowingMessage = true;

            if (!IsVisible) Show();
            UpdateLayout();
            RepositionToAnchor(bubbleBoundsDip);
            NativeMethods.ApplyCaptureExclusion(this);
            NativeMethods.AssertTopMostNoActivate(this);

            // Fade in + subtle pop animation.
            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(OpacityProperty, fadeIn);

            if (isReaction)
            {
                var pop = new DoubleAnimationUsingKeyFrames();
                pop.KeyFrames.Add(new EasingDoubleKeyFrame(0.55, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.18, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
                pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(320))));
                _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
                _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            }
            else
            {
                var pop = new DoubleAnimation(0.92, 1.0, TimeSpan.FromMilliseconds(200))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
                _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            }

            int seconds = Math.Max(3, Math.Min(60, durationSeconds));
            _autoHideTimer.Interval = TimeSpan.FromSeconds(seconds);
            _autoHideTimer.Start();
        }

        public void RepositionToAnchor(Rect bubbleBoundsDip)
        {
            _anchorBubbleBounds = bubbleBoundsDip;
            if (!IsVisible || !_isShowingMessage || bubbleBoundsDip.IsEmpty) return;

            double w = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
            double h = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;
            if (w <= 0 || h <= 0)
            {
                _root.Measure(new Size(400, 400));
                w = _root.DesiredSize.Width;
                h = _root.DesiredSize.Height;
            }

            double bubbleCenterX = bubbleBoundsDip.Left + bubbleBoundsDip.Width / 2.0;
            Rect work = NativeMethods.GetWorkAreaDipForWindow(this, bubbleCenterX, bubbleBoundsDip.Top);

            double left = bubbleCenterX - (w / 2.0);
            left = Math.Max(work.Left + 6, Math.Min(left, work.Right - w - 6));

            // Prefer right above the visible circle inside the bubble window (bubble has 10px padding).
            double top = bubbleBoundsDip.Top - h + 10;
            if (top < work.Top + 4)
            {
                // Flip below bubble when near top screen edge.
                top = bubbleBoundsDip.Bottom - 8;
            }

            Left = left;
            Top = top;
        }

        public void HideImmediately()
        {
            _autoHideTimer.Stop();
            _isShowingMessage = false;
            BeginAnimation(OpacityProperty, null);
            if (IsVisible) Hide();
        }

        private void BeginFadeOut()
        {
            _autoHideTimer.Stop();
            _isShowingMessage = false;

            var fadeOut = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(550))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
            };
            fadeOut.Completed += (s, e) =>
            {
                if (!_isShowingMessage && IsVisible)
                    Hide();
            };
            BeginAnimation(OpacityProperty, fadeOut);
        }
    }
}
