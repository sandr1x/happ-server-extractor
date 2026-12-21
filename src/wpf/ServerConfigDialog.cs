using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HappServerExtractorUI
{
    public class ConfigFieldItem
    {
        public string Label;
        public string Value;
    }

    public class ServerConfigDialog : Window
    {
        private readonly AppTheme _theme;
        private readonly string _title;
        private readonly string _subtitle;
        private readonly string _uri;
        private readonly string _rawJson;
        private readonly List<ConfigFieldItem> _fields;
        private readonly bool _isEn;
        private bool _showJson = false;
        private Border _rootBorder;

        public ServerConfigDialog(
            Window owner,
            AppTheme theme,
            string title,
            string subtitle,
            string uri,
            string rawJson,
            List<ConfigFieldItem> fields)
            : this(owner, theme, title, subtitle, uri, rawJson, fields, false)
        {
        }

        public ServerConfigDialog(
            Window owner,
            AppTheme theme,
            string title,
            string subtitle,
            string uri,
            string rawJson,
            List<ConfigFieldItem> fields,
            bool isEn)
        {
            _theme = theme;
            _isEn = isEn;
            _title = title ?? T("Конфигурация сервера", "Server Configuration");
            _subtitle = subtitle ?? "";
            _uri = uri ?? "";
            _rawJson = rawJson ?? "";
            _fields = fields ?? new List<ConfigFieldItem>();

            Title = _title;
            Width = 600;
            Height = 620;
            MinWidth = 480;
            MinHeight = 420;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResize;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            FontFamily = AppTheme.FontUi;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            if (owner != null)
            {
                Owner = owner;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                    Close();
            };

            UiFactory.UseTheme(_theme);
            BuildUI();
        }

        private string T(string ru, string en)
        {
            return _isEn ? en : ru;
        }

        private string TranslateFieldLabel(string label)
        {
            if (!_isEn || string.IsNullOrEmpty(label))
                return label;
            if (label == "Название") return "Name";
            if (label == "Подписка") return "Subscription";
            if (label == "Протокол") return "Protocol";
            if (label == "Транспорт") return "Transport";
            if (label == "Адрес") return "Address";
            if (label == "Порт") return "Port";
            if (label == "Пароль / Auth") return "Password / Auth";
            if (label == "Метод (SS)") return "Method (SS)";
            if (label == "Шифрование") return "Encryption";
            if (label == "Безопасность") return "Security";
            return label;
        }

        private void BuildUI()
        {
            _rootBorder = new Border();
            _rootBorder.Background = _theme.CardBg;
            _rootBorder.BorderBrush = _theme.CardBorder;
            _rootBorder.BorderThickness = new Thickness(1);
            _rootBorder.CornerRadius = new CornerRadius(8);
            _rootBorder.Padding = new Thickness(18, 14, 18, 14);
            _rootBorder.SnapsToDevicePixels = true;
            _rootBorder.UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(_rootBorder, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(_rootBorder, TextRenderingMode.ClearType);

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Drag header
            Border hdrWrap = new Border();
            hdrWrap.Background = Brushes.Transparent;
            hdrWrap.Cursor = Cursors.SizeAll;
            hdrWrap.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch { }
                }
            };

            DockPanel hdr = new DockPanel();
            Button closeBtn = UiFactory.MakeStyledButton(
                UiFactory.MakeIcon(UiFactory.IconWinClose, _theme.TextSecondary, 11, 1.4, false),
                Brushes.Transparent, AppTheme.B("#C93C3C"), _theme.TextSecondary, null,
                1.0, 5, new Thickness(0), 14, FontWeights.Normal, -1, false);
            closeBtn.Width = 28;
            closeBtn.Height = 28;
            closeBtn.Cursor = Cursors.Hand;
            closeBtn.Click += delegate { Close(); };
            DockPanel.SetDock(closeBtn, Dock.Right);
            hdr.Children.Add(closeBtn);

            // Mode switch: Fields / JSON
            Border modeWrap = new Border();
            modeWrap.Background = _theme.SegBg;
            modeWrap.BorderBrush = _theme.SegBorder;
            modeWrap.BorderThickness = new Thickness(1);
            modeWrap.CornerRadius = new CornerRadius(5);
            modeWrap.Padding = new Thickness(2);
            modeWrap.Margin = new Thickness(0, 0, 10, 0);
            modeWrap.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(modeWrap, Dock.Right);

            StackPanel modeSp = new StackPanel();
            modeSp.Orientation = Orientation.Horizontal;
            modeSp.Children.Add(BuildModeTab(T("Поля", "Fields"), !_showJson, delegate
            {
                _showJson = false;
                UiFactory.UseTheme(_theme);
            BuildUI();
            }));
            modeSp.Children.Add(BuildModeTab("JSON", _showJson, delegate
            {
                _showJson = true;
                UiFactory.UseTheme(_theme);
            BuildUI();
            }));
            modeWrap.Child = modeSp;
            hdr.Children.Add(modeWrap);

            StackPanel titleSp = new StackPanel();
            TextBlock tbTitle = new TextBlock();
            tbTitle.Text = _title;
            tbTitle.Foreground = _theme.TextPrimary;
            tbTitle.FontFamily = AppTheme.FontDisplay;
            tbTitle.FontSize = 15.5;
            tbTitle.FontWeight = FontWeights.Bold;
            tbTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            titleSp.Children.Add(tbTitle);

            if (!string.IsNullOrEmpty(_subtitle))
            {
                TextBlock tbSub = new TextBlock();
                tbSub.Text = _subtitle;
                tbSub.Foreground = _theme.TextSecondary;
                tbSub.FontFamily = AppTheme.FontMono;
                tbSub.FontSize = 10.8;
                tbSub.Margin = new Thickness(0, 2, 0, 0);
                titleSp.Children.Add(tbSub);
            }
            hdr.Children.Add(titleSp);
            hdrWrap.Child = hdr;
            Grid.SetRow(hdrWrap, 0);
            g.Children.Add(hdrWrap);

            // Hairline divider under header
            Border hDiv = new Border();
            hDiv.Height = 1;
            hDiv.Background = _theme.DividerBrush;
            Grid.SetRow(hDiv, 2);
            g.Children.Add(hDiv);

            // Body: Fields or raw JSON
            if (!_showJson)
            {
                ScrollViewer sv = new ScrollViewer();
                sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                sv.Resources.Add(typeof(ScrollBar), UiFactory.BuildMinimalScrollBarStyle(_theme));

                StackPanel list = new StackPanel();
                list.Margin = new Thickness(0, 0, 4, 0);

                if (!string.IsNullOrEmpty(_uri))
                {
                    list.Children.Add(BuildFieldRow(T("Ссылка (URI)", "Link (URI)"), _uri, true));
                }

                for (int i = 0; i < _fields.Count; i++)
                {
                    ConfigFieldItem item = _fields[i];
                    list.Children.Add(BuildFieldRow(TranslateFieldLabel(item.Label), item.Value, false));
                }

                sv.Content = list;
                Grid.SetRow(sv, 4);
                g.Children.Add(sv);
            }
            else
            {
                TextBox jsonBox = new TextBox();
                jsonBox.IsReadOnly = true;
                jsonBox.Text = string.IsNullOrEmpty(_rawJson) ? "{}" : _rawJson;
                jsonBox.Background = _theme.LogBodyBg;
                jsonBox.Foreground = _theme.TextPrimary;
                jsonBox.BorderBrush = _theme.CardBorder;
                jsonBox.BorderThickness = new Thickness(1);
                jsonBox.FontFamily = AppTheme.FontMono;
                jsonBox.FontSize = 11.0;
                jsonBox.Padding = new Thickness(10);
                jsonBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                jsonBox.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
                jsonBox.Resources.Add(typeof(ScrollBar), UiFactory.BuildMinimalScrollBarStyle(_theme));
                Grid.SetRow(jsonBox, 4);
                g.Children.Add(jsonBox);
            }

            // Footer buttons
            DockPanel footer = new DockPanel();
            Button okClose = UiFactory.MakeStyledButton(
                T("Закрыть", "Close"), _theme.SecondaryBtnBg, _theme.SecondaryBtnHover, _theme.SecondaryBtnFg, _theme.SecondaryBtnBorder,
                5, new Thickness(16, 7, 16, 7), 12, FontWeights.Medium);
            okClose.Click += delegate { Close(); };
            DockPanel.SetDock(okClose, Dock.Right);
            footer.Children.Add(okClose);

            StackPanel leftBtns = new StackPanel();
            leftBtns.Orientation = Orientation.Horizontal;

            string copyUriLabel = T("Копировать ссылку", "Copy Link");
            Button copyUriBtn = UiFactory.MakeStyledButton(
                copyUriLabel, _theme.AccentBtnBg, _theme.AccentBtnHover, _theme.AccentBtnFg, _theme.AccentBtnBorder,
                1.0, 5, new Thickness(16, 7, 16, 7), 12.2, FontWeights.SemiBold, _theme.IsDark ? 0.45 : 0.22, true);
            copyUriBtn.Click += delegate { CopyWithFeedback(copyUriBtn, _uri, copyUriLabel); };
            leftBtns.Children.Add(copyUriBtn);

            string copyJsonLabel = T("Копировать JSON", "Copy JSON");
            Button copyJsonBtn = UiFactory.MakeStyledButton(
                copyJsonLabel, _theme.SecondaryBtnBg, _theme.SecondaryBtnHover, _theme.SecondaryBtnFg, _theme.SecondaryBtnBorder,
                5, new Thickness(14, 7, 14, 7), 12, FontWeights.Medium);
            copyJsonBtn.Margin = new Thickness(8, 0, 0, 0);
            copyJsonBtn.Click += delegate { CopyWithFeedback(copyJsonBtn, _rawJson, copyJsonLabel); };
            leftBtns.Children.Add(copyJsonBtn);

            footer.Children.Add(leftBtns);
            Grid.SetRow(footer, 6);
            g.Children.Add(footer);

            _rootBorder.Child = g;
            Content = _rootBorder;
        }

        private Button BuildModeTab(string label, bool active, RoutedEventHandler onClick)
        {
            Button btn = UiFactory.MakeStyledButton(
                label,
                active ? _theme.SegActiveBg : _theme.SegBg,
                _theme.RowBg,
                active ? _theme.SegActiveFg : _theme.TextSecondary,
                active ? _theme.SegActiveBorder : null,
                active ? 1.35 : 1.0, 4, new Thickness(11, 4, 11, 4), 11.4,
                active ? FontWeights.SemiBold : FontWeights.Normal,
                active ? (_theme.IsDark ? 0.42 : 0.18) : -1, true);
            btn.Click += onClick;
            return btn;
        }

        private UIElement BuildFieldRow(string label, string value, bool accentBorder)
        {
            Border row = UiFactory.MakeCard(
                accentBorder ? _theme.AmberBg : _theme.LogBodyBg,
                accentBorder ? _theme.AmberBorder : _theme.RowBorder,
                6,
                new Thickness(10, 6.5, 8, 6.5));
            row.Margin = new Thickness(0, 0, 0, 6);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(136) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock lb = new TextBlock();
            lb.Text = label;
            lb.Foreground = accentBorder ? _theme.AmberFg : _theme.TextSecondary;
            lb.FontFamily = AppTheme.FontUi;
            lb.FontSize = 11.5;
            lb.FontWeight = accentBorder ? FontWeights.SemiBold : FontWeights.Medium;
            lb.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(lb, 0);
            g.Children.Add(lb);

            TextBox tb = new TextBox();
            tb.Text = value ?? "";
            tb.IsReadOnly = true;
            tb.Background = Brushes.Transparent;
            tb.Foreground = _theme.TextPrimary;
            tb.BorderThickness = new Thickness(0);
            tb.FontFamily = AppTheme.FontMono;
            tb.FontSize = 11.2;
            tb.VerticalContentAlignment = VerticalAlignment.Center;
            tb.Margin = new Thickness(6, 0, 6, 0);
            Grid.SetColumn(tb, 1);
            g.Children.Add(tb);

            Button cp = UiFactory.MakeStyledButton(
                UiFactory.MakeIcon(UiFactory.IconCopy, _theme.TextSecondary, 13, 1.45, false),
                _theme.SecondaryBtnBg, _theme.SecondaryBtnHover, _theme.TextSecondary, _theme.SecondaryBtnBorder,
                5, new Thickness(7, 5, 7, 5), 11, FontWeights.Normal);
            cp.ToolTip = _isEn ? ("Copy \"" + label + "\"") : ("Скопировать «" + label + "»");
            cp.IsEnabled = !string.IsNullOrEmpty(value);
            cp.Click += delegate
            {
                try
                {
                    Clipboard.SetText(value);
                    cp.Content = UiFactory.MakeIcon(UiFactory.IconCheck, _theme.EmeraldFg, 13, 1.8, false);
                    cp.BorderBrush = _theme.EmeraldBorder;
                    DispatcherTimer t = new DispatcherTimer();
                    t.Interval = TimeSpan.FromSeconds(1.2);
                    t.Tick += delegate
                    {
                        t.Stop();
                        cp.Content = UiFactory.MakeIcon(UiFactory.IconCopy, _theme.TextSecondary, 13, 1.45, false);
                        cp.BorderBrush = _theme.SecondaryBtnBorder;
                    };
                    t.Start();
                }
                catch { }
            };
            Grid.SetColumn(cp, 2);
            g.Children.Add(cp);

            row.Child = g;
            return row;
        }

        private void CopyWithFeedback(Button btn, string text, string originalLabel)
        {
            if (string.IsNullOrEmpty(text))
                return;
            try
            {
                Clipboard.SetText(text);
                btn.Content = T("✓ Скопировано", "✓ Copied");
                DispatcherTimer t = new DispatcherTimer();
                t.Interval = TimeSpan.FromSeconds(1.3);
                t.Tick += delegate
                {
                    t.Stop();
                    btn.Content = originalLabel;
                };
                t.Start();
            }
            catch { }
        }

        public void RenderPreviewToPng(string outPath)
        {
            FrameworkElement root = _rootBorder;
            Size sz = new Size(600, 620);
            root.Width = sz.Width;
            root.Height = sz.Height;
            root.Measure(sz);
            root.Arrange(new Rect(new Point(0, 0), sz));
            root.UpdateLayout();

            RenderTargetBitmap rtb = new RenderTargetBitmap(600, 620, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(root);

            string dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
            {
                encoder.Save(fs);
            }
        }
    }
}
