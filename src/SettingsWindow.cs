using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Bubbly
{
    internal sealed class SettingsWindow : Window
    {
        private const string FirebaseRulesJson =
@"{
  ""rules"": {
    "".read"": false,
    "".write"": false,
    ""rooms"": {
      ""$roomCode"": {
        "".read"": ""$roomCode.length >= 6"",
        "".write"": ""$roomCode.length >= 6"",
        ""presence"": {
          ""$userId"": {
            "".validate"": ""($userId === 'A' || $userId === 'B') && newData.hasChildren(['online', 'ts']) && newData.child('online').isBoolean() && newData.child('ts').isNumber()""
          }
        },
        ""toA"": {
          "".validate"": ""newData.hasChildren(['id', 'sender', 'kind', 'ts']) && newData.child('id').isString() && newData.child('id').val().length <= 64 && (newData.child('sender').val() === 'A' || newData.child('sender').val() === 'B') && (newData.child('kind').val() === 'text' || newData.child('kind').val() === 'reaction') && (!newData.child('text').exists() || (newData.child('text').isString() && newData.child('text').val().length <= 500)) && (!newData.child('reaction').exists() || (newData.child('reaction').isString() && newData.child('reaction').val().length <= 16))""
        },
        ""toB"": {
          "".validate"": ""newData.hasChildren(['id', 'sender', 'kind', 'ts']) && newData.child('id').isString() && newData.child('id').val().length <= 64 && (newData.child('sender').val() === 'A' || newData.child('sender').val() === 'B') && (newData.child('kind').val() === 'text' || newData.child('kind').val() === 'reaction') && (!newData.child('text').exists() || (newData.child('text').isString() && newData.child('text').val().length <= 500)) && (!newData.child('reaction').exists() || (newData.child('reaction').isString() && newData.child('reaction').val().length <= 16))""
        },
        ""$other"": {
          "".validate"": false
        }
      }
    }
  }
}";

        private static readonly Color BeigeBg = Color.FromRgb(250, 243, 232);
        private static readonly Color DarkEspresso = Color.FromRgb(58, 44, 33);
        private static readonly Color TaupeMuted = Color.FromRgb(118, 97, 78);
        private static readonly Color BeigeBorder = Color.FromRgb(201, 178, 150);
        private static readonly Color SecondaryBtnBg = Color.FromRgb(234, 219, 200);
        private static readonly Color SecondaryBtnHover = Color.FromRgb(220, 200, 176);
        private static readonly Color PrimaryBtnBg = Color.FromRgb(122, 86, 56);
        private static readonly Color PrimaryBtnHover = Color.FromRgb(99, 68, 43);

        private readonly RadioButton _roleARadio;
        private readonly RadioButton _roleBRadio;
        private readonly TextBox _myNameBox;
        private readonly TextBox _buddyNameBox;
        private readonly TextBox _urlBox;
        private readonly TextBox _roomBox;
        private readonly CheckBox _autoStartCheck;
        private readonly CheckBox _hideCaptureCheck;
        private readonly CheckBox _soundCheck;
        private readonly ComboBox _fadeBox;
        private readonly Button _fontMinusBtn;
        private readonly Button _fontPlusBtn;
        private readonly TextBlock _fontSizeValueText;
        private readonly TextBlock _fontPreviewText;
        private readonly TextBlock _statusText;
        private readonly Border _guidePanel;

        private readonly AppConfig _workingCopy;
        private int _selectedFontSize;
        public event Action<AppConfig> ConfigSaved;

        public SettingsWindow(AppConfig current)
        {
            _workingCopy = new AppConfig
            {
                FirebaseUrl = current.FirebaseUrl ?? "",
                RoomCode = current.RoomCode ?? "",
                Role = current.Role,
                MyName = current.MyName ?? "",
                BuddyName = current.BuddyName ?? "",
                SetupCompleted = current.SetupCompleted,
                AutoStart = current.AutoStart,
                SoundEnabled = current.SoundEnabled,
                HideFromCapture = current.HideFromCapture,
                AutoFadeSeconds = current.AutoFadeSeconds,
                IncomingFontSize = current.IncomingFontSize,
                BubbleLeft = current.BubbleLeft,
                BubbleTop = current.BubbleTop,
                LastDeliveredMsgId = current.LastDeliveredMsgId
            };
            _selectedFontSize = Math.Max(12, Math.Min(36, _workingCopy.IncomingFontSize));

            Title = "Bubbly Setup & Settings";
            Width = 510;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            Background = new SolidColorBrush(BeigeBg);
            Foreground = new SolidColorBrush(DarkEspresso);
            FontFamily = new FontFamily("Segoe UI");

            var root = new StackPanel { Margin = new Thickness(20) };

            root.Children.Add(new TextBlock
            {
                Text = "Bubbly Overlay Setup",
                FontSize = 19,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(DarkEspresso)
            });
            root.Children.Add(new TextBlock
            {
                Text = "Private 2-user overlay \u00B7 1-hr local history & live reactions",
                FontSize = 12,
                Foreground = new SolidColorBrush(TaupeMuted),
                Margin = new Thickness(0, 2, 0, 12)
            });

            // Role Selection
            root.Children.Add(CreateFieldLabel("1. Who are you on this PC?"));
            var roleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 10) };
            _roleARadio = new RadioButton
            {
                Content = "User A (My PC)",
                Foreground = new SolidColorBrush(DarkEspresso),
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 20, 0),
                IsChecked = !string.Equals(_workingCopy.Role, "B", StringComparison.OrdinalIgnoreCase)
            };
            _roleBRadio = new RadioButton
            {
                Content = "User B (Buddy PC)",
                Foreground = new SolidColorBrush(DarkEspresso),
                FontWeight = FontWeights.SemiBold,
                IsChecked = string.Equals(_workingCopy.Role, "B", StringComparison.OrdinalIgnoreCase)
            };
            roleRow.Children.Add(_roleARadio);
            roleRow.Children.Add(_roleBRadio);
            root.Children.Add(roleRow);

            // Display Names row
            var namesGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            namesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            namesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            namesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var myNamePanel = new StackPanel();
            myNamePanel.Children.Add(CreateFieldLabel("Your Name (shown to buddy)"));
            _myNameBox = CreateBeigeTextBox(_workingCopy.MyName, "e.g. Praveen");
            _myNameBox.MaxLength = 24;
            _myNameBox.Margin = new Thickness(0, 4, 0, 0);
            myNamePanel.Children.Add(_myNameBox);
            Grid.SetColumn(myNamePanel, 0);
            namesGrid.Children.Add(myNamePanel);

            var buddyNamePanel = new StackPanel();
            buddyNamePanel.Children.Add(CreateFieldLabel("Buddy Name (optional)"));
            _buddyNameBox = CreateBeigeTextBox(_workingCopy.BuddyName, "e.g. Ankit (blank = auto)");
            _buddyNameBox.MaxLength = 24;
            _buddyNameBox.Margin = new Thickness(0, 4, 0, 0);
            buddyNamePanel.Children.Add(_buddyNameBox);
            Grid.SetColumn(buddyNamePanel, 2);
            namesGrid.Children.Add(buddyNamePanel);

            root.Children.Add(namesGrid);

            // Firebase URL
            root.Children.Add(CreateFieldLabel("2. Firebase Realtime Database URL"));
            _urlBox = CreateBeigeTextBox(_workingCopy.FirebaseUrl, "https://your-project-default-rtdb.firebaseio.com");
            _urlBox.Margin = new Thickness(0, 4, 0, 10);
            root.Children.Add(_urlBox);

            // Room Code
            root.Children.Add(CreateFieldLabel("3. Shared Secret Room Code (6+ chars, same on both PCs)"));
            var roomRow = new Grid { Margin = new Thickness(0, 4, 0, 10) };
            roomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            roomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            roomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _roomBox = CreateBeigeTextBox(
                string.IsNullOrWhiteSpace(_workingCopy.RoomCode) ? AppConfig.GenerateRoomCode() : _workingCopy.RoomCode,
                "e.g. room-8x4k-9m2p");
            Grid.SetColumn(_roomBox, 0);
            roomRow.Children.Add(_roomBox);

            var genBtn = CreateSecondaryButton("Generate");
            genBtn.Margin = new Thickness(8, 0, 0, 0);
            genBtn.Click += (s, e) => _roomBox.Text = AppConfig.GenerateRoomCode();
            Grid.SetColumn(genBtn, 1);
            roomRow.Children.Add(genBtn);

            var copyPairBtn = CreateSecondaryButton("Copy for Buddy");
            copyPairBtn.Margin = new Thickness(6, 0, 0, 0);
            copyPairBtn.Click += (s, e) =>
            {
                string buddy = _roleARadio.IsChecked == true ? "User B" : "User A";
                string text =
                    "Bubbly Setup Details:\n" +
                    "Select Role: " + buddy + "\n" +
                    "Firebase URL: " + _urlBox.Text.Trim() + "\n" +
                    "Room Code: " + _roomBox.Text.Trim();
                try
                {
                    Clipboard.SetText(text);
                    ShowStatus("Buddy details copied! Send to your buddy.", Color.FromRgb(21, 128, 61));
                }
                catch
                {
                    ShowStatus("Clipboard busy \u2014 please copy fields manually.", Color.FromRgb(180, 83, 9));
                }
            };
            Grid.SetColumn(copyPairBtn, 2);
            roomRow.Children.Add(copyPairBtn);
            root.Children.Add(roomRow);

            // Auto-start and fade duration
            var optionsRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            optionsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            optionsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _autoStartCheck = new CheckBox
            {
                Content = "Start automatically with Windows & auto-connect",
                Foreground = new SolidColorBrush(DarkEspresso),
                IsChecked = _workingCopy.AutoStart,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_autoStartCheck, 0);
            optionsRow.Children.Add(_autoStartCheck);

            var fadePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            fadePanel.Children.Add(new TextBlock
            {
                Text = "Auto-fade: ",
                Foreground = new SolidColorBrush(TaupeMuted),
                VerticalAlignment = VerticalAlignment.Center
            });
            _fadeBox = new ComboBox
            {
                Width = 68,
                SelectedValuePath = "Tag",
                Foreground = new SolidColorBrush(DarkEspresso)
            };
            foreach (int sec in new[] { 5, 7, 9, 12, 15 })
            {
                var item = new ComboBoxItem { Content = sec + "s", Tag = sec, Foreground = new SolidColorBrush(DarkEspresso) };
                _fadeBox.Items.Add(item);
                if (sec == _workingCopy.AutoFadeSeconds)
                    _fadeBox.SelectedItem = item;
            }
            if (_fadeBox.SelectedItem == null) _fadeBox.SelectedIndex = 2;
            fadePanel.Children.Add(_fadeBox);
            Grid.SetColumn(fadePanel, 1);
            optionsRow.Children.Add(fadePanel);
            root.Children.Add(optionsRow);

            // Privacy & Sound toggles
            _hideCaptureCheck = new CheckBox
            {
                Content = "Hide from screenshots, recording & screen share",
                Foreground = new SolidColorBrush(DarkEspresso),
                IsChecked = _workingCopy.HideFromCapture,
                Margin = new Thickness(0, 0, 0, 6)
            };
            root.Children.Add(_hideCaptureCheck);

            _soundCheck = new CheckBox
            {
                Content = "Play subtle notification sound on incoming message",
                Foreground = new SolidColorBrush(DarkEspresso),
                IsChecked = _workingCopy.SoundEnabled,
                Margin = new Thickness(0, 0, 0, 8)
            };
            root.Children.Add(_soundCheck);

            // Incoming message font size +/- control + live sample
            var fontRow = new DockPanel { Height = 46, Margin = new Thickness(0, 0, 0, 8) };
            var fontLabel = new TextBlock
            {
                Text = "Incoming message size:",
                Foreground = new SolidColorBrush(DarkEspresso),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(fontLabel, Dock.Left);
            fontRow.Children.Add(fontLabel);

            var fontStepper = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            _fontMinusBtn = CreateStepperButton("-", "Decrease font size");
            _fontSizeValueText = new TextBlock
            {
                Width = 48,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(DarkEspresso),
                FontSize = 12.5
            };
            _fontPlusBtn = CreateStepperButton("+", "Increase font size");

            _fontMinusBtn.Click += (s, e) => AdjustFontSize(-2);
            _fontPlusBtn.Click += (s, e) => AdjustFontSize(2);

            fontStepper.Children.Add(_fontMinusBtn);
            fontStepper.Children.Add(_fontSizeValueText);
            fontStepper.Children.Add(_fontPlusBtn);
            DockPanel.SetDock(fontStepper, Dock.Left);
            fontRow.Children.Add(fontStepper);

            _fontPreviewText = new TextBlock
            {
                Text = "Hi Buddy!",
                Foreground = new SolidColorBrush(TaupeMuted),
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(10, 0, 0, 0)
            };
            fontRow.Children.Add(_fontPreviewText);
            root.Children.Add(fontRow);
            UpdateFontSizeUi();

            // Guide toggle + Copy Rules
            var guideToolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 8) };
            var toggleGuideBtn = CreateSecondaryButton("2-Min Firebase Setup Guide");
            toggleGuideBtn.Click += (s, e) =>
            {
                _guidePanel.Visibility = _guidePanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            };
            var copyRulesBtn = CreateSecondaryButton("Copy Security Rules");
            copyRulesBtn.Margin = new Thickness(8, 0, 0, 0);
            copyRulesBtn.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText(FirebaseRulesJson);
                    ShowStatus("Security rules copied! Paste in Firebase Console > Realtime Database > Rules.", Color.FromRgb(21, 128, 61));
                }
                catch
                {
                    ShowStatus("Clipboard busy \u2014 rules are in firebase-rules.json.", Color.FromRgb(180, 83, 9));
                }
            };
            guideToolbar.Children.Add(toggleGuideBtn);
            guideToolbar.Children.Add(copyRulesBtn);
            root.Children.Add(guideToolbar);

            _guidePanel = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(239, 226, 207)),
                BorderBrush = new SolidColorBrush(BeigeBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 10),
                Visibility = string.IsNullOrWhiteSpace(_workingCopy.FirebaseUrl) ? Visibility.Visible : Visibility.Collapsed
            };
            _guidePanel.Child = new TextBlock
            {
                Foreground = new SolidColorBrush(DarkEspresso),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18,
                Text =
                    "1. Open console.firebase.google.com -> Create Project (Free Spark plan, no card needed).\n" +
                    "2. Left menu: Build -> Realtime Database -> Create Database -> Start in locked mode.\n" +
                    "3. Copy your Database URL (https://...-rtdb.firebaseio.com or .firebasedatabase.app) & paste above.\n" +
                    "4. Open the 'Rules' tab -> click 'Copy Security Rules' above -> replace rules & click Publish.\n" +
                    "5. On your PC choose User A; on Buddy's PC send Bubbly.exe + click 'Copy for Buddy' & choose User B."
            };
            root.Children.Add(_guidePanel);

            _statusText = new TextBlock
            {
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 10),
                Visibility = Visibility.Collapsed
            };
            root.Children.Add(_statusText);

            // Bottom action buttons
            var btnRow = new DockPanel();
            var testBtn = CreateSecondaryButton("Test Connection");
            testBtn.Click += async (s, e) =>
            {
                testBtn.IsEnabled = false;
                ShowStatus("Testing Firebase connection...", Color.FromRgb(180, 83, 9));
                var res = await FirebaseSyncService.TestConnectionAsync(_urlBox.Text, _roomBox.Text);
                testBtn.IsEnabled = true;
                ShowStatus(res.Item2, res.Item1 ? Color.FromRgb(21, 128, 61) : Color.FromRgb(185, 28, 28));
            };
            DockPanel.SetDock(testBtn, Dock.Left);
            btnRow.Children.Add(testBtn);

            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancelBtn = CreateSecondaryButton("Cancel");
            cancelBtn.Click += (s, e) => Close();

            var saveBtn = new Button
            {
                Content = "Save & Connect",
                Padding = new Thickness(14, 7, 14, 7),
                Foreground = Brushes.White,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(8, 0, 0, 0),
                Cursor = Cursors.Hand,
                Style = ComposeWindow.CreateFlatRoundedButtonStyle(PrimaryBtnBg, PrimaryBtnHover, 8)
            };
            saveBtn.Click += OnSaveClicked;

            rightBtns.Children.Add(cancelBtn);
            rightBtns.Children.Add(saveBtn);
            btnRow.Children.Add(rightBtns);
            root.Children.Add(btnRow);

            Content = root;

            ContentRendered += (s, e) =>
            {
                Topmost = false;
                Activate();
            };
        }

        private void OnSaveClicked(object sender, RoutedEventArgs e)
        {
            string normUrl = AppConfig.NormalizeFirebaseUrl(_urlBox.Text);
            string room = (_roomBox.Text ?? "").Trim();

            if (string.IsNullOrEmpty(normUrl))
            {
                ShowStatus("Please enter a valid Firebase Realtime Database HTTPS URL.", Color.FromRgb(185, 28, 28));
                return;
            }
            if (!AppConfig.IsValidRoomCode(room))
            {
                ShowStatus("Room Code must be 6-64 characters without spaces or / . $ # [ ]", Color.FromRgb(185, 28, 28));
                return;
            }

            _workingCopy.Role = _roleBRadio.IsChecked == true ? "B" : "A";
            _workingCopy.MyName = (_myNameBox.Text ?? "").Trim();
            _workingCopy.BuddyName = (_buddyNameBox.Text ?? "").Trim();
            _workingCopy.FirebaseUrl = normUrl;
            _workingCopy.RoomCode = room;
            _workingCopy.SetupCompleted = true;
            _workingCopy.AutoStart = _autoStartCheck.IsChecked == true;
            _workingCopy.HideFromCapture = _hideCaptureCheck.IsChecked == true;
            _workingCopy.SoundEnabled = _soundCheck.IsChecked == true;
            _workingCopy.AutoFadeSeconds = _fadeBox.SelectedValue is int ? (int)_fadeBox.SelectedValue : 9;
            _workingCopy.IncomingFontSize = _selectedFontSize;

            var h = ConfigSaved;
            if (h != null) h(_workingCopy);
            Close();
        }

        private void AdjustFontSize(int delta)
        {
            _selectedFontSize = Math.Max(12, Math.Min(36, _selectedFontSize + delta));
            UpdateFontSizeUi();
        }

        private void UpdateFontSizeUi()
        {
            _fontSizeValueText.Text = _selectedFontSize + " px";
            _fontPreviewText.FontSize = _selectedFontSize;
            _fontMinusBtn.IsEnabled = _selectedFontSize > 12;
            _fontPlusBtn.IsEnabled = _selectedFontSize < 36;
        }

        private static Button CreateStepperButton(string text, string tip)
        {
            return new Button
            {
                Content = text,
                ToolTip = tip,
                Width = 28,
                Height = 26,
                Foreground = new SolidColorBrush(DarkEspresso),
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Cursor = Cursors.Hand,
                Style = ComposeWindow.CreateFlatRoundedButtonStyle(SecondaryBtnBg, SecondaryBtnHover, 6, BeigeBorder)
            };
        }

        private void ShowStatus(string text, Color color)
        {
            _statusText.Text = text;
            _statusText.Foreground = new SolidColorBrush(color);
            _statusText.Visibility = Visibility.Visible;
        }

        private static TextBlock CreateFieldLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(DarkEspresso)
            };
        }

        private static TextBox CreateBeigeTextBox(string initial, string tip)
        {
            return new TextBox
            {
                Text = initial ?? "",
                ToolTip = tip,
                Background = new SolidColorBrush(Color.FromRgb(255, 253, 249)),
                Foreground = new SolidColorBrush(DarkEspresso),
                CaretBrush = new SolidColorBrush(PrimaryBtnBg),
                BorderBrush = new SolidColorBrush(BeigeBorder),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 7, 9, 7),
                FontSize = 13
            };
        }

        private static Button CreateSecondaryButton(string text)
        {
            return new Button
            {
                Content = text,
                Padding = new Thickness(12, 7, 12, 7),
                Foreground = new SolidColorBrush(DarkEspresso),
                FontSize = 12.5,
                Cursor = Cursors.Hand,
                Style = ComposeWindow.CreateFlatRoundedButtonStyle(SecondaryBtnBg, SecondaryBtnHover, 8, BeigeBorder)
            };
        }
    }
}
