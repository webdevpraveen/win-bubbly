using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Bubbly
{
    internal static class ReactionVisuals
    {
        public const string EmojiThumbsUp = "\uD83D\uDC4D";
        public const string EmojiThumbsDown = "\uD83D\uDC4E";
        public const string EmojiHeart = "\u2764\uFE0F";

        public static UIElement CreateReactionElement(string emoji, double size, bool withDropShadow)
        {
            var viewbox = new Viewbox
            {
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform
            };

            Canvas canvas;
            if (string.Equals(emoji, EmojiThumbsUp, StringComparison.Ordinal))
                canvas = BuildThumbCanvas(pointDown: false);
            else if (string.Equals(emoji, EmojiThumbsDown, StringComparison.Ordinal))
                canvas = BuildThumbCanvas(pointDown: true);
            else if (string.Equals(emoji, EmojiHeart, StringComparison.Ordinal) ||
                     string.Equals(emoji, "\u2764", StringComparison.Ordinal))
                canvas = BuildHeartCanvas();
            else
            {
                return new TextBlock
                {
                    Text = emoji ?? "",
                    FontFamily = new FontFamily("Segoe UI Emoji"),
                    FontSize = size * 0.85
                };
            }

            if (withDropShadow)
            {
                canvas.Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 8,
                    ShadowDepth = 1.5,
                    Opacity = 0.65
                };
            }

            viewbox.Child = canvas;
            return viewbox;
        }

        private static Canvas BuildThumbCanvas(bool pointDown)
        {
            var canvas = new Canvas { Width = 64, Height = 64 };

            var yellowGrad = new LinearGradientBrush
            {
                StartPoint = new Point(0.15, 0.10),
                EndPoint = new Point(0.85, 0.90)
            };
            yellowGrad.GradientStops.Add(new GradientStop(Color.FromRgb(255, 236, 107), 0.0));
            yellowGrad.GradientStops.Add(new GradientStop(Color.FromRgb(255, 200, 44), 0.55));
            yellowGrad.GradientStops.Add(new GradientStop(Color.FromRgb(232, 152, 12), 1.0));

            var strokeBrush = new SolidColorBrush(Color.FromRgb(154, 91, 8));
            var creaseBrush = new SolidColorBrush(Color.FromRgb(176, 108, 16));

            // Wrist cuff on the left + palm & thumb silhouette in 64x64 coordinates (pointing UP).
            var thumbGeo = Geometry.Parse(
                "M 18,27 L 26,12 C 27.5,9 32.5,9 34,12.5 C 35,15.5 33.5,21 32,24 " +
                "L 47,24 C 51,24 53.5,26.8 53.5,30 C 53.5,32.2 52.3,34.1 50.5,35.2 " +
                "C 52,36.2 52.8,37.8 52.8,39.6 C 52.8,41.6 51.6,43.3 49.8,44.2 " +
                "C 50.9,45.2 51.5,46.6 51.5,48.2 C 51.5,50.1 50.2,51.8 48.2,52.6 " +
                "C 48.8,53.6 49.1,54.8 48.9,56 C 48.4,58.4 46,60 43,60 L 21,60 " +
                "C 18.5,60 17,58.4 17,56 L 17,29 C 17,28.1 17.4,27.5 18,27 Z");

            var thumbPath = new Path
            {
                Data = thumbGeo,
                Fill = yellowGrad,
                Stroke = strokeBrush,
                StrokeThickness = 2.2,
                StrokeLineJoin = PenLineJoin.Round
            };

            // Finger divider creases on right side
            var crease1 = new Path
            {
                Data = Geometry.Parse("M 41,35.2 L 50.5,35.2 M 41.5,44.2 L 49.8,44.2 M 42,52.6 L 48.2,52.6"),
                Stroke = creaseBrush,
                StrokeThickness = 1.8,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };

            // Subtle highlight on thumb tip & top knuckle
            var shine = new Path
            {
                Data = Geometry.Parse("M 27.5,14.5 C 28.2,12.5 30.2,12.5 30.8,14.2"),
                Stroke = new SolidColorBrush(Color.FromArgb(190, 255, 252, 215)),
                StrokeThickness = 2.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };

            // Small warm cuff on left
            var cuff = new Rectangle
            {
                Width = 9,
                Height = 29,
                RadiusX = 3,
                RadiusY = 3,
                Fill = new SolidColorBrush(Color.FromRgb(217, 155, 67)),
                Stroke = strokeBrush,
                StrokeThickness = 2.0
            };
            Canvas.SetLeft(cuff, 7);
            Canvas.SetTop(cuff, 30);

            var handGroup = new Canvas { Width = 64, Height = 64 };
            handGroup.Children.Add(thumbPath);
            handGroup.Children.Add(crease1);
            handGroup.Children.Add(shine);
            handGroup.Children.Add(cuff);

            if (pointDown)
            {
                handGroup.RenderTransformOrigin = new Point(0.5, 0.5);
                handGroup.RenderTransform = new ScaleTransform(1.0, -1.0);
            }

            canvas.Children.Add(handGroup);
            return canvas;
        }

        private static Canvas BuildHeartCanvas()
        {
            var canvas = new Canvas { Width = 64, Height = 64 };

            var redGrad = new LinearGradientBrush
            {
                StartPoint = new Point(0.2, 0.1),
                EndPoint = new Point(0.85, 0.92)
            };
            redGrad.GradientStops.Add(new GradientStop(Color.FromRgb(255, 92, 122), 0.0));
            redGrad.GradientStops.Add(new GradientStop(Color.FromRgb(229, 29, 68), 0.52));
            redGrad.GradientStops.Add(new GradientStop(Color.FromRgb(168, 16, 48), 1.0));

            var heartPath = new Path
            {
                Data = Geometry.Parse(
                    "M 32,56.5 C 30.5,55.5 7,40.5 7,23 C 7,14.2 13.8,8 21.8,8 " +
                    "C 26.8,8 30.4,10.6 32,13.8 C 33.6,10.6 37.2,8 42.2,8 " +
                    "C 50.2,8 57,14.2 57,23 C 57,40.5 33.5,55.5 32,56.5 Z"),
                Fill = redGrad,
                Stroke = new SolidColorBrush(Color.FromRgb(136, 14, 44)),
                StrokeThickness = 2.0,
                StrokeLineJoin = PenLineJoin.Round
            };

            // Glossy curved highlight on top-left lobe
            var shine = new Path
            {
                Data = Geometry.Parse("M 14.5,19.5 C 15.2,14.8 18.8,12.5 23,12.8"),
                Stroke = new SolidColorBrush(Color.FromArgb(200, 255, 225, 232)),
                StrokeThickness = 3.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };

            canvas.Children.Add(heartPath);
            canvas.Children.Add(shine);
            return canvas;
        }
    }
}
