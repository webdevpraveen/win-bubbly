using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Bubbly
{
    internal sealed class ComposeWindow : Window
    {
        private const double CardWidth = 316.0;

        // Warm Light & Dark Beige Palette (90% opacity on card)
        private static readonly Color CardBgColor = Color.FromArgb(230, 250, 243, 232);       // 90% opaque warm cream beige
        private static readonly Color CardBorderColor = Color.FromRgb(201, 178, 150);         // #C9B296
        private static readonly Color PrimaryTextColor = Color.FromRgb(58, 44, 33);           // #3A2C21
        private static readonly Color MutedTextColor = Color.FromRgb(126, 105, 86);           // #7E6956
        private static readonly Color StripBgColor = Color.FromRgb(239, 226, 207);            // #EFE2CF
        private static readonly Color InputBgColor = Color.FromRgb(255, 253, 249);            // #FFFDF9
        private static readonly Color InputBorderColor = Color.FromRgb(206, 184, 157);        // #CEB89D
        private static readonly Color AccentBgColor = Color.FromRgb(122, 86, 56);             // #7A5638
        private static readonly Color AccentHoverColor = Color.FromRgb(99, 68, 43);           // #63442B
        private static readonly Color ReactionBgColor = Color.FromRgb(242, 229, 211);         // #F2E5D3
        private static readonly Color ReactionHoverColor = Color.FromRgb(229, 210, 185);      // #E5D2B9
        private static readonly Color TimestampBlueGrey = Color.FromRgb(59, 85, 110);         // #3B556E (dark slate blue)

        private readonly Ellipse _statusDot;
        private readonly TextBlock _statusLabel;
        private readonly Border _historyBox;
        private readonly ScrollViewer _historyScroll;
        private readonly StackPanel _historyStack;
        private readonly TextBox _inputBox;
        private readonly TextBlock _placeholder;
        private readonly Button _sendBtn;
        private readonly Button[] _reactionBtns;
        private readonly TextBlock _feedbackText;
        private readonly DispatcherTimer _typingIdleTimer;
        private readonly List<Tuple<TextBlock, long>> _timestampLabels = new List<Tuple<TextBlock, long>>();

        private bool _sending;
        private bool _suppressDeactivate;
        private DateTime _lastDeactivatedUtc = DateTime.MinValue;
        private string _lastBurstEmoji = "";
        private int _lastBurstCount;
        private DateTime _lastBurstUtc = DateTime.MinValue;
        private string _currentBuddyDisplay = "Buddy";
        private string _currentMyRole = "A";

        public Func<string, Task<string>> SendTextHandler { get; set; }
        public Func<string, bool> SendReactionHandler { get; set; }
        public Func<bool> IsBuddyOnlineProvider { get; set; }
        public Action<bool> TypingStateChanged { get; set; }
        public event Action<string, string, string> LocalMessageSent; // id, kind, textOrEmoji
        public event Action SettingsRequested;

        public bool WasJustDeactivated
        {
            get { return (DateTime.UtcNow - _lastDeactivatedUtc).TotalMilliseconds < 350; }
        }

        public ComposeWindow()
        {
            Width = CardWidth + 20;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;

            var card = new Border
            {
                Width = CardWidth,
                Margin = new Thickness(10),
                Padding = new Thickness(14, 12, 14, 12),
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(CardBgColor),
                BorderBrush = new SolidColorBrush(CardBorderColor),
                BorderThickness = new Thickness(1.5),
                Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(58, 42, 28),
                    BlurRadius = 16,
                    ShadowDepth = 3,
                    Opacity = 0.35
                }
            };

            var stack = new StackPanel();

            // Header row
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };

            var headerButtons = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(headerButtons, Dock.Right);

            var settingsBtn = CreateIconButton("\u2699", "Settings");
            settingsBtn.Click += (s, e) =>
            {
                _suppressDeactivate = true;
                Hide();
                _suppressDeactivate = false;
                var h = SettingsRequested;
                if (h != null) h();
            };

            var closeBtn = CreateIconButton("\u2715", "Close (Esc)");
            closeBtn.Margin = new Thickness(4, 0, 0, 0);
            closeBtn.Click += (s, e) => Hide();

            headerButtons.Children.Add(settingsBtn);
            headerButtons.Children.Add(closeBtn);
            header.Children.Add(headerButtons);

            var statusPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _statusDot = new Ellipse
            {
                Width = 9,
                Height = 9,
                Margin = new Thickness(0, 1, 7, 0),
                Fill = new SolidColorBrush(Color.FromRgb(217, 119, 6)),
                VerticalAlignment = VerticalAlignment.Center
            };
            _statusLabel = new TextBlock
            {
                Text = "Connecting...",
                Foreground = new SolidColorBrush(PrimaryTextColor),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 210
            };
            statusPanel.Children.Add(_statusDot);
            statusPanel.Children.Add(_statusLabel);
            header.Children.Add(statusPanel);
            stack.Children.Add(header);

            // Compact 1-hour message history scroll area
            _historyBox = new Border
            {
                Background = new SolidColorBrush(StripBgColor),
                BorderBrush = new SolidColorBrush(Color.FromRgb(219, 200, 174)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(6, 6, 4, 4),
                Margin = new Thickness(0, 0, 0, 10),
                Visibility = Visibility.Collapsed
            };
            _historyStack = new StackPanel();
            _historyScroll = new ScrollViewer
            {
                MaxHeight = 136,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _historyStack
            };
            _historyBox.Child = _historyScroll;
            stack.Children.Add(_historyBox);

            // Input row
            var inputGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var inputWrap = new Border
            {
                Background = new SolidColorBrush(InputBgColor),
                BorderBrush = new SolidColorBrush(InputBorderColor),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 6, 9, 6)
            };
            var boxGrid = new Grid();
            _placeholder = new TextBlock
            {
                Text = "Type message...",
                Foreground = new SolidColorBrush(MutedTextColor),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 13,
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            _inputBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(PrimaryTextColor),
                CaretBrush = new SolidColorBrush(AccentBgColor),
                FontFamily = new FontFamily("Segoe UI, Segoe UI Emoji"),
                FontSize = 13,
                MaxLength = 300,
                AcceptsReturn = false,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 72,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _typingIdleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _typingIdleTimer.Tick += (s, e) =>
            {
                _typingIdleTimer.Stop();
                NotifyTyping(false);
            };

            _inputBox.TextChanged += (s, e) =>
            {
                bool empty = string.IsNullOrEmpty(_inputBox.Text);
                _placeholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
                if (!empty && !string.IsNullOrWhiteSpace(_inputBox.Text))
                {
                    _typingIdleTimer.Stop();
                    _typingIdleTimer.Start();
                    NotifyTyping(true);
                }
                else
                {
                    _typingIdleTimer.Stop();
                    NotifyTyping(false);
                }
            };
            _inputBox.PreviewKeyDown += async (s, e) =>
            {
                if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
                {
                    e.Handled = true;
                    await SendInputAsync();
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    Hide();
                }
            };
            boxGrid.Children.Add(_placeholder);
            boxGrid.Children.Add(_inputBox);
            inputWrap.Child = boxGrid;
            Grid.SetColumn(inputWrap, 0);
            inputGrid.Children.Add(inputWrap);

            _sendBtn = new Button
            {
                Content = "\u27A4",
                ToolTip = "Send (Enter)",
                Width = 40,
                Height = 35,
                Margin = new Thickness(8, 0, 0, 0),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                FontSize = 14,
                Cursor = Cursors.Hand,
                Style = CreateFlatRoundedButtonStyle(AccentBgColor, AccentHoverColor, 10)
            };
            _sendBtn.Click += async (s, e) => await SendInputAsync();
            Grid.SetColumn(_sendBtn, 1);
            inputGrid.Children.Add(_sendBtn);

            stack.Children.Add(inputGrid);

            // 3 Full-Color Reaction buttons
            var reactionGrid = new Grid();
            for (int i = 0; i < 3; i++)
                reactionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var reactions = new[]
            {
                Tuple.Create(ReactionVisuals.EmojiThumbsUp, "Thumbs Up"),
                Tuple.Create(ReactionVisuals.EmojiThumbsDown, "Thumbs Down"),
                Tuple.Create(ReactionVisuals.EmojiHeart, "Heart")
            };

            _reactionBtns = new Button[reactions.Length];
            for (int i = 0; i < reactions.Length; i++)
            {
                string emoji = reactions[i].Item1;
                string tip = reactions[i].Item2;
                var btn = new Button
                {
                    Content = ReactionVisuals.CreateReactionElement(emoji, 24, withDropShadow: false),
                    ToolTip = tip,
                    Height = 40,
                    Margin = i == 0 ? new Thickness(0, 0, 4, 0) : (i == 2 ? new Thickness(4, 0, 0, 0) : new Thickness(2, 0, 2, 0)),
                    Cursor = Cursors.Hand,
                    Style = CreateFlatRoundedButtonStyle(ReactionBgColor, ReactionHoverColor, 10, CardBorderColor)
                };
                btn.Click += (s, e) => TriggerReaction(emoji);
                Grid.SetColumn(btn, i);
                reactionGrid.Children.Add(btn);
                _reactionBtns[i] = btn;
            }
            stack.Children.Add(reactionGrid);

            _feedbackText = new TextBlock
            {
                Foreground = new SolidColorBrush(MutedTextColor),
                FontFamily = new FontFamily("Segoe UI, Segoe UI Emoji"),
                FontSize = 11.5,
                Margin = new Thickness(2, 8, 2, 0),
                Visibility = Visibility.Collapsed
            };
            stack.Children.Add(_feedbackText);

            card.Child = stack;
            Content = card;

            SourceInitialized += (s, e) =>
            {
                NativeMethods.ApplyOverlayStyles(this, noActivate: false, clickThrough: false);
                NativeMethods.ApplyCaptureExclusion(this);
            };
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible)
                {
                    NativeMethods.ApplyCaptureExclusion(this);
                }
                else
                {
                    _typingIdleTimer.Stop();
                    NotifyTyping(false);
                }
            };
            Deactivated += (s, e) =>
            {
                if (!_suppressDeactivate && IsVisible)
                {
                    _lastDeactivatedUtc = DateTime.UtcNow;
                    Hide();
                }
            };
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    Hide();
                }
            };
        }

        public void ShowNearBubble(Rect bubbleBoundsDip)
        {
            _feedbackText.Visibility = Visibility.Collapsed;
            _lastBurstCount = 0;
            _lastBurstEmoji = "";
            RefreshTimestamps(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            Show();
            UpdateLayout();
            _historyScroll.ScrollToEnd();
            PositionNearBubble(bubbleBoundsDip);
            NativeMethods.ApplyCaptureExclusion(this);
            Activate();
            _inputBox.Focus();
            _inputBox.CaretIndex = _inputBox.Text.Length;
        }

        public void PositionNearBubble(Rect bubbleBoundsDip)
        {
            if (!IsVisible) return;

            double w = ActualWidth > 0 ? ActualWidth : CardWidth + 20;
            double h = ActualHeight > 0 ? ActualHeight : 220;
            double cx = bubbleBoundsDip.Left + bubbleBoundsDip.Width / 2.0;
            Rect work = NativeMethods.GetWorkAreaDipForWindow(this, cx, bubbleBoundsDip.Top);

            double left = cx - (w / 2.0);
            left = Math.Max(work.Left + 4, Math.Min(left, work.Right - w - 4));

            double top = bubbleBoundsDip.Top - h + 4;
            if (top < work.Top + 4)
                top = bubbleBoundsDip.Bottom - 4;
            if (top + h > work.Bottom - 4)
                top = work.Bottom - h - 4;

            Left = left;
            Top = top;
        }

        public void SetHistory(List<ChatHistoryItem> items, string myRole, string buddyDisplayName)
        {
            _currentMyRole = myRole ?? "A";
            _currentBuddyDisplay = string.IsNullOrWhiteSpace(buddyDisplayName) ? "Buddy" : buddyDisplayName;

            _historyStack.Children.Clear();
            _timestampLabels.Clear();

            if (items == null || items.Count == 0)
            {
                _historyBox.Visibility = Visibility.Collapsed;
                return;
            }

            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            for (int i = 0; i < items.Count; i++)
            {
                _historyStack.Children.Add(BuildHistoryRow(items[i], nowMs));
            }
            _historyBox.Visibility = Visibility.Visible;
            if (IsVisible)
            {
                UpdateLayout();
                _historyScroll.ScrollToEnd();
            }
        }

        private Border BuildHistoryRow(ChatHistoryItem item, long nowMs)
        {
            bool isMe = string.Equals(item.SenderRole, _currentMyRole, StringComparison.OrdinalIgnoreCase);
            string senderLabel = isMe ? "You" : _currentBuddyDisplay;

            var rowBg = isMe
                ? Color.FromRgb(229, 212, 190)   // slightly warmer dark beige for your own sent messages
                : Color.FromRgb(248, 240, 229);  // lighter cream beige for incoming buddy messages

            var card = new Border
            {
                Background = new SolidColorBrush(rowBg),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 5, 8, 4),
                Margin = new Thickness(0, 0, 2, 5)
            };

            var col = new StackPanel();
            if (string.Equals(item.Kind, "reaction", StringComparison.OrdinalIgnoreCase))
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                line.Children.Add(new TextBlock
                {
                    Text = senderLabel + ": ",
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(PrimaryTextColor),
                    VerticalAlignment = VerticalAlignment.Center
                });
                line.Children.Add(ReactionVisuals.CreateReactionElement(item.Reaction, 16, withDropShadow: false));
                if (item.BurstCount > 1)
                {
                    line.Children.Add(new TextBlock
                    {
                        Text = " \u00D7" + item.BurstCount,
                        FontSize = 11.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = new SolidColorBrush(PrimaryTextColor),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                col.Children.Add(line);
            }
            else
            {
                var tb = new TextBlock
                {
                    FontFamily = new FontFamily("Segoe UI, Segoe UI Emoji"),
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(45, 34, 25)),
                    TextWrapping = TextWrapping.Wrap
                };
                tb.Inlines.Add(new System.Windows.Documents.Run(senderLabel + ": ") { FontWeight = FontWeights.SemiBold });
                tb.Inlines.Add(new System.Windows.Documents.Run(item.Text ?? ""));
                col.Children.Add(tb);
            }

            // Small bottom-right timestamp without brackets, showing exact seconds
            var tsLabel = new TextBlock
            {
                Text = RoomState.FormatElapsedSeconds(Math.Max(0, nowMs - item.TimestampUtcMs)),
                FontSize = 9.5,
                Foreground = new SolidColorBrush(TimestampBlueGrey),
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 2, 0, 0)
            };
            _timestampLabels.Add(Tuple.Create(tsLabel, item.TimestampUtcMs));
            col.Children.Add(tsLabel);

            card.Child = col;
            return card;
        }

        private void RefreshTimestamps(long nowMs)
        {
            for (int i = 0; i < _timestampLabels.Count; i++)
            {
                _timestampLabels[i].Item1.Text = RoomState.FormatElapsedSeconds(Math.Max(0, nowMs - _timestampLabels[i].Item2));
            }
        }

        public void UpdateStatus(ConnectionPhase phase, bool buddyOnline, bool buddyTyping, string statusText)
        {
            Color dotColor;
            if (phase == ConnectionPhase.Unconfigured || phase == ConnectionPhase.AuthError)
                dotColor = Color.FromRgb(220, 38, 38);
            else if (phase == ConnectionPhase.Connecting || phase == ConnectionPhase.Reconnecting)
                dotColor = Color.FromRgb(217, 119, 6);
            else
                dotColor = buddyOnline ? Color.FromRgb(22, 163, 74) : Color.FromRgb(120, 113, 108);

            _statusDot.Fill = new SolidColorBrush(dotColor);
            _statusLabel.Text = statusText ?? "Bubbly";
            _statusLabel.Foreground = new SolidColorBrush(buddyTyping ? Color.FromRgb(161, 98, 7) : PrimaryTextColor);

            if (IsVisible)
                RefreshTimestamps(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }

        private async Task SendInputAsync()
        {
            if (_sending) return;
            string text = (_inputBox.Text ?? "").Trim();
            if (text.Length == 0) return;

            var handler = SendTextHandler;
            if (handler == null) return;

            SetSendingState(true);
            string sentMsgId = await handler(text);
            SetSendingState(false);

            if (!string.IsNullOrEmpty(sentMsgId))
            {
                _typingIdleTimer.Stop();
                NotifyTyping(false);
                _inputBox.Clear();

                var sentEvt = LocalMessageSent;
                if (sentEvt != null) sentEvt(sentMsgId, "text", text);

                bool buddyOnline = IsBuddyOnlineProvider != null && IsBuddyOnlineProvider();
                ShowFeedback(
                    buddyOnline ? "Sent \u2713" : "Sent (" + _currentBuddyDisplay + " offline \u2014 will deliver when online)",
                    Color.FromRgb(21, 128, 61));
            }
            else
            {
                ShowFeedback("Failed to send. Check connection/settings.", Color.FromRgb(185, 28, 28));
            }
        }

        private void TriggerReaction(string emoji)
        {
            var handler = SendReactionHandler;
            if (handler == null) return;

            bool ok = handler(emoji);
            if (ok)
            {
                DateTime now = DateTime.UtcNow;
                if (string.Equals(_lastBurstEmoji, emoji, StringComparison.Ordinal) &&
                    (now - _lastBurstUtc).TotalSeconds < 2.0)
                {
                    _lastBurstCount++;
                }
                else
                {
                    _lastBurstEmoji = emoji;
                    _lastBurstCount = 1;
                }
                _lastBurstUtc = now;

                bool buddyOnline = IsBuddyOnlineProvider != null && IsBuddyOnlineProvider();
                string label = emoji == ReactionVisuals.EmojiThumbsUp ? "Thumbs Up" :
                               (emoji == ReactionVisuals.EmojiThumbsDown ? "Thumbs Down" : "Heart");
                string countTag = _lastBurstCount > 1 ? " \u00D7" + _lastBurstCount : "";
                ShowFeedback(
                    buddyOnline
                        ? "Sent " + label + countTag + " \u2713"
                        : "Sent " + label + countTag + " (" + _currentBuddyDisplay + " offline)",
                    Color.FromRgb(21, 128, 61));
            }
            else
            {
                ShowFeedback("Failed to send reaction. Check settings.", Color.FromRgb(185, 28, 28));
            }
        }

        private void NotifyTyping(bool isTyping)
        {
            var h = TypingStateChanged;
            if (h != null) h(isTyping);
        }

        private void SetSendingState(bool sending)
        {
            _sending = sending;
            _sendBtn.IsEnabled = !sending;
        }

        private void ShowFeedback(string message, Color color)
        {
            _feedbackText.Text = message;
            _feedbackText.Foreground = new SolidColorBrush(color);
            _feedbackText.Visibility = Visibility.Visible;
        }

        private static Button CreateIconButton(string symbol, string tip)
        {
            return new Button
            {
                Content = symbol,
                ToolTip = tip,
                Width = 26,
                Height = 24,
                FontSize = 12,
                Foreground = new SolidColorBrush(MutedTextColor),
                Cursor = Cursors.Hand,
                Style = CreateFlatRoundedButtonStyle(Color.FromArgb(0, 0, 0, 0), Color.FromRgb(230, 214, 193), 6)
            };
        }

        public static Style CreateFlatRoundedButtonStyle(Color normalBg, Color hoverBg, double radius, Color? borderColor = null)
        {
            var style = new Style(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.Name = "bd";
            borderFactory.SetValue(Border.BackgroundProperty, new SolidColorBrush(normalBg));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            if (borderColor.HasValue)
            {
                borderFactory.SetValue(Border.BorderBrushProperty, new SolidColorBrush(borderColor.Value));
                borderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            }

            var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            cpFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cpFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(cpFactory);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = borderFactory };
            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(hoverBg), "bd"));
            template.Triggers.Add(hoverTrigger);

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.5, "bd"));
            template.Triggers.Add(disabledTrigger);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }
    }
}
