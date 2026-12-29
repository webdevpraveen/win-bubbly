using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Bubbly
{
    internal sealed class LiveReactionsWindow : Window
    {
        private const double CanvasW = 180.0;
        private const double CanvasH = 300.0;

        private sealed class Particle
        {
            public FrameworkElement Element;
            public ScaleTransform Scale;
            public RotateTransform Rotate;
            public double StartMs;
            public double DurationMs;
            public double BaseX;
            public double StartY;
            public double TravelDistance;
            public double SwayAmplitude;
            public double SwayFreq;
            public double SwayPhase;
            public double MaxRotation;
            public bool FloatDownward;
        }

        private readonly Canvas _canvas;
        private readonly List<Particle> _particles = new List<Particle>();
        private readonly Queue<Tuple<string, bool>> _pendingBursts = new Queue<Tuple<string, bool>>();
        private readonly DispatcherTimer _frameTimer;
        private readonly DispatcherTimer _burstTimer;
        private readonly Random _rng = new Random();
        private readonly DateTime _epochUtc = DateTime.UtcNow;

        private Rect _anchorBubbleBounds = Rect.Empty;
        private bool _floatDownward;

        public LiveReactionsWindow()
        {
            Width = CanvasW;
            Height = CanvasH;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            IsHitTestVisible = false;

            _canvas = new Canvas
            {
                Width = CanvasW,
                Height = CanvasH,
                Background = Brushes.Transparent,
                ClipToBounds = false
            };
            Content = _canvas;

            _frameTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            _frameTimer.Tick += OnAnimationFrame;

            _burstTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(85)
            };
            _burstTimer.Tick += OnBurstTick;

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

        public int ActiveParticleCount
        {
            get { return _particles.Count; }
        }

        public void SpawnBurst(string emoji, int count, Rect bubbleBoundsDip)
        {
            if (string.IsNullOrWhiteSpace(emoji)) return;
            _anchorBubbleBounds = bubbleBoundsDip;
            int safeCount = Math.Max(1, Math.Min(25, count));

            RepositionToAnchor(bubbleBoundsDip);
            if (!IsVisible)
            {
                Show();
                NativeMethods.ApplyCaptureExclusion(this);
                NativeMethods.AssertTopMostNoActivate(this);
            }

            // Spawn first particle immediately, stagger remaining ones for smooth Instagram-Live stream.
            SpawnSingleParticle(emoji.Trim());
            for (int i = 1; i < safeCount; i++)
            {
                _pendingBursts.Enqueue(Tuple.Create(emoji.Trim(), _floatDownward));
            }
            if (_pendingBursts.Count > 0 && !_burstTimer.IsEnabled)
                _burstTimer.Start();
        }

        public void RepositionToAnchor(Rect bubbleBoundsDip)
        {
            _anchorBubbleBounds = bubbleBoundsDip;
            if (bubbleBoundsDip.IsEmpty) return;

            double cx = bubbleBoundsDip.Left + bubbleBoundsDip.Width / 2.0;
            Rect work = NativeMethods.GetWorkAreaDipForWindow(this, cx, bubbleBoundsDip.Top);

            _floatDownward = (bubbleBoundsDip.Top - work.Top) < 190.0;

            double left = cx - (CanvasW / 2.0);
            left = Math.Max(work.Left + 2, Math.Min(left, work.Right - CanvasW - 2));

            double top = _floatDownward
                ? (bubbleBoundsDip.Bottom - 26.0)
                : (bubbleBoundsDip.Top - CanvasH + 26.0);

            Left = left;
            Top = top;
        }

        public void HideImmediately()
        {
            _burstTimer.Stop();
            _pendingBursts.Clear();
            _frameTimer.Stop();
            _particles.Clear();
            _canvas.Children.Clear();
            if (IsVisible) Hide();
        }

        private void OnBurstTick(object sender, EventArgs e)
        {
            if (_pendingBursts.Count == 0)
            {
                _burstTimer.Stop();
                return;
            }
            var next = _pendingBursts.Dequeue();
            SpawnSingleParticle(next.Item1);
            if (_pendingBursts.Count == 0)
                _burstTimer.Stop();
        }

        private void SpawnSingleParticle(string emoji)
        {
            // Keep peak element count bounded for smooth performance during extreme bursts.
            if (_particles.Count >= 40)
            {
                Particle oldest = _particles[0];
                _canvas.Children.Remove(oldest.Element);
                _particles.RemoveAt(0);
            }

            var scale = new ScaleTransform(0.35, 0.35);
            var rotate = new RotateTransform(0);
            var group = new TransformGroup();
            group.Children.Add(scale);
            group.Children.Add(rotate);

            double fontSize = 30.0 + _rng.NextDouble() * 8.0;
            var element = (FrameworkElement)ReactionVisuals.CreateReactionElement(emoji, fontSize, withDropShadow: true);
            element.Opacity = 0;
            element.RenderTransformOrigin = new Point(0.5, 0.5);
            element.RenderTransform = group;

            double baseX = (CanvasW / 2.0) - (fontSize * 0.5) + (_rng.NextDouble() * 28.0 - 14.0);
            double startY = _floatDownward ? 12.0 : (CanvasH - 54.0);

            Canvas.SetLeft(element, baseX);
            Canvas.SetTop(element, startY);
            _canvas.Children.Add(element);

            _particles.Add(new Particle
            {
                Element = element,
                Scale = scale,
                Rotate = rotate,
                StartMs = (DateTime.UtcNow - _epochUtc).TotalMilliseconds,
                DurationMs = 1850.0 + _rng.NextDouble() * 550.0,
                BaseX = baseX,
                StartY = startY,
                TravelDistance = 195.0 + _rng.NextDouble() * 55.0,
                SwayAmplitude = 10.0 + _rng.NextDouble() * 14.0,
                SwayFreq = 2.4 + _rng.NextDouble() * 1.4,
                SwayPhase = _rng.NextDouble() * Math.PI * 2.0,
                MaxRotation = (_rng.NextDouble() * 2.0 - 1.0) * 14.0,
                FloatDownward = _floatDownward
            });

            if (!_frameTimer.IsEnabled)
                _frameTimer.Start();
        }

        private void OnAnimationFrame(object sender, EventArgs e)
        {
            double nowMs = (DateTime.UtcNow - _epochUtc).TotalMilliseconds;

            for (int i = _particles.Count - 1; i >= 0; i--)
            {
                Particle p = _particles[i];
                double elapsed = nowMs - p.StartMs;
                double t = elapsed / p.DurationMs;

                if (t >= 1.0)
                {
                    _canvas.Children.Remove(p.Element);
                    _particles.RemoveAt(i);
                    continue;
                }

                // Vertical rise (slight ease-out)
                double verticalEase = 1.0 - Math.Pow(1.0 - t, 1.35);
                double y = p.FloatDownward
                    ? p.StartY + (p.TravelDistance * verticalEase)
                    : p.StartY - (p.TravelDistance * verticalEase);

                // Smooth sinusoidal horizontal sway like Instagram Live
                double tSec = elapsed / 1000.0;
                double x = p.BaseX + p.SwayAmplitude * Math.Sin((p.SwayFreq * tSec) + p.SwayPhase);

                Canvas.SetLeft(p.Element, x);
                Canvas.SetTop(p.Element, y);

                // Pop scale: 0.35 -> 1.24 -> 1.0 -> 0.88
                double sc;
                if (t < 0.14)
                    sc = 0.35 + (0.89 * (t / 0.14));
                else if (t < 0.28)
                    sc = 1.24 - (0.24 * ((t - 0.14) / 0.14));
                else
                    sc = 1.0 - (0.12 * ((t - 0.28) / 0.72));

                p.Scale.ScaleX = sc;
                p.Scale.ScaleY = sc;
                p.Rotate.Angle = p.MaxRotation * Math.Sin((p.SwayFreq * tSec) + p.SwayPhase);

                // Smooth fade in & fade out near the top
                double opacity;
                if (t < 0.10)
                    opacity = t / 0.10;
                else if (t < 0.62)
                    opacity = 1.0;
                else
                {
                    double fadeT = (t - 0.62) / 0.38;
                    opacity = Math.Max(0.0, 1.0 - (fadeT * fadeT));
                }
                p.Element.Opacity = opacity;
            }

            if (_particles.Count == 0 && _pendingBursts.Count == 0)
            {
                _frameTimer.Stop();
                if (IsVisible) Hide();
            }
        }
    }
}
