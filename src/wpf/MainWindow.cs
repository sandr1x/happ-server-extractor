using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using HappServerExtractorCore;
using Microsoft.Win32;

namespace HappServerExtractorUI
{
    public class SubViewModel
    {
        public string Key;
        public string Id;
        public string Name;
        public int ServerCount;
    }

    public class ServerViewModel
    {
        public int Idx { get; set; }
        public string Name { get; set; }
        public string Subscription { get; set; }
        public string SubId { get; set; }
        public string Protocol { get; set; }
        public string Network { get; set; }
        public string ProtoLabel { get; set; }
        public string Address { get; set; }
        public int Port { get; set; }
        public string Endpoint { get; set; }
        public string Sni { get; set; }

        public bool PingChecked { get; set; }
        public bool PingAlive { get; set; }
        public int PingRttMs { get; set; }
        public string PingStatus { get; set; }
        public string PingText { get; set; }
        public Brush PingFg { get; set; }
    }

    public class MainWindow : Window
    {
        private const string AllSubKey = "__ALL__";
        private const int WM_SETTINGCHANGE = 0x001A;
        private const int WM_SETICON = 0x0080;
        private const int ICON_SMALL = 0;
        private const int ICON_BIG = 1;
        private const uint IMAGE_ICON = 1;
        private const uint LR_LOADFROMFILE = 0x00000010;
        private const int SM_CXICON = 11;
        private const int SM_CYICON = 12;
        private const int SM_CXSMICON = 49;
        private const int SM_CYSMICON = 50;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadImage(IntPtr hInst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private static readonly Regex LeadingNonAlphaNum = new Regex(@"^[^a-zA-Z0-9а-яА-ЯёЁ]+", RegexOptions.Compiled);

        private readonly string _appDir;
        private readonly bool _previewOnly;
        private readonly CoreSession _bridge;
        private AppTheme _theme;
        private string _themeMode = "system"; // system, dark, light
        private HwndSource _hwndSource;
        private bool _subscribedPrefs = false;
        private IntPtr _hIconBig = IntPtr.Zero;
        private IntPtr _hIconSmall = IntPtr.Zero;
        private bool _outputHasFiles = false;

        private string _exportMode = "v2rayn";   // v2rayn, full, json_only, clipboard_only
        private string _selectedSubKey = AllSubKey;
        private string _aliveFilter = "all";     // all, alive, dead
        private string _sortColumn = "";         // ping, name, sub, proto, endpoint
        private bool _sortAsc = true;
        private string _searchText = "";
        private bool _onlyAlive = false;
        private bool _autoCopy = true;
        private bool _logExpanded = true;
        private bool _hasPingData = false;
        private string _lang = "ru";

        private bool _happRunning = false;
        private int _happPid = 0;
        private string _outputDir = "";
        private string _logsDir = "";
        private string _appVersion = AppInfo.Version;
        private bool _busy = false;
        private bool _pinging = false;

        private double _scanElapsed = 0.0;
        private int _totalServers = 0;
        private int _pingAliveCount = 0;
        private int _pingDeadCount = 0;

        private sealed class LogEntry
        {
            public string Timestamp;
            public string Ru;
            public string En;

            public string Format(bool isEn)
            {
                return string.Format(CultureInfo.InvariantCulture, "[{0}] {1}", Timestamp, isEn ? En : Ru);
            }
        }

        private List<SubViewModel> _subscriptions = new List<SubViewModel>();
        private List<ServerViewModel> _servers = new List<ServerViewModel>();
        private List<LogEntry> _logs = new List<LogEntry>();
        private Dictionary<string, object> _settings = new Dictionary<string, object>();
        private bool _langChangedByUser = false;
        private bool _themeChangedByUser = false;
        private bool _autoCopyChangedByUser = false;
        private readonly object _saveSync = new object();
        private Task _pendingSaveTask = null;

        private Border _frameBorder;
        private Grid _rootGrid;
        private Border _toastBorder;
        private TextBlock _toastText;
        private DispatcherTimer _toastTimer;
        private ListView _serverListView;
        private TextBox _searchBox;
        private TextBlock _searchHint;
        private TextBlock _srvCountText;
        private TextBox _logBox;

        public MainWindow(string appDir, bool previewOnly)
        {
            _appDir = appDir;
            _previewOnly = previewOnly;
            AppTheme.InitFonts(_appDir);
            UiFactory.InitIcons(_appDir);
            _outputDir = System.IO.Path.Combine(_appDir, "output");
            _logsDir = System.IO.Path.Combine(_appDir, "logs");

            _settings["export_txt"] = true;
            _settings["export_json"] = true;
            _settings["export_csv"] = true;
            _settings["auto_copy_clipboard"] = true;
            _settings["txt_filename"] = "happ_servers.txt";
            _settings["json_filename"] = "happ_servers_export.json";
            _settings["csv_filename"] = "happ_servers_summary.csv";
            _settings["language"] = "ru";
            _settings["theme"] = "system";

            if (!previewOnly)
            {
                LoadStartupPrefsFromDisk();
            }

            _theme = ResolveTheme();
            _bridge = previewOnly ? null : new CoreSession(_appDir, null);

            ConfigureWindow();
            AppendLog(
                "Happ Server Extractor v" + _appVersion + " готов. Нажмите «Извлечь из Happ».",
                "Happ Server Extractor v" + _appVersion + " ready. Click \"Extract from Happ\".");
            RebuildShell();

            if (!previewOnly)
            {
                Loaded += OnWindowLoaded;
                Closing += OnWindowClosing;
            }
        }

        private void LoadStartupPrefsFromDisk()
        {
            try
            {
                Dictionary<string, object> dict = Storage.LoadSettings(_appDir);
                if (dict == null)
                    return;
                foreach (KeyValuePair<string, object> kv in dict)
                    _settings[kv.Key] = kv.Value;

                string savedLang = GetStr(dict, "language", _lang);
                if (savedLang == "ru" || savedLang == "en")
                    _lang = savedLang;

                string savedTheme = GetStr(dict, "theme", _themeMode);
                if (savedTheme == "system" || savedTheme == "dark" || savedTheme == "light")
                    _themeMode = savedTheme;

                _autoCopy = GetBool(dict, "auto_copy_clipboard", _autoCopy);
            }
            catch { }
        }

        private AppTheme ResolveTheme()
        {
            if (_themeMode == "dark")
                return AppTheme.CreateDark();
            if (_themeMode == "light")
                return AppTheme.CreateLight();
            return AppTheme.DetectWindowsDarkTheme() ? AppTheme.CreateDark() : AppTheme.CreateLight();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            if (_previewOnly)
                return;
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                _hwndSource = HwndSource.FromHwnd(hwnd);
                if (_hwndSource != null)
                    _hwndSource.AddHook(WndProc);
                if (!_subscribedPrefs)
                {
                    SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
                    _subscribedPrefs = true;
                }
                ApplyNativeTaskbarIcons(hwnd);
            }
            catch { }
        }

        private void ApplyNativeTaskbarIcons(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
                return;
            string icoPath = EmbeddedAssets.ResolveAppIconPath(_appDir);
            if (string.IsNullOrEmpty(icoPath) || !File.Exists(icoPath))
                return;
            try
            {
                int bigW = Math.Max(32, GetSystemMetrics(SM_CXICON));
                int bigH = Math.Max(32, GetSystemMetrics(SM_CYICON));
                int smW = Math.Max(16, GetSystemMetrics(SM_CXSMICON));
                int smH = Math.Max(16, GetSystemMetrics(SM_CYSMICON));

                _hIconBig = LoadImage(IntPtr.Zero, icoPath, IMAGE_ICON, bigW, bigH, LR_LOADFROMFILE);
                if (_hIconBig != IntPtr.Zero)
                    SendMessage(hwnd, WM_SETICON, new IntPtr(ICON_BIG), _hIconBig);

                _hIconSmall = LoadImage(IntPtr.Zero, icoPath, IMAGE_ICON, smW, smH, LR_LOADFROMFILE);
                if (_hIconSmall != IntPtr.Zero)
                    SendMessage(hwnd, WM_SETICON, new IntPtr(ICON_SMALL), _hIconSmall);
            }
            catch { }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_SETTINGCHANGE && _themeMode == "system")
            {
                CheckAndApplySystemThemeChange();
            }
            return IntPtr.Zero;
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (_themeMode == "system")
            {
                CheckAndApplySystemThemeChange();
            }
        }

        private void CheckAndApplySystemThemeChange()
        {
            bool sysDark = AppTheme.DetectWindowsDarkTheme();
            if (sysDark == _theme.IsDark)
                return;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (_themeMode != "system")
                    return;
                bool nowDark = AppTheme.DetectWindowsDarkTheme();
                if (nowDark != _theme.IsDark)
                {
                    _theme = nowDark ? AppTheme.CreateDark() : AppTheme.CreateLight();
                    RebuildShell();
                }
            }));
        }

        private void ConfigureWindow()
        {
            Title = "Happ Server Extractor v" + _appVersion;
            Width = 1040;
            Height = 690;
            MinWidth = 860;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;
            ResizeMode = ResizeMode.CanResize;
            Background = _theme.WindowBg;
            FontFamily = AppTheme.FontUi;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            WindowChrome chrome = new WindowChrome();
            chrome.CaptionHeight = 46;
            chrome.ResizeBorderThickness = new Thickness(6);
            chrome.CornerRadius = new CornerRadius(0);
            chrome.GlassFrameThickness = new Thickness(0);
            chrome.UseAeroCaptionButtons = false;
            WindowChrome.SetWindowChrome(this, chrome);

            try
            {
                using (Stream icoStream = EmbeddedAssets.OpenAppIconStream(_appDir))
                {
                    if (icoStream != null)
                    {
                        IconBitmapDecoder dec = new IconBitmapDecoder(icoStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                        BitmapFrame best = null;
                        for (int i = 0; i < dec.Frames.Count; i++)
                        {
                            if (best == null || dec.Frames[i].PixelWidth > best.PixelWidth)
                                best = dec.Frames[i];
                        }
                        if (best != null)
                        {
                            best.Freeze();
                            Icon = best;
                        }
                    }
                }
            }
            catch { }
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            RefreshStatusAsync();
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_subscribedPrefs)
            {
                try { SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged; } catch { }
                _subscribedPrefs = false;
            }
            if (_hwndSource != null)
            {
                try { _hwndSource.RemoveHook(WndProc); } catch { }
                _hwndSource = null;
            }
            if (_hIconBig != IntPtr.Zero)
            {
                try { DestroyIcon(_hIconBig); } catch { }
                _hIconBig = IntPtr.Zero;
            }
            if (_hIconSmall != IntPtr.Zero)
            {
                try { DestroyIcon(_hIconSmall); } catch { }
                _hIconSmall = IntPtr.Zero;
            }
            FlushPendingSettingsSave();
            if (_bridge != null)
            {
                _bridge.Dispose();
            }
        }

        public string CurrentLanguage
        {
            get { return _lang; }
        }

        public string GetEventLogText()
        {
            return FormatAllLogs();
        }

        public void SetLanguage(string langKey)
        {
            if (langKey != "ru" && langKey != "en")
                return;
            if (_lang == langKey)
                return;
            _lang = langKey;
            _langChangedByUser = true;
            _settings["language"] = _lang;
            RunSaveSettingsSilent();
            RefreshAllPingVisuals();
            RebuildShell();
        }

        public void FlushPendingSettingsSave()
        {
            Task pending;
            lock (_saveSync)
            {
                pending = _pendingSaveTask;
            }
            if (pending != null)
            {
                try { pending.Wait(2000); } catch { }
            }
        }

        private void AppendLog(string ru, string en)
        {
            LogEntry entry = new LogEntry();
            entry.Timestamp = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            entry.Ru = ru ?? "";
            entry.En = en ?? "";
            _logs.Add(entry);
            if (_logs.Count > 150)
                _logs.RemoveAt(0);
            if (_logBox != null)
            {
                _logBox.Text = FormatAllLogs();
                _logBox.ScrollToEnd();
            }
        }

        private void AppendErrorLog(string prefixRu, string prefixEn, Exception ex)
        {
            AppendLog(prefixRu + CoreError.GetRu(ex), prefixEn + CoreError.GetEn(ex));
        }

        private string FormatErrorMessage(Exception ex)
        {
            return IsEn ? CoreError.GetEn(ex) : CoreError.GetRu(ex);
        }

        private string FormatAllLogs()
        {
            if (_logs.Count == 0)
                return "";
            bool isEn = IsEn;
            string[] lines = new string[_logs.Count];
            for (int i = 0; i < _logs.Count; i++)
                lines[i] = _logs[i].Format(isEn);
            return string.Join("\r\n", lines);
        }

        private static string FormatSubLabelRu(string subName)
        {
            if (subName == "Все подписки (All)")
                return "Все подписки";
            return subName ?? "";
        }

        private static string FormatSubLabelEn(string subName)
        {
            if (subName == "Все подписки (All)")
                return "All subscriptions";
            if (subName == "Выбранные узлы")
                return "Selected nodes";
            return subName ?? "";
        }

        private void ShowToast(string msg, bool isError)
        {
            if (_toastBorder == null || _toastText == null)
                return;

            _toastText.Text = msg;
            _toastBorder.Background = isError ? _theme.RoseBg : _theme.EmeraldBg;
            _toastBorder.BorderBrush = isError ? _theme.RoseBorder : _theme.EmeraldBorder;
            _toastText.Foreground = isError ? _theme.RoseFg : _theme.EmeraldFg;
            _toastBorder.Visibility = Visibility.Visible;

            if (_toastTimer != null)
                _toastTimer.Stop();
            _toastTimer = new DispatcherTimer();
            _toastTimer.Interval = TimeSpan.FromSeconds(3.2);
            _toastTimer.Tick += delegate
            {
                _toastTimer.Stop();
                if (_toastBorder != null)
                    _toastBorder.Visibility = Visibility.Collapsed;
            };
            _toastTimer.Start();
        }

        private bool IsEn
        {
            get { return _lang == "en"; }
        }

        private string T(string ru, string en)
        {
            return IsEn ? en : ru;
        }

        private void ApplyPingVisuals(ServerViewModel s)
        {
            if (!s.PingChecked)
            {
                s.PingText = "—";
                s.PingFg = _theme.TextMuted;
            }
            else if (s.PingAlive)
            {
                s.PingText = s.PingRttMs + T(" мс", " ms");
                if (s.PingRttMs < 120)
                    s.PingFg = _theme.EmeraldFg;
                else if (s.PingRttMs < 300)
                    s.PingFg = _theme.AmberFg;
                else
                    s.PingFg = _theme.RoseFg;
            }
            else
            {
                string lbl = T("Таймаут", "Timeout");
                if (s.PingStatus == "dns_error") lbl = "DNS";
                else if (s.PingStatus == "refused") lbl = T("Отказ", "Refused");
                else if (s.PingStatus == "error") lbl = T("Ошибка", "Error");
                s.PingText = lbl;
                s.PingFg = _theme.RoseFg;
            }
        }

        private void RefreshAllPingVisuals()
        {
            for (int i = 0; i < _servers.Count; i++)
                ApplyPingVisuals(_servers[i]);
        }

        private void RebuildShell()
        {
            UiFactory.UseTheme(_theme);
            Background = _theme.WindowBg;
            RefreshAllPingVisuals();

            _rootGrid = new Grid();
            _rootGrid.Background = _theme.WindowBg;
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            UIElement topBar = BuildTopBar();
            Grid.SetRow(topBar, 0);
            _rootGrid.Children.Add(topBar);

            UIElement hero = BuildHeroPanel();
            Grid.SetRow(hero, 1);
            _rootGrid.Children.Add(hero);

            UIElement subBar = BuildSubscriptionAndPingBar();
            Grid.SetRow(subBar, 2);
            _rootGrid.Children.Add(subBar);

            UIElement table = BuildServerTableCard();
            Grid.SetRow(table, 3);
            _rootGrid.Children.Add(table);

            UIElement logPanel = BuildLogCard();
            Grid.SetRow(logPanel, 4);
            _rootGrid.Children.Add(logPanel);

            // Toast notification overlay
            _toastBorder = new Border();
            _toastBorder.CornerRadius = new CornerRadius(6);
            _toastBorder.BorderThickness = new Thickness(1);
            _toastBorder.Padding = new Thickness(14, 8, 14, 8);
            _toastBorder.HorizontalAlignment = HorizontalAlignment.Right;
            _toastBorder.VerticalAlignment = VerticalAlignment.Bottom;
            _toastBorder.Margin = new Thickness(0, 0, 20, _logExpanded ? 118 : 56);
            _toastBorder.Visibility = Visibility.Collapsed;
            _toastText = new TextBlock();
            _toastText.FontSize = 11.8;
            _toastText.FontFamily = AppTheme.FontUi;
            _toastText.FontWeight = FontWeights.SemiBold;
            _toastBorder.Child = _toastText;
            Grid.SetRow(_toastBorder, 0);
            Grid.SetRowSpan(_toastBorder, 5);
            _rootGrid.Children.Add(_toastBorder);

            _frameBorder = new Border();
            _frameBorder.Background = _theme.WindowBg;
            _frameBorder.BorderBrush = _theme.WindowFrameBorder;
            _frameBorder.BorderThickness = new Thickness(1);
            _frameBorder.SnapsToDevicePixels = true;
            _frameBorder.UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(_frameBorder, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(_frameBorder, TextRenderingMode.ClearType);
            _frameBorder.Child = _rootGrid;

            Content = _frameBorder;
            PopulateServerTable();
        }

        private UIElement BuildTopBar()
        {
            Border bar = new Border();
            bar.Background = _theme.TopBarBg;
            bar.BorderBrush = _theme.TopBarBorder;
            bar.BorderThickness = new Thickness(0, 0, 0, 1);
            bar.Padding = new Thickness(16, 0, 12, 0);
            bar.SnapsToDevicePixels = true;

            DockPanel dp = new DockPanel();
            dp.VerticalAlignment = VerticalAlignment.Stretch;

            // Right: [output], Diagnostics, RU | EN, theme toggle, divider, window chrome
            StackPanel right = new StackPanel();
            right.Orientation = Orientation.Horizontal;
            right.VerticalAlignment = VerticalAlignment.Center;
            WindowChrome.SetIsHitTestVisibleInChrome(right, true);
            DockPanel.SetDock(right, Dock.Right);

            Button importBtn = BuildTopActionBtn(
                UiFactory.IconImport,
                T("Импорт", "Import"),
                T("ЛКМ — загрузить серверы из папки output; ПКМ — выбрать файл (.json / .txt)", "LMB — load servers from output folder; RMB — pick file (.json / .txt)"),
                delegate { RunImportSmart(); });
            importBtn.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (!_busy)
                    RunImportWithFileDialog();
                e.Handled = true;
            };
            right.Children.Add(importBtn);
            right.Children.Add(BuildTopActionBtn(UiFactory.IconFolder, "[output]", T("Открыть папку output", "Open output folder"), delegate { OpenFolder(_outputDir); }));
            right.Children.Add(BuildTopActionBtn(UiFactory.IconSearch, T("Диагностика", "Diagnostics"), T("Собрать диагностический отчёт", "Collect diagnostic report"), delegate { RunDiagnoseAsync(); }));

            // Segmented RU | EN switcher
            Border langWrap = new Border();
            langWrap.Background = _theme.SegBg;
            langWrap.BorderBrush = _theme.SegBorder;
            langWrap.BorderThickness = new Thickness(1);
            langWrap.CornerRadius = new CornerRadius(5);
            langWrap.Height = 28;
            langWrap.Padding = new Thickness(3, 0, 3, 0);
            langWrap.Margin = new Thickness(3, 0, 6, 0);
            langWrap.VerticalAlignment = VerticalAlignment.Center;
            langWrap.SnapsToDevicePixels = true;

            StackPanel langSp = new StackPanel();
            langSp.Orientation = Orientation.Horizontal;
            langSp.VerticalAlignment = VerticalAlignment.Center;
            langSp.Children.Add(BuildLangPartBtn("ru", "RU"));
            Border langDiv = UiFactory.MakeHairlineDivider(_theme.SegDivider, 12);
            langDiv.Margin = new Thickness(2, 0, 2, 0);
            langSp.Children.Add(langDiv);
            langSp.Children.Add(BuildLangPartBtn("en", "EN"));
            langWrap.Child = langSp;
            right.Children.Add(langWrap);

            // Adaptive theme toggle button (LMB: Dark/Light, RMB: Auto Windows)
            Button themeBtn = UiFactory.MakeStyledButton(
                UiFactory.MakeIcon(_theme.IsDark ? UiFactory.IconSun : UiFactory.IconMoon, _theme.TextPrimary, 14.5, 1.5, false),
                _theme.SecondaryBtnBg, _theme.SecondaryBtnHover, _theme.TextPrimary, _theme.SecondaryBtnBorder,
                1.0, 5, new Thickness(0), 11, FontWeights.Normal, -1, true);
            themeBtn.Width = 28;
            themeBtn.Height = 28;
            themeBtn.VerticalAlignment = VerticalAlignment.Center;
            themeBtn.ToolTip = BuildThemeTooltip();
            themeBtn.Click += delegate
            {
                bool targetDark = !_theme.IsDark;
                bool sysDark = AppTheme.DetectWindowsDarkTheme();
                _themeMode = (targetDark == sysDark) ? "system" : (targetDark ? "dark" : "light");
                _themeChangedByUser = true;
                _settings["theme"] = _themeMode;
                _theme = targetDark ? AppTheme.CreateDark() : AppTheme.CreateLight();
                RunSaveSettingsSilent();
                RebuildShell();
            };
            themeBtn.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                _themeMode = "system";
                _themeChangedByUser = true;
                _settings["theme"] = _themeMode;
                _theme = ResolveTheme();
                RunSaveSettingsSilent();
                RebuildShell();
                ShowToast(T("Тема: Авто (Windows)", "Theme: Auto (Windows)"), false);
                e.Handled = true;
            };
            right.Children.Add(themeBtn);

            Border winDiv = UiFactory.MakeHairlineDivider(_theme.TopBarBorder, 16);
            winDiv.Margin = new Thickness(10, 0, 6, 0);
            right.Children.Add(winDiv);

            right.Children.Add(BuildWindowBtn("min", false, delegate { WindowState = WindowState.Minimized; }));
            right.Children.Add(BuildWindowBtn(WindowState == WindowState.Maximized ? "restore" : "max", false, delegate
            {
                WindowState = (WindowState == WindowState.Maximized) ? WindowState.Normal : WindowState.Maximized;
                RebuildShell();
            }));
            right.Children.Add(BuildWindowBtn("close", true, delegate { Close(); }));

            dp.Children.Add(right);

            // Left: amber circuit-bolt logo + uppercase title + amber version badge + PID pill with dot
            StackPanel left = new StackPanel();
            left.Orientation = Orientation.Horizontal;
            left.VerticalAlignment = VerticalAlignment.Center;
            WindowChrome.SetIsHitTestVisibleInChrome(left, true);

            left.Children.Add(UiFactory.MakeAmberLogo(_theme));

            TextBlock nameTb = new TextBlock();
            nameTb.Text = "HAPP EXTRACTOR";
            nameTb.Foreground = _theme.TextPrimary;
            nameTb.FontFamily = AppTheme.FontDisplay;
            nameTb.FontSize = 14.5;
            nameTb.FontWeight = FontWeights.Bold;
            nameTb.VerticalAlignment = VerticalAlignment.Center;
            nameTb.Margin = new Thickness(9, 0, 10, 0);
            left.Children.Add(nameTb);

            Border verPill = UiFactory.MakePill(
                "v" + _appVersion,
                _theme.AccentBtnBg, _theme.AccentBtnBorder, _theme.AccentBtnFg,
                11.4, FontWeights.SemiBold);
            verPill.Padding = new Thickness(7, 2.5, 7, 2.5);
            left.Children.Add(verPill);

            // PID status pill with glowing dot
            Border pidPill = new Border();
            pidPill.Background = _happRunning ? _theme.EmeraldBg : _theme.RowBg;
            pidPill.BorderBrush = _happRunning ? _theme.EmeraldBorder : _theme.RowBorder;
            pidPill.BorderThickness = new Thickness(1);
            pidPill.CornerRadius = new CornerRadius(4.5);
            pidPill.Padding = new Thickness(9, 3, 10, 3);
            pidPill.Margin = new Thickness(8, 0, 0, 0);
            pidPill.VerticalAlignment = VerticalAlignment.Center;
            pidPill.SnapsToDevicePixels = true;

            StackPanel pidSp = new StackPanel();
            pidSp.Orientation = Orientation.Horizontal;
            pidSp.VerticalAlignment = VerticalAlignment.Center;

            Ellipse dot = new Ellipse();
            dot.Width = 6.5;
            dot.Height = 6.5;
            dot.Fill = _happRunning ? _theme.EmeraldDot : _theme.TextMuted;
            dot.Margin = new Thickness(0, 0, 6.5, 0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            if (_happRunning)
            {
                System.Windows.Media.Effects.DropShadowEffect dotGlow = new System.Windows.Media.Effects.DropShadowEffect();
                dotGlow.Color = ((SolidColorBrush)_theme.EmeraldDot).Color;
                dotGlow.BlurRadius = 6;
                dotGlow.ShadowDepth = 0;
                dotGlow.Opacity = _theme.IsDark ? 0.75 : 0.35;
                dot.Effect = dotGlow;
            }
            pidSp.Children.Add(dot);

            TextBlock pidTb = new TextBlock();
            pidTb.Text = _happRunning ? ("HAPP PID " + _happPid) : T("HAPP ВЫКЛЮЧЕН", "HAPP STOPPED");
            pidTb.Foreground = _happRunning
                ? (_theme.IsDark ? AppTheme.B("#D3DDD4") : AppTheme.B("#1E4D2D"))
                : _theme.TextSecondary;
            pidTb.FontFamily = AppTheme.FontUi;
            pidTb.FontSize = 11.4;
            pidTb.FontWeight = FontWeights.Medium;
            pidTb.VerticalAlignment = VerticalAlignment.Center;
            pidSp.Children.Add(pidTb);

            pidPill.Child = pidSp;
            left.Children.Add(pidPill);

            dp.Children.Add(left);
            bar.Child = dp;
            return bar;
        }

        private string BuildThemeTooltip()
        {
            if (_themeMode == "system")
                return T("Тема: Авто (Windows) — ЛКМ: переключить, ПКМ: авто", "Theme: Auto (Windows) — LMB: toggle, RMB: auto");
            if (_themeMode == "dark")
                return T("Тема: Тёмная — ЛКМ: светлая, ПКМ: авто (Windows)", "Theme: Dark — LMB: light, RMB: auto (Windows)");
            return T("Тема: Светлая — ЛКМ: тёмная, ПКМ: авто (Windows)", "Theme: Light — LMB: dark, RMB: auto (Windows)");
        }

        private Button BuildLangPartBtn(string langKey, string label)
        {
            bool active = (_lang == langKey);
            Button btn = UiFactory.MakeStyledButton(
                label,
                Brushes.Transparent,
                _theme.RowHoverBg,
                active ? _theme.AmberFg : _theme.TextMuted,
                null,
                1.0,
                3.5,
                new Thickness(6, 2, 6, 2),
                11.4,
                active ? FontWeights.SemiBold : FontWeights.Medium,
                -1,
                false);
            btn.FontFamily = AppTheme.FontUi;
            btn.ToolTip = (langKey == "ru") ? "Русский интерфейс" : "English interface";
            btn.Click += delegate
            {
                SetLanguage(langKey);
            };
            return btn;
        }

        private Button BuildTopActionBtn(string iconData, string label, string tip, RoutedEventHandler onClick)
        {
            return BuildTopActionBtn(UiFactory.MakeIcon(iconData, _theme.TextSecondary, 14, 1.45, false), label, tip, onClick);
        }

        private Button BuildTopActionBtn(UIElement iconEl, string label, string tip, RoutedEventHandler onClick)
        {
            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            sp.VerticalAlignment = VerticalAlignment.Center;
            if (iconEl != null)
                sp.Children.Add(iconEl);
            TextBlock tb = new TextBlock();
            tb.Text = label;
            tb.FontFamily = AppTheme.FontUi;
            tb.Margin = new Thickness(6, 0, 0, 0);
            tb.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(tb);

            Button btn = UiFactory.MakeStyledButton(
                sp, _theme.SecondaryBtnBg, _theme.SecondaryBtnHover, _theme.SecondaryBtnFg, _theme.SecondaryBtnBorder,
                1.0, 5, new Thickness(10, 0, 10, 0), 11.8, FontWeights.Medium, -1, true);
            btn.Height = 28;
            btn.Margin = new Thickness(0, 0, 6, 0);
            btn.ToolTip = tip;
            btn.IsEnabled = !_busy;
            btn.Click += onClick;
            return btn;
        }

        private Button BuildWindowBtn(string kind, bool isClose, RoutedEventHandler onClick)
        {
            string pathData = UiFactory.IconWinMin;
            double size = 12.5;
            if (kind == "max") { pathData = UiFactory.IconWinMax; size = 11.5; }
            else if (kind == "restore") { pathData = UiFactory.IconWinRestore; size = 12.0; }
            else if (kind == "close") { pathData = UiFactory.IconWinClose; size = 12.0; }

            UIElement icon = UiFactory.MakeIcon(pathData, _theme.TextSecondary, size, 1.35, false);
            Button btn = UiFactory.MakeStyledButton(
                icon,
                Brushes.Transparent,
                isClose ? AppTheme.B("#C93C3C") : _theme.RowHoverBg,
                _theme.TextSecondary,
                null,
                1.0,
                4,
                new Thickness(0),
                11,
                FontWeights.Normal,
                -1,
                false);
            btn.Width = 28;
            btn.Height = 26;
            btn.Margin = new Thickness(1, 0, 0, 0);
            btn.Click += onClick;
            return btn;
        }

        private UIElement BuildHeroPanel()
        {
            Border card = UiFactory.MakeCard(_theme.HeroBg, _theme.HeroBorder, 8, new Thickness(0));
            card.Margin = new Thickness(16, 12, 16, 10);

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Row 0: Solid Amber Extract button + telemetry | 4-mode segmented selector
            DockPanel r1 = new DockPanel();
            r1.Margin = new Thickness(14, 12, 14, 12);

            Border segWrap = new Border();
            segWrap.Background = _theme.SegBg;
            segWrap.BorderBrush = _theme.SegBorder;
            segWrap.BorderThickness = new Thickness(1);
            segWrap.CornerRadius = new CornerRadius(6);
            segWrap.Padding = new Thickness(3);
            segWrap.VerticalAlignment = VerticalAlignment.Center;
            segWrap.SnapsToDevicePixels = true;
            DockPanel.SetDock(segWrap, Dock.Right);

            string[] modeKeys = new string[] { "v2rayn", "full", "json_only", "clipboard_only" };
            string[] modeLabels = new string[] { "V2RayN (TXT)", T("Полный (ALL)", "Full (ALL)"), "JSON", T("Буфер", "Clipboard") };
            StackPanel segRow = new StackPanel();
            segRow.Orientation = Orientation.Horizontal;
            for (int i = 0; i < modeKeys.Length; i++)
            {
                bool active = (_exportMode == modeKeys[i]);
                segRow.Children.Add(BuildModePill(modeKeys[i], modeLabels[i], active));
                if (i < modeKeys.Length - 1)
                {
                    bool nextActive = (_exportMode == modeKeys[i + 1]);
                    if (!active && !nextActive)
                    {
                        Border dv = UiFactory.MakeHairlineDivider(_theme.SegDivider, 13);
                        dv.Margin = new Thickness(1, 0, 1, 0);
                        segRow.Children.Add(dv);
                    }
                }
            }
            segWrap.Child = segRow;
            r1.Children.Add(segWrap);

            StackPanel left1 = new StackPanel();
            left1.Orientation = Orientation.Horizontal;
            left1.VerticalAlignment = VerticalAlignment.Center;

            StackPanel scanSp = new StackPanel();
            scanSp.Orientation = Orientation.Horizontal;
            scanSp.VerticalAlignment = VerticalAlignment.Center;
            scanSp.Children.Add(UiFactory.MakeIcon(UiFactory.IconZap, _theme.AccentBtnFg, 15.5, 1.2, false));
            TextBlock scanTxt = new TextBlock();
            scanTxt.Text = (_busy && !_pinging) ? T("Сканирование...", "Scanning...") : T("Извлечь из Happ", "Extract from Happ");
            scanTxt.FontFamily = AppTheme.FontUi;
            scanTxt.Margin = new Thickness(7, 0, 0, 0);
            scanTxt.VerticalAlignment = VerticalAlignment.Center;
            scanSp.Children.Add(scanTxt);

            Button scanBtn = UiFactory.MakeStyledButton(
                scanSp,
                _theme.AccentBtnBg,
                _theme.AccentBtnHover,
                _theme.AccentBtnFg,
                _theme.AccentBtnBorder,
                1.0,
                6,
                new Thickness(16, 8.5, 18, 8.5),
                13.2,
                FontWeights.SemiBold,
                _theme.IsDark ? 0.50 : 0.24,
                true);
            scanBtn.IsEnabled = !_busy;
            scanBtn.Click += delegate { RunScanAsync(); };
            left1.Children.Add(scanBtn);

            TextBlock summaryTb = new TextBlock();
            if (_totalServers > 0)
            {
                string pingPart = _hasPingData
                    ? string.Format(T("  •  раб. {0}/{1}", "  •  alive {0}/{1}"), _pingAliveCount, _pingAliveCount + _pingDeadCount)
                    : "";
                summaryTb.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    T("{0} подп.  •  {1} узлов  •  {2:0.00}с{3}", "{0} subs  •  {1} nodes  •  {2:0.00}s{3}"),
                    _subscriptions.Count, _totalServers, _scanElapsed, pingPart);
            }
            else
            {
                summaryTb.Text = _happRunning
                    ? T("Готово к извлечению из памяти", "Ready to extract from memory")
                    : T("Запустите Happ.exe и нажмите «Извлечь из Happ»", "Launch Happ.exe and click \"Extract from Happ\"");
            }
            summaryTb.Foreground = _theme.TextSecondary;
            summaryTb.FontFamily = AppTheme.FontUi;
            summaryTb.FontSize = 12.0;
            summaryTb.VerticalAlignment = VerticalAlignment.Center;
            summaryTb.Margin = new Thickness(14, 0, 0, 0);
            left1.Children.Add(summaryTb);

            r1.Children.Add(left1);
            Grid.SetRow(r1, 0);
            g.Children.Add(r1);

            // Row 1: Full-width horizontal divider
            Border heroDiv = new Border();
            heroDiv.Height = 1;
            heroDiv.Background = _theme.DividerBrush;
            Grid.SetRow(heroDiv, 1);
            g.Children.Add(heroDiv);

            // Row 2: Hardware toggles + target path | equal-sized Reset & amber-outlined Export
            DockPanel r2 = new DockPanel();
            r2.Margin = new Thickness(14, 10, 14, 10);

            UniformGrid r2Right = new UniformGrid();
            r2Right.Rows = 1;
            r2Right.Columns = 2;
            r2Right.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(r2Right, Dock.Right);

            Button resetBtn = UiFactory.MakeStyledButton(
                T("Сброс", "Reset"),
                _theme.SecondaryBtnBg, _theme.SecondaryBtnHover, _theme.SecondaryBtnFg, _theme.SecondaryBtnBorder,
                1.0, 5.5, new Thickness(18, 0, 18, 0), 12.5, FontWeights.Medium, -1, true);
            resetBtn.Height = 32;
            resetBtn.MinWidth = 88;
            resetBtn.Margin = new Thickness(0, 0, 5, 0);
            resetBtn.ToolTip = T("Очистить список серверов", "Clear server list");
            resetBtn.IsEnabled = !_busy && (_servers.Count > 0 || _subscriptions.Count > 0 || !string.IsNullOrEmpty(_searchText));
            resetBtn.Click += delegate { ClearServersAsync(); };
            r2Right.Children.Add(resetBtn);

            Button exportBtn = UiFactory.MakeStyledButton(
                _exportMode == "clipboard_only" ? T("Скопировать", "Copy") : T("Экспортировать", "Export"),
                _theme.ExportBtnBg, _theme.ExportBtnHover, _theme.ExportBtnFg, _theme.ExportBtnBorder,
                1.45, 5.5, new Thickness(18, 0, 18, 0), 12.5, FontWeights.SemiBold,
                _theme.IsDark ? 0.55 : 0.25, true);
            exportBtn.Height = 32;
            exportBtn.MinWidth = 88;
            exportBtn.Margin = new Thickness(5, 0, 0, 0);
            exportBtn.IsEnabled = !_busy;
            exportBtn.Click += delegate { RunExportAsync(_exportMode); };
            r2Right.Children.Add(exportBtn);

            r2.Children.Add(r2Right);

            StackPanel toggles = new StackPanel();
            toggles.Orientation = Orientation.Horizontal;
            toggles.VerticalAlignment = VerticalAlignment.Center;

            toggles.Children.Add(UiFactory.MakeHardwareToggle(_autoCopy, T("Авто-буфер", "Auto-copy"), _theme, delegate(bool isOn)
            {
                _autoCopy = isOn;
                _autoCopyChangedByUser = true;
                _settings["auto_copy_clipboard"] = _autoCopy;
                RunSaveSettingsSilent();
            }));

            Button aliveToggle = UiFactory.MakeHardwareToggle(_onlyAlive, T("Только рабочие", "Alive only"), _theme, delegate(bool isOn)
            {
                _onlyAlive = isOn;
            });
            aliveToggle.Margin = new Thickness(16, 0, 0, 0);
            toggles.Children.Add(aliveToggle);

            TextBlock targetHint = new TextBlock();
            targetHint.Text = GetTargetHint();
            targetHint.Foreground = _theme.TextMuted;
            targetHint.FontFamily = AppTheme.FontMono;
            targetHint.FontSize = 11.5;
            targetHint.VerticalAlignment = VerticalAlignment.Center;
            targetHint.Margin = new Thickness(16, 0, 0, 0);
            targetHint.TextTrimming = TextTrimming.CharacterEllipsis;
            toggles.Children.Add(targetHint);

            r2.Children.Add(toggles);
            Grid.SetRow(r2, 2);
            g.Children.Add(r2);

            card.Child = g;
            return card;
        }

        private string GetTargetHint()
        {
            string suffix = (_selectedSubKey == AllSubKey) ? "" : (" (" + ShortSubName(_selectedSubKey) + ")");
            if (_exportMode == "v2rayn") return "→ output/happ_servers.txt" + suffix;
            if (_exportMode == "json_only") return "→ output/happ_servers_export.json" + suffix;
            if (_exportMode == "clipboard_only") return T("→ буфер обмена", "→ clipboard") + suffix;
            return "→ TXT + JSON + CSV" + suffix;
        }

        private Button BuildModePill(string modeKey, string label, bool active)
        {
            Button btn = UiFactory.MakeStyledButton(
                label,
                active ? _theme.SegActiveBg : _theme.SegBg,
                _theme.RowBg,
                active ? _theme.SegActiveFg : _theme.TextSecondary,
                active ? _theme.SegActiveBorder : null,
                active ? 1.4 : 1.0,
                5,
                new Thickness(12, 5, 12, 5),
                12.0,
                active ? FontWeights.SemiBold : FontWeights.Normal,
                active ? (_theme.IsDark ? 0.50 : 0.22) : -1,
                true);
            btn.Click += delegate
            {
                _exportMode = modeKey;
                RebuildShell();
            };
            return btn;
        }

        private UIElement BuildSubscriptionAndPingBar()
        {
            DockPanel bar = new DockPanel();
            bar.Margin = new Thickness(16, 0, 16, 10);

            // Right: Search + Alive filter + solid amber Ping + matte Copy
            StackPanel right = new StackPanel();
            right.Orientation = Orientation.Horizontal;
            right.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(right, Dock.Right);

            Border searchWrap = new Border();
            searchWrap.Background = _theme.InputBg;
            searchWrap.BorderBrush = _theme.InputBorder;
            searchWrap.BorderThickness = new Thickness(1);
            searchWrap.CornerRadius = new CornerRadius(5);
            searchWrap.Width = 170;
            searchWrap.Height = 28;
            searchWrap.Margin = new Thickness(0, 0, 8, 0);
            searchWrap.SnapsToDevicePixels = true;

            Grid sGrid = new Grid();
            sGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            UIElement sIcon = UiFactory.MakeIcon(UiFactory.IconSearch, _theme.TextMuted, 13, 1.5, false);
            FrameworkElement sIconFe = (FrameworkElement)sIcon;
            sIconFe.Margin = new Thickness(9, 0, 6, 0);
            Grid.SetColumn(sIcon, 0);
            sGrid.Children.Add(sIcon);

            _searchHint = new TextBlock();
            _searchHint.Text = T("Поиск...", "Search...");
            _searchHint.Foreground = _theme.TextMuted;
            _searchHint.FontFamily = AppTheme.FontUi;
            _searchHint.FontSize = 12.0;
            _searchHint.VerticalAlignment = VerticalAlignment.Center;
            _searchHint.IsHitTestVisible = false;
            _searchHint.Visibility = string.IsNullOrEmpty(_searchText) ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetColumn(_searchHint, 1);
            sGrid.Children.Add(_searchHint);

            _searchBox = new TextBox();
            _searchBox.Text = _searchText;
            _searchBox.Background = Brushes.Transparent;
            _searchBox.Foreground = _theme.TextPrimary;
            _searchBox.CaretBrush = _theme.AmberFg;
            _searchBox.BorderThickness = new Thickness(0);
            _searchBox.FontFamily = AppTheme.FontUi;
            _searchBox.FontSize = 12.0;
            _searchBox.VerticalContentAlignment = VerticalAlignment.Center;
            _searchBox.Padding = new Thickness(0, 0, 6, 0);
            _searchBox.TextChanged += delegate
            {
                _searchText = _searchBox.Text ?? "";
                if (_searchHint != null)
                    _searchHint.Visibility = string.IsNullOrEmpty(_searchText) ? Visibility.Visible : Visibility.Collapsed;
                PopulateServerTable();
            };
            Grid.SetColumn(_searchBox, 1);
            sGrid.Children.Add(_searchBox);

            searchWrap.Child = sGrid;
            right.Children.Add(searchWrap);

            // Alive state filter segmented control
            Border fWrap = new Border();
            fWrap.Background = _theme.CardBg;
            fWrap.BorderBrush = _theme.InputBorder;
            fWrap.BorderThickness = new Thickness(1);
            fWrap.CornerRadius = new CornerRadius(5);
            fWrap.Padding = new Thickness(2);
            fWrap.Height = 28;
            fWrap.Margin = new Thickness(0, 0, 8, 0);
            fWrap.SnapsToDevicePixels = true;

            string[] fKeys = new string[] { "all", "alive", "dead" };
            string[] fLabels = new string[] { T("Все", "All"), T("Раб.", "Alive"), T("Ошиб.", "Fail") };
            StackPanel fRow = new StackPanel();
            fRow.Orientation = Orientation.Horizontal;
            for (int i = 0; i < fKeys.Length; i++)
            {
                bool active = (_aliveFilter == fKeys[i]);
                fRow.Children.Add(BuildAliveFilterBtn(fKeys[i], fLabels[i], active));
                if (i < fKeys.Length - 1)
                {
                    bool nextActive = (_aliveFilter == fKeys[i + 1]);
                    if (!active && !nextActive)
                    {
                        Border dv = UiFactory.MakeHairlineDivider(_theme.SegDivider, 12);
                        dv.Margin = new Thickness(1, 0, 1, 0);
                        fRow.Children.Add(dv);
                    }
                }
            }
            fWrap.Child = fRow;
            right.Children.Add(fWrap);

            // Solid amber Ping button
            Button pingBtn = UiFactory.MakeStyledButton(
                _pinging ? T("Пинг...", "Ping...") : T("Пинг", "Ping"),
                _theme.AccentBtnBg, _theme.AccentBtnHover, _theme.AccentBtnFg, _theme.AccentBtnBorder,
                1.0, 5.5, new Thickness(14, 0, 14, 0), 12.2, FontWeights.SemiBold,
                _theme.IsDark ? 0.44 : 0.22, true);
            pingBtn.Height = 28;
            pingBtn.Margin = new Thickness(0, 0, 6, 0);
            pingBtn.ToolTip = T("Проверить доступность и задержку серверов выбранной подписки", "Check availability and latency for selected subscription");
            pingBtn.IsEnabled = !_busy;
            pingBtn.Click += delegate { RunPingAsync(); };
            right.Children.Add(pingBtn);

            // Matte anodized Copy button
            Button copyBtn = UiFactory.MakeStyledButton(
                T("Копировать", "Copy"),
                _theme.SecondaryBtnBg, _theme.SecondaryBtnHover, _theme.SecondaryBtnFg, _theme.SecondaryBtnBorder,
                1.0, 5.5, new Thickness(12, 0, 12, 0), 12.2, FontWeights.Medium, -1, true);
            copyBtn.Height = 28;
            copyBtn.ToolTip = T("Копировать выделенные строки или весь текущий список", "Copy selected rows or entire visible list");
            copyBtn.IsEnabled = !_busy;
            copyBtn.Click += delegate { CopySelectedOrVisible(); };
            right.Children.Add(copyBtn);

            bar.Children.Add(right);

            // Left: subscription tabs
            WrapPanel tabs = new WrapPanel();
            tabs.VerticalAlignment = VerticalAlignment.Center;
            tabs.Margin = new Thickness(0, 0, 10, 0);
            tabs.Children.Add(BuildSubTabPill(AllSubKey, T("Все", "All"), _totalServers));
            for (int i = 0; i < _subscriptions.Count; i++)
            {
                SubViewModel s = _subscriptions[i];
                tabs.Children.Add(BuildSubTabPill(s.Key, ShortSubName(s.Name), s.ServerCount));
            }
            bar.Children.Add(tabs);

            return bar;
        }

        private string ShortSubName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return T("Подписка", "Subscription");
            int pipe = name.IndexOf('|');
            string cleaned = pipe > 0 ? name.Substring(0, pipe).Trim() : name.Trim();
            if (cleaned.Length > 20)
                return cleaned.Substring(0, 19) + "…";
            return cleaned;
        }

        private Button BuildSubTabPill(string key, string label, int count)
        {
            bool active = (_selectedSubKey == key);
            string text = count > 0 ? string.Format("{0} ({1})", label, count) : label;
            Button btn = UiFactory.MakeStyledButton(
                text,
                active ? _theme.SubTabActiveBg : _theme.SubTabBg,
                _theme.SubTabHoverBg,
                active ? _theme.SubTabActiveFg : _theme.TextSecondary,
                active ? _theme.SubTabActiveBorder : _theme.SubTabBorder,
                active ? 1.4 : 1.0,
                5.5,
                new Thickness(11, 0, 11, 0),
                12.0,
                active ? FontWeights.SemiBold : FontWeights.Normal,
                active ? (_theme.IsDark ? 0.48 : 0.20) : -1,
                true);
            btn.Height = 28;
            btn.Margin = new Thickness(0, 0, 6, 0);
            btn.ToolTip = (key == AllSubKey) ? T("Все извлечённые подписки", "All extracted subscriptions") : key;
            btn.Click += delegate
            {
                _selectedSubKey = key;
                RebuildShell();
            };
            return btn;
        }

        private Button BuildAliveFilterBtn(string key, string label, bool active)
        {
            Button btn = UiFactory.MakeStyledButton(
                label,
                active ? _theme.FilterActiveBg : Brushes.Transparent,
                active ? _theme.FilterActiveBg : _theme.RowBg,
                active ? _theme.FilterActiveFg : _theme.TextSecondary,
                null,
                1.0,
                3.5,
                new Thickness(9, 2, 9, 2),
                11.6,
                active ? FontWeights.Medium : FontWeights.Normal,
                -1,
                false);
            btn.Click += delegate
            {
                _aliveFilter = key;
                RebuildShell();
            };
            return btn;
        }

        private string MakeSortHeader(string colKey, string title)
        {
            if (_sortColumn == colKey)
                return title + (_sortAsc ? "  ▲" : "  ▼");
            return title;
        }

        private void OnSortColumnClick(string colKey)
        {
            if (_sortColumn == colKey)
                _sortAsc = !_sortAsc;
            else
            {
                _sortColumn = colKey;
                _sortAsc = true;
            }
            RebuildShell();
        }

        private UIElement BuildServerTableCard()
        {
            Border card = UiFactory.MakeCard(_theme.TableBg, _theme.CardBorder, 8, new Thickness(0));
            card.Margin = new Thickness(16, 0, 16, 10);
            card.ClipToBounds = true;

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _serverListView = new ListView();
            _serverListView.Background = Brushes.Transparent;
            _serverListView.BorderThickness = new Thickness(0);
            _serverListView.SelectionMode = SelectionMode.Extended;
            _serverListView.ItemContainerStyle = UiFactory.BuildListViewItemStyle(_theme);
            _serverListView.Resources.Add(typeof(ScrollBar), UiFactory.BuildMinimalScrollBarStyle(_theme));
            ScrollViewer.SetHorizontalScrollBarVisibility(_serverListView, ScrollBarVisibility.Disabled);

            // 2×LMB → open server configuration dialog
            _serverListView.MouseDoubleClick += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.ChangedButton != MouseButton.Left)
                    return;
                ServerViewModel sv = FindServerUnderMouse(e.OriginalSource as DependencyObject);
                if (sv != null)
                {
                    OpenServerConfigAsync(sv);
                    e.Handled = true;
                }
            };

            // 2×RMB → copy server URI instantly
            _serverListView.PreviewMouseRightButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.ClickCount == 2)
                {
                    ServerViewModel sv = FindServerUnderMouse(e.OriginalSource as DependencyObject);
                    if (sv != null)
                    {
                        _serverListView.SelectedItem = sv;
                        CopySingleServer(sv);
                        e.Handled = true;
                    }
                }
            };

            // Column header click → sorting
            _serverListView.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
            {
                GridViewColumnHeader hdr = e.OriginalSource as GridViewColumnHeader;
                if (hdr == null || hdr.Column == null)
                    return;
                string tag = hdr.Tag as string;
                if (string.IsNullOrEmpty(tag))
                    return;
                OnSortColumnClick(tag);
            }));

            GridView gv = new GridView();
            Style hdrStyle = UiFactory.BuildColumnHeaderStyle(_theme, true);
            Style hdrLastStyle = UiFactory.BuildColumnHeaderStyle(_theme, false);
            gv.ColumnHeaderContainerStyle = hdrLastStyle;

            // Vertical dividers strictly in header row; data rows use horizontal borders only
            gv.Columns.Add(MakeSortableColumn("ping", T("Пинг", "Ping"), 96, UiFactory.BuildPingTextTemplate(_theme, false), hdrStyle));
            gv.Columns.Add(MakeSortableColumn("name", T("Сервер", "Server"), 248, UiFactory.BuildCellTextTemplate("Name", _theme.TableTextPrimaryHex, false, false, _theme, false), hdrStyle));
            gv.Columns.Add(MakeSortableColumn("sub", T("Подписка", "Subscription"), 178, UiFactory.BuildCellTextTemplate("Subscription", _theme.TableTextSecondaryHex, false, false, _theme, false), hdrStyle));
            gv.Columns.Add(MakeSortableColumn("proto", T("Протокол", "Protocol"), 128, UiFactory.BuildCellTextTemplate("ProtoLabel", _theme.TableProtoHex, true, false, _theme, false), hdrStyle));
            gv.Columns.Add(MakeSortableColumn("endpoint", T("Адрес : Порт", "Address : Port"), 340, UiFactory.BuildCellTextTemplate("Endpoint", _theme.TableEndpointHex, true, false, _theme, false), hdrLastStyle));

            _serverListView.View = gv;
            Grid.SetRow(_serverListView, 0);
            g.Children.Add(_serverListView);

            if (_servers.Count == 0)
            {
                StackPanel empty = new StackPanel();
                empty.VerticalAlignment = VerticalAlignment.Center;
                empty.HorizontalAlignment = HorizontalAlignment.Center;

                Border icoBox = new Border();
                icoBox.Width = 42;
                icoBox.Height = 42;
                icoBox.CornerRadius = new CornerRadius(8);
                icoBox.Background = _theme.RowBg;
                icoBox.BorderBrush = _theme.RowBorder;
                icoBox.BorderThickness = new Thickness(1);
                icoBox.HorizontalAlignment = HorizontalAlignment.Center;
                icoBox.Child = UiFactory.MakeIcon(UiFactory.IconServer, _theme.TextMuted, 18, 1.5, false);
                empty.Children.Add(icoBox);

                TextBlock et1 = new TextBlock();
                et1.Text = T("Серверы ещё не загружены", "No servers loaded yet");
                et1.Foreground = _theme.TextPrimary;
                et1.FontFamily = AppTheme.FontUi;
                et1.FontSize = 13.5;
                et1.FontWeight = FontWeights.SemiBold;
                et1.HorizontalAlignment = HorizontalAlignment.Center;
                et1.Margin = new Thickness(0, 10, 0, 3);
                empty.Children.Add(et1);

                TextBlock et2 = new TextBlock();
                et2.Text = T("Извлеките из Happ.exe сверху или загрузите существующие файлы из папки output", "Extract from Happ.exe above or load existing configs from output folder");
                et2.Foreground = _theme.TextMuted;
                et2.FontFamily = AppTheme.FontUi;
                et2.FontSize = 11.8;
                et2.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Children.Add(et2);

                StackPanel emptyBtns = new StackPanel();
                emptyBtns.Orientation = Orientation.Horizontal;
                emptyBtns.HorizontalAlignment = HorizontalAlignment.Center;
                emptyBtns.Margin = new Thickness(0, 14, 0, 0);

                Button loadOutBtn = UiFactory.MakeStyledButton(
                    T("Загрузить из output", "Load from output"),
                    _theme.ExportBtnBg, _theme.ExportBtnHover, _theme.ExportBtnFg, _theme.ExportBtnBorder,
                    1.3, 5.5, new Thickness(14, 6.5, 14, 6.5), 12.0, FontWeights.SemiBold,
                    _theme.IsDark ? 0.38 : 0.18, true);
                loadOutBtn.IsEnabled = !_busy;
                loadOutBtn.Click += delegate { RunImportFromOutputAsync(null); };
                emptyBtns.Children.Add(loadOutBtn);

                Button pickFileBtn = UiFactory.MakeStyledButton(
                    T("Выбрать файл...", "Choose file..."),
                    _theme.SecondaryBtnBg, _theme.SecondaryBtnHover, _theme.SecondaryBtnFg, _theme.SecondaryBtnBorder,
                    1.0, 5.5, new Thickness(14, 6.5, 14, 6.5), 12.0, FontWeights.Medium, -1, true);
                pickFileBtn.Margin = new Thickness(8, 0, 0, 0);
                pickFileBtn.IsEnabled = !_busy;
                pickFileBtn.Click += delegate { RunImportWithFileDialog(); };
                emptyBtns.Children.Add(pickFileBtn);

                empty.Children.Add(emptyBtns);

                Grid.SetRow(empty, 0);
                g.Children.Add(empty);
            }

            // Table footer strip
            Border footer = new Border();
            footer.Background = _theme.TableFooterBg;
            footer.BorderBrush = _theme.CardBorder;
            footer.BorderThickness = new Thickness(0, 1, 0, 0);
            footer.Padding = new Thickness(12, 5.5, 12, 5.5);

            DockPanel fdp = new DockPanel();
            TextBlock hint = new TextBlock();
            hint.Text = T("2×ЛКМ — конфигурация  •  2×ПКМ — копировать ссылку", "2×LMB — config  •  2×RMB — copy link");
            hint.Foreground = _theme.TextMuted;
            hint.FontFamily = AppTheme.FontUi;
            hint.FontSize = 10.8;
            DockPanel.SetDock(hint, Dock.Right);
            fdp.Children.Add(hint);

            _srvCountText = new TextBlock();
            _srvCountText.Foreground = _theme.TextSecondary;
            _srvCountText.FontFamily = AppTheme.FontUi;
            _srvCountText.FontSize = 11.0;
            fdp.Children.Add(_srvCountText);

            footer.Child = fdp;
            Grid.SetRow(footer, 1);
            g.Children.Add(footer);

            card.Child = g;
            return card;
        }

        private GridViewColumn MakeSortableColumn(string key, string title, double width, DataTemplate cellTpl, Style hdrStyle)
        {
            GridViewColumn col = new GridViewColumn();
            GridViewColumnHeader hdr = new GridViewColumnHeader();
            hdr.Content = MakeSortHeader(key, title);
            hdr.Tag = key;
            hdr.Style = hdrStyle;
            col.Header = hdr;
            col.Width = width;
            col.CellTemplate = cellTpl;
            return col;
        }

        private static ServerViewModel FindServerUnderMouse(DependencyObject dep)
        {
            while (dep != null)
            {
                if (dep is ListViewItem)
                    return ((ListViewItem)dep).DataContext as ServerViewModel;
                dep = VisualTreeHelper.GetParent(dep);
            }
            return null;
        }

        private UIElement BuildLogCard()
        {
            Border card = UiFactory.MakeCard(_theme.LogHeaderBg, _theme.CardBorder, 8, new Thickness(0));
            card.Margin = new Thickness(16, 0, 16, 14);
            card.ClipToBounds = true;

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (_logExpanded)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1) });
                g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(68) });
            }

            // Header strip
            DockPanel hdr = new DockPanel();
            hdr.Margin = new Thickness(12, 6, 10, 6);

            StackPanel hRight = new StackPanel();
            hRight.Orientation = Orientation.Horizontal;
            hRight.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(hRight, Dock.Right);

            Button clearBtn = UiFactory.MakeStyledButton(
                T("Очистить", "Clear"),
                _theme.SecondaryBtnBg, _theme.SecondaryBtnHover, _theme.SecondaryBtnFg, _theme.SecondaryBtnBorder,
                4, new Thickness(10, 2.5, 10, 2.5), 10.8, FontWeights.Medium);
            clearBtn.Click += delegate { RunCleanLogsAsync(); };
            hRight.Children.Add(clearBtn);

            Button toggleBtn = UiFactory.MakeStyledButton(
                _logExpanded ? T("Свернуть ▾", "Collapse ▾") : T("Развернуть ▴", "Expand ▴"),
                _theme.SecondaryBtnBg, _theme.SecondaryBtnHover, _theme.SecondaryBtnFg, _theme.SecondaryBtnBorder,
                4, new Thickness(10, 2.5, 10, 2.5), 10.8, FontWeights.Medium);
            toggleBtn.Margin = new Thickness(6, 0, 0, 0);
            toggleBtn.Click += delegate
            {
                _logExpanded = !_logExpanded;
                RebuildShell();
            };
            hRight.Children.Add(toggleBtn);
            hdr.Children.Add(hRight);

            StackPanel hLeft = new StackPanel();
            hLeft.Orientation = Orientation.Horizontal;
            hLeft.VerticalAlignment = VerticalAlignment.Center;

            TextBlock lt = new TextBlock();
            lt.Text = T("ЖУРНАЛ СОБЫТИЙ", "EVENT LOG");
            lt.Foreground = _theme.TextPrimary;
            lt.FontFamily = AppTheme.FontDisplay;
            lt.FontSize = 11.8;
            lt.FontWeight = FontWeights.SemiBold;
            lt.VerticalAlignment = VerticalAlignment.Center;
            hLeft.Children.Add(lt);

            if (!_logExpanded && _logs.Count > 0)
            {
                TextBlock last = new TextBlock();
                last.Text = _logs[_logs.Count - 1].Format(IsEn);
                last.Foreground = _theme.TextMuted;
                last.FontSize = 10.6;
                last.FontFamily = AppTheme.FontMono;
                last.TextTrimming = TextTrimming.CharacterEllipsis;
                last.MaxWidth = 620;
                last.Margin = new Thickness(12, 0, 0, 0);
                last.VerticalAlignment = VerticalAlignment.Center;
                hLeft.Children.Add(last);
            }

            hdr.Children.Add(hLeft);
            Grid.SetRow(hdr, 0);
            g.Children.Add(hdr);

            if (_logExpanded)
            {
                Border logDiv = new Border();
                logDiv.Height = 1;
                logDiv.Background = _theme.DividerBrush;
                Grid.SetRow(logDiv, 1);
                g.Children.Add(logDiv);

                Border logBgWrap = new Border();
                logBgWrap.Background = _theme.LogBodyBg;

                _logBox = new TextBox();
                _logBox.IsReadOnly = true;
                _logBox.TextWrapping = TextWrapping.Wrap;
                _logBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                _logBox.Background = Brushes.Transparent;
                _logBox.Foreground = _theme.TextSecondary;
                _logBox.BorderThickness = new Thickness(0);
                _logBox.FontFamily = AppTheme.FontMono;
                _logBox.FontSize = 11.4;
                _logBox.Padding = new Thickness(12, 6, 12, 6);
                _logBox.Text = FormatAllLogs();
                _logBox.Resources.Add(typeof(ScrollBar), UiFactory.BuildMinimalScrollBarStyle(_theme));
                _logBox.ScrollToEnd();
                logBgWrap.Child = _logBox;

                Grid.SetRow(logBgWrap, 2);
                g.Children.Add(logBgWrap);
            }
            else
            {
                _logBox = null;
            }

            card.Child = g;
            return card;
        }

        private static string AlphaSortKey(string s)
        {
            if (string.IsNullOrEmpty(s))
                return "";
            string stripped = LeadingNonAlphaNum.Replace(s.Trim(), "").Trim();
            return (stripped.Length > 0 ? stripped : s.Trim()).ToLowerInvariant();
        }

        private List<ServerViewModel> GetFilteredServers()
        {
            string query = (_searchText ?? "").Trim().ToLowerInvariant();
            List<ServerViewModel> list = new List<ServerViewModel>();

            for (int i = 0; i < _servers.Count; i++)
            {
                ServerViewModel s = _servers[i];
                if (_selectedSubKey != AllSubKey && s.Subscription != _selectedSubKey)
                    continue;
                if (_aliveFilter == "alive" && (!s.PingChecked || !s.PingAlive))
                    continue;
                if (_aliveFilter == "dead" && (!s.PingChecked || s.PingAlive))
                    continue;
                if (!string.IsNullOrEmpty(query))
                {
                    string hay = ((s.Name ?? "") + " " + (s.Address ?? "") + " " + (s.ProtoLabel ?? "") + " " + (s.Sni ?? "")).ToLowerInvariant();
                    if (!hay.Contains(query))
                        continue;
                }
                list.Add(s);
            }

            if (!string.IsNullOrEmpty(_sortColumn))
            {
                bool asc = _sortAsc;
                list.Sort(delegate(ServerViewModel a, ServerViewModel b)
                {
                    int cmp = 0;
                    if (_sortColumn == "ping")
                    {
                        if (asc)
                        {
                            int ra = a.PingChecked ? (a.PingAlive ? 0 : 2) : 1;
                            int rb = b.PingChecked ? (b.PingAlive ? 0 : 2) : 1;
                            cmp = ra.CompareTo(rb);
                            if (cmp == 0 && ra == 0) cmp = a.PingRttMs.CompareTo(b.PingRttMs);
                        }
                        else
                        {
                            int ra = a.PingChecked ? (a.PingAlive ? 0 : 1) : 2;
                            int rb = b.PingChecked ? (b.PingAlive ? 0 : 1) : 2;
                            cmp = ra.CompareTo(rb);
                            if (cmp == 0 && ra == 0) cmp = b.PingRttMs.CompareTo(a.PingRttMs);
                        }
                    }
                    else if (_sortColumn == "name")
                    {
                        cmp = string.Compare(AlphaSortKey(a.Name), AlphaSortKey(b.Name), StringComparison.OrdinalIgnoreCase);
                        if (!asc) cmp = -cmp;
                    }
                    else if (_sortColumn == "sub")
                    {
                        cmp = string.Compare(AlphaSortKey(a.Subscription), AlphaSortKey(b.Subscription), StringComparison.OrdinalIgnoreCase);
                        if (!asc) cmp = -cmp;
                    }
                    else if (_sortColumn == "proto")
                    {
                        cmp = string.Compare(a.ProtoLabel ?? "", b.ProtoLabel ?? "", StringComparison.OrdinalIgnoreCase);
                        if (!asc) cmp = -cmp;
                    }
                    else if (_sortColumn == "endpoint")
                    {
                        cmp = string.Compare(a.Address ?? "", b.Address ?? "", StringComparison.OrdinalIgnoreCase);
                        if (cmp == 0) cmp = a.Port.CompareTo(b.Port);
                        if (!asc) cmp = -cmp;
                    }
                    return cmp != 0 ? cmp : a.Idx.CompareTo(b.Idx);
                });
            }

            return list;
        }

        private void PopulateServerTable()
        {
            if (_serverListView == null)
                return;

            List<ServerViewModel> filtered = GetFilteredServers();
            _serverListView.ItemsSource = filtered;

            if (_srvCountText != null)
            {
                int alive = 0;
                int checkedCnt = 0;
                for (int i = 0; i < filtered.Count; i++)
                {
                    if (filtered[i].PingChecked)
                    {
                        checkedCnt++;
                        if (filtered[i].PingAlive) alive++;
                    }
                }
                if (checkedCnt > 0)
                    _srvCountText.Text = string.Format(T("Показано: {0}  •  рабочих: {1} из {2}", "Shown: {0}  •  alive: {1} of {2}"), filtered.Count, alive, checkedCnt);
                else
                    _srvCountText.Text = string.Format(T("Показано: {0} из {1}", "Shown: {0} of {1}"), filtered.Count, _servers.Count);
            }
        }

        private static string FormatProtoLabel(string proto, string net)
        {
            string p = (proto ?? "").ToLowerInvariant();
            string n = (net ?? "").ToUpperInvariant();
            if (p == "hysteria" || p == "hysteria2") return "Hysteria 2";
            if (p == "vless") return "VLESS " + n;
            if (p == "vmess") return "VMess " + n;
            if (p == "trojan") return "Trojan " + n;
            if (p == "shadowsocks") return "Shadowsocks";
            return (p.ToUpperInvariant() + " " + n).Trim();
        }

        private void OpenFolder(string path)
        {
            try
            {
                if (!Directory.Exists(path))
                    Directory.CreateDirectory(path);
                Process.Start("explorer.exe", path);
            }
            catch (Exception ex)
            {
                ShowToast(T("Ошибка открытия папки: ", "Failed to open folder: ") + ex.Message, true);
            }
        }

        private void OpenServerConfigAsync(ServerViewModel sv)
        {
            if (_bridge == null || sv == null)
                return;
            Dictionary<string, object> args = new Dictionary<string, object>();
            args["idx"] = sv.Idx;

            Task.Run(delegate
            {
                try
                {
                    Dictionary<string, object> data = _bridge.Call("get_server_config", args);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        List<ConfigFieldItem> fields = new List<ConfigFieldItem>();
                        IList fArr = GetList(data, "fields");
                        if (fArr != null)
                        {
                            for (int i = 0; i < fArr.Count; i++)
                            {
                                Dictionary<string, object> fd = fArr[i] as Dictionary<string, object>;
                                if (fd == null) continue;
                                ConfigFieldItem ci = new ConfigFieldItem();
                                ci.Label = GetStr(fd, "label", "");
                                ci.Value = GetStr(fd, "value", "");
                                fields.Add(ci);
                            }
                        }

                        string subTitle = string.Format(
                            "{0} • {1} ({2})",
                            GetStr(data, "subscription", ""),
                            GetStr(data, "protocol", "").ToUpperInvariant(),
                            GetStr(data, "network", ""));

                        ServerConfigDialog dlg = new ServerConfigDialog(
                            this,
                            _theme,
                            GetStr(data, "name", sv.Name),
                            subTitle,
                            GetStr(data, "uri", ""),
                            GetStr(data, "raw_json", ""),
                            fields,
                            IsEn);
                        dlg.ShowDialog();
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        ShowToast(T("Не удалось открыть конфигурацию: ", "Failed to open configuration: ") + FormatErrorMessage(ex), true);
                    }));
                }
            });
        }

        private void RefreshStatusAsync()
        {
            if (_bridge == null || _busy)
                return;
            _busy = true;
            Task.Run(delegate
            {
                try
                {
                    Dictionary<string, object> data = _bridge.Call("status", null);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        _appVersion = GetStr(data, "version", _appVersion);
                        _outputDir = GetStr(data, "output_dir", _outputDir);
                        _logsDir = GetStr(data, "logs_dir", _logsDir);
                        _happRunning = GetBool(data, "happ_running", false);
                        _outputHasFiles = GetBool(data, "output_has_files", false);

                        Dictionary<string, object> proc = GetDict(data, "happ_process");
                        _happPid = (proc != null) ? GetInt(proc, "pid", 0) : 0;

                        Dictionary<string, object> cfg = GetDict(data, "settings");
                        if (cfg != null)
                        {
                            _settings = cfg;
                            if (_autoCopyChangedByUser)
                            {
                                _settings["auto_copy_clipboard"] = _autoCopy;
                            }
                            else
                            {
                                _autoCopy = GetBool(cfg, "auto_copy_clipboard", true);
                            }

                            if (_langChangedByUser)
                            {
                                _settings["language"] = _lang;
                            }
                            else
                            {
                                string savedLang = GetStr(cfg, "language", _lang);
                                if (savedLang == "en" || savedLang == "ru")
                                    _lang = savedLang;
                            }

                            if (_themeChangedByUser)
                            {
                                _settings["theme"] = _themeMode;
                            }
                            else
                            {
                                string savedTheme = GetStr(cfg, "theme", _themeMode);
                                if (savedTheme == "system" || savedTheme == "dark" || savedTheme == "light")
                                {
                                    _themeMode = savedTheme;
                                    _theme = ResolveTheme();
                                }
                            }
                        }

                        if (_happRunning)
                            AppendLog("Happ.exe обнаружен (PID: " + _happPid + ")", "Happ.exe detected (PID: " + _happPid + ")");
                        else
                            AppendLog("Happ.exe не запущен.", "Happ.exe is not running.");

                        Dictionary<string, object> cached = GetDict(data, "cached_session");
                        if (cached != null && GetBool(cached, "has_data", false) && _servers.Count == 0)
                        {
                            ApplyCachedSessionData(cached);
                        }

                        RebuildShell();
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        AppendErrorLog("Ошибка статуса: ", "Status error: ", ex);
                        ShowToast(FormatErrorMessage(ex), true);
                        RebuildShell();
                    }));
                }
            });
        }

        private void RunScanAsync()
        {
            if (_bridge == null || _busy)
                return;
            _busy = true;
            AppendLog("Извлечение серверов из памяти Happ.exe...", "Extracting servers from Happ.exe memory...");
            RebuildShell();

            Task.Run(delegate
            {
                try
                {
                    Dictionary<string, object> data = _bridge.Call("scan", null);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        ApplyScanData(data);
                        ShowToast(string.Format(T("Извлечено {0} узлов ({1} подп.)", "Extracted {0} nodes ({1} subs)"), _totalServers, _subscriptions.Count), false);
                        RebuildShell();
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        AppendErrorLog("Сбой извлечения: ", "Extraction failed: ", ex);
                        ShowToast(FormatErrorMessage(ex), true);
                        RebuildShell();
                    }));
                }
            });
        }

        private void ClearServersAsync()
        {
            if (_busy)
                return;
            _servers = new List<ServerViewModel>();
            _subscriptions = new List<SubViewModel>();
            _selectedSubKey = AllSubKey;
            _aliveFilter = "all";
            _sortColumn = "";
            _sortAsc = true;
            _searchText = "";
            _hasPingData = false;
            _totalServers = 0;
            _pingAliveCount = 0;
            _pingDeadCount = 0;
            _scanElapsed = 0.0;

            AppendLog("База серверов и буфер обмена очищены.", "Server database and clipboard cleared.");
            ShowToast(T("База серверов и буфер очищены", "Database & clipboard cleared"), false);
            RebuildShell();

            if (_bridge != null)
            {
                Task.Run(delegate
                {
                    try { _bridge.Call("clear", null); }
                    catch { }
                });
            }
        }

        private void ApplyCachedSessionData(Dictionary<string, object> cached)
        {
            _scanElapsed = GetDouble(cached, "elapsed_sec", 0.0);
            _totalServers = GetInt(cached, "total_servers", 0);
            _hasPingData = false;
            _pingAliveCount = 0;
            _pingDeadCount = 0;
            _aliveFilter = "all";

            _subscriptions = new List<SubViewModel>();
            IList subArr = GetList(cached, "subscriptions");
            if (subArr != null)
            {
                for (int i = 0; i < subArr.Count; i++)
                {
                    Dictionary<string, object> sd = subArr[i] as Dictionary<string, object>;
                    if (sd == null) continue;
                    SubViewModel vm = new SubViewModel();
                    vm.Key = GetStr(sd, "key", "");
                    vm.Id = GetStr(sd, "id", "");
                    vm.Name = GetStr(sd, "name", "");
                    vm.ServerCount = GetInt(sd, "server_count", 0);
                    _subscriptions.Add(vm);
                }
            }

            _servers = new List<ServerViewModel>();
            IList srvArr = GetList(cached, "servers");
            if (srvArr != null)
            {
                for (int i = 0; i < srvArr.Count; i++)
                {
                    Dictionary<string, object> d = srvArr[i] as Dictionary<string, object>;
                    if (d == null) continue;
                    ServerViewModel sv = new ServerViewModel();
                    sv.Idx = GetInt(d, "idx", i);
                    sv.Name = GetStr(d, "name", "");
                    sv.Subscription = GetStr(d, "subscription", "");
                    sv.SubId = GetStr(d, "sub_id", "");
                    sv.Protocol = GetStr(d, "protocol", "");
                    sv.Network = GetStr(d, "network", "");
                    sv.ProtoLabel = FormatProtoLabel(sv.Protocol, sv.Network);
                    sv.Address = GetStr(d, "address", "");
                    sv.Port = GetInt(d, "port", 0);
                    sv.Endpoint = sv.Address + ":" + sv.Port;
                    sv.Sni = GetStr(d, "sni", "");
                    ApplyPingVisuals(sv);
                    _servers.Add(sv);
                }
            }

            Dictionary<string, object> pings = GetDict(cached, "ping_results");
            if (pings != null && pings.Count > 0)
            {
                Dictionary<int, ServerViewModel> byIdx = new Dictionary<int, ServerViewModel>();
                for (int i = 0; i < _servers.Count; i++)
                    byIdx[_servers[i].Idx] = _servers[i];

                int aliveAll = 0;
                int deadAll = 0;
                foreach (KeyValuePair<string, object> kv in pings)
                {
                    int idx;
                    if (!int.TryParse(kv.Key, out idx)) continue;
                    ServerViewModel sv;
                    if (!byIdx.TryGetValue(idx, out sv)) continue;
                    Dictionary<string, object> r = kv.Value as Dictionary<string, object>;
                    if (r == null) continue;

                    sv.PingChecked = true;
                    sv.PingAlive = GetBool(r, "alive", false);
                    sv.PingRttMs = GetInt(r, "rtt_ms", 0);
                    sv.PingStatus = GetStr(r, "status", "error");
                    ApplyPingVisuals(sv);
                    if (sv.PingAlive) aliveAll++;
                    else deadAll++;
                }

                if (aliveAll + deadAll > 0)
                {
                    _hasPingData = true;
                    _pingAliveCount = aliveAll;
                    _pingDeadCount = deadAll;
                    _sortColumn = "ping";
                    _sortAsc = true;
                }
            }

            _selectedSubKey = AllSubKey;
            string src = GetStr(cached, "source", "db");
            if (src == "db")
            {
                AppendLog(
                    string.Format(CultureInfo.InvariantCulture, "Восстановлено из базы: {0} подп., {1} узлов.", _subscriptions.Count, _totalServers),
                    string.Format(CultureInfo.InvariantCulture, "Restored from database: {0} subs, {1} nodes.", _subscriptions.Count, _totalServers));
            }
            else
            {
                AppendLog(
                    string.Format(CultureInfo.InvariantCulture, "Восстановлено из экспорта: {0} подп., {1} узлов.", _subscriptions.Count, _totalServers),
                    string.Format(CultureInfo.InvariantCulture, "Restored from saved export: {0} subs, {1} nodes.", _subscriptions.Count, _totalServers));
            }
        }

        private void ApplyScanData(Dictionary<string, object> data)
        {
            _happPid = GetInt(data, "pid", _happPid);
            _happRunning = _happPid > 0;
            _scanElapsed = GetDouble(data, "elapsed_sec", 0.0);
            _totalServers = GetInt(data, "total_servers", 0);
            _hasPingData = false;
            _pingAliveCount = 0;
            _pingDeadCount = 0;
            _aliveFilter = "all";

            _subscriptions = new List<SubViewModel>();
            IList subArr = GetList(data, "subscriptions");
            if (subArr != null)
            {
                for (int i = 0; i < subArr.Count; i++)
                {
                    Dictionary<string, object> sd = subArr[i] as Dictionary<string, object>;
                    if (sd == null) continue;
                    SubViewModel vm = new SubViewModel();
                    vm.Key = GetStr(sd, "key", "");
                    vm.Id = GetStr(sd, "id", "");
                    vm.Name = GetStr(sd, "name", "");
                    vm.ServerCount = GetInt(sd, "server_count", 0);
                    _subscriptions.Add(vm);
                }
            }

            _servers = new List<ServerViewModel>();
            IList srvArr = GetList(data, "servers");
            if (srvArr != null)
            {
                for (int i = 0; i < srvArr.Count; i++)
                {
                    Dictionary<string, object> d = srvArr[i] as Dictionary<string, object>;
                    if (d == null) continue;
                    ServerViewModel sv = new ServerViewModel();
                    sv.Idx = GetInt(d, "idx", i);
                    sv.Name = GetStr(d, "name", "");
                    sv.Subscription = GetStr(d, "subscription", "");
                    sv.SubId = GetStr(d, "sub_id", "");
                    sv.Protocol = GetStr(d, "protocol", "");
                    sv.Network = GetStr(d, "network", "");
                    sv.ProtoLabel = FormatProtoLabel(sv.Protocol, sv.Network);
                    sv.Address = GetStr(d, "address", "");
                    sv.Port = GetInt(d, "port", 0);
                    sv.Endpoint = sv.Address + ":" + sv.Port;
                    sv.Sni = GetStr(d, "sni", "");
                    ApplyPingVisuals(sv);
                    _servers.Add(sv);
                }
            }

            bool foundSel = (_selectedSubKey == AllSubKey);
            for (int i = 0; i < _subscriptions.Count; i++)
                if (_subscriptions[i].Key == _selectedSubKey) foundSel = true;
            if (!foundSel)
                _selectedSubKey = AllSubKey;

            AppendLog(
                string.Format(CultureInfo.InvariantCulture, "Извлечено: {0} подписок, {1} узлов ({2:0.00}с).", _subscriptions.Count, _totalServers, _scanElapsed),
                string.Format(CultureInfo.InvariantCulture, "Extracted: {0} subscriptions, {1} nodes ({2:0.00}s).", _subscriptions.Count, _totalServers, _scanElapsed));
        }

        private void RunPingAsync()
        {
            if (_bridge == null || _busy)
                return;
            if (_servers.Count == 0)
            {
                ShowToast(T("Сначала извлеките серверы из Happ.", "Extract servers from Happ first."), true);
                return;
            }
            _busy = true;
            _pinging = true;
            string subKey = _selectedSubKey;
            AppendLog(
                "Проверка пинга (" + (subKey == AllSubKey ? "все подписки" : subKey) + ")...",
                "Pinging (" + (subKey == AllSubKey ? "all subscriptions" : subKey) + ")...");
            RebuildShell();

            Dictionary<string, object> args = new Dictionary<string, object>();
            args["sub_key"] = subKey;
            args["timeout"] = 2.5;

            Task.Run(delegate
            {
                try
                {
                    Dictionary<string, object> data = _bridge.Call("ping", args);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        _pinging = false;
                        Dictionary<string, object> results = GetDict(data, "results");
                        if (results != null)
                        {
                            Dictionary<int, ServerViewModel> byIdx = new Dictionary<int, ServerViewModel>();
                            for (int i = 0; i < _servers.Count; i++)
                                byIdx[_servers[i].Idx] = _servers[i];

                            foreach (KeyValuePair<string, object> kv in results)
                            {
                                int idx;
                                if (!int.TryParse(kv.Key, out idx)) continue;
                                ServerViewModel sv;
                                if (!byIdx.TryGetValue(idx, out sv)) continue;
                                Dictionary<string, object> r = kv.Value as Dictionary<string, object>;
                                if (r == null) continue;

                                sv.PingChecked = true;
                                sv.PingAlive = GetBool(r, "alive", false);
                                sv.PingRttMs = GetInt(r, "rtt_ms", 0);
                                sv.PingStatus = GetStr(r, "status", "error");
                                ApplyPingVisuals(sv);
                            }
                        }

                        _hasPingData = true;
                        _sortColumn = "ping";
                        _sortAsc = true;

                        int aliveAll = 0;
                        int deadAll = 0;
                        for (int i = 0; i < _servers.Count; i++)
                        {
                            if (_servers[i].PingChecked)
                            {
                                if (_servers[i].PingAlive) aliveAll++;
                                else deadAll++;
                            }
                        }
                        _pingAliveCount = aliveAll;
                        _pingDeadCount = deadAll;

                        int aliveSub = GetInt(data, "alive_count", 0);
                        int totalSub = GetInt(data, "total", 0);
                        double elapsed = GetDouble(data, "elapsed_sec", 0.0);
                        int bestMs = GetInt(data, "best_ms", 0);
                        string bestRu = bestMs > 0 ? (", лучший " + bestMs + " мс") : "";
                        string bestEn = bestMs > 0 ? (", best " + bestMs + " ms") : "";
                        string msgRu = string.Format(CultureInfo.InvariantCulture, "Пинг готов за {0:0.0}с: рабочих {1}/{2}{3}", elapsed, aliveSub, totalSub, bestRu);
                        string msgEn = string.Format(CultureInfo.InvariantCulture, "Ping done in {0:0.0}s: alive {1}/{2}{3}", elapsed, aliveSub, totalSub, bestEn);
                        AppendLog(msgRu, msgEn);
                        ShowToast(IsEn ? msgEn : msgRu, aliveSub == 0);
                        RebuildShell();
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        _pinging = false;
                        AppendErrorLog("Ошибка пинга: ", "Ping error: ", ex);
                        ShowToast(FormatErrorMessage(ex), true);
                        RebuildShell();
                    }));
                }
            });
        }

        private void RunImportSmart()
        {
            if (_bridge == null || _busy)
                return;
            if (_outputHasFiles)
                RunImportFromOutputAsync(null);
            else
                RunImportWithFileDialog();
        }

        private void RunImportWithFileDialog()
        {
            if (_bridge == null || _busy)
                return;
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Title = T("Выберите файл серверов (JSON или TXT)", "Select server config file (JSON or TXT)");
            dlg.Filter = T(
                "Конфигурации серверов (*.json;*.txt)|*.json;*.txt|JSON экспорт (*.json)|*.json|Список ссылок (*.txt)|*.txt|Все файлы (*.*)|*.*",
                "Server configs (*.json;*.txt)|*.json;*.txt|JSON export (*.json)|*.json|URI list (*.txt)|*.txt|All files (*.*)|*.*");
            if (!string.IsNullOrEmpty(_outputDir) && Directory.Exists(_outputDir))
                dlg.InitialDirectory = _outputDir;
            bool? res = dlg.ShowDialog(this);
            if (res == true && !string.IsNullOrEmpty(dlg.FileName))
            {
                RunImportFromOutputAsync(dlg.FileName);
            }
        }

        private void RunImportFromOutputAsync(string filePath)
        {
            if (_bridge == null || _busy)
                return;
            _busy = true;
            RebuildShell();

            Dictionary<string, object> args = new Dictionary<string, object>();
            if (!string.IsNullOrEmpty(filePath))
                args["file_path"] = filePath;

            Task.Run(delegate
            {
                try
                {
                    Dictionary<string, object> data = _bridge.Call("import_output", args);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        _outputHasFiles = GetBool(data, "output_has_files", _outputHasFiles);
                        ApplyCachedSessionData(data);
                        ShowToast(string.Format(
                            T("Загружено {0} узлов ({1} подп.)", "Loaded {0} nodes ({1} subs)"),
                            _totalServers, _subscriptions.Count), false);
                        RebuildShell();
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        AppendErrorLog("Ошибка импорта: ", "Import error: ", ex);
                        ShowToast(FormatErrorMessage(ex), true);
                        RebuildShell();
                    }));
                }
            });
        }

        private void RunExportAsync(string mode)
        {
            if (_bridge == null || _busy)
                return;
            if (_totalServers == 0)
            {
                if (_outputHasFiles)
                {
                    RunImportFromOutputAsync(null);
                    return;
                }
                ShowToast(T("Сначала нажмите «Извлечь из Happ» или «Импорт».", "Click \"Extract from Happ\" or \"Import\" first."), true);
                return;
            }
            _busy = true;
            Dictionary<string, object> args = new Dictionary<string, object>();
            args["mode"] = mode;
            args["sub_key"] = _selectedSubKey;
            args["only_alive"] = _onlyAlive;
            RebuildShell();

            Task.Run(delegate
            {
                try
                {
                    Dictionary<string, object> data = _bridge.Call("export", args);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        _outputHasFiles = true;
                        int cnt = GetInt(data, "count", 0);
                        bool copied = GetBool(data, "copied", false);
                        string subName = GetStr(data, "sub_name", "");
                        string subRu = FormatSubLabelRu(subName);
                        string subEn = FormatSubLabelEn(subName);
                        string msgRu = copied
                            ? string.Format(CultureInfo.InvariantCulture, "Готово: {0} узлов ({1}) • скопировано в буфер", cnt, subRu)
                            : string.Format(CultureInfo.InvariantCulture, "Экспортировано: {0} узлов ({1})", cnt, subRu);
                        string msgEn = copied
                            ? string.Format(CultureInfo.InvariantCulture, "Done: {0} nodes ({1}) • copied to clipboard", cnt, subEn)
                            : string.Format(CultureInfo.InvariantCulture, "Exported: {0} nodes ({1})", cnt, subEn);
                        AppendLog(msgRu, msgEn);
                        ShowToast(IsEn ? msgEn : msgRu, false);
                        RebuildShell();
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        AppendErrorLog("Ошибка экспорта: ", "Export error: ", ex);
                        ShowToast(FormatErrorMessage(ex), true);
                        RebuildShell();
                    }));
                }
            });
        }

        private void CopySingleServer(ServerViewModel sv)
        {
            if (_bridge == null || sv == null)
                return;
            Dictionary<string, object> args = new Dictionary<string, object>();
            args["server_indices"] = new int[] { sv.Idx };
            Task.Run(delegate
            {
                try
                {
                    _bridge.Call("copy", args);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        ShowToast(T("Ссылка скопирована: ", "Link copied: ") + sv.Name, false);
                        AppendLog("Скопирована ссылка: " + sv.Name, "Copied link: " + sv.Name);
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(delegate { ShowToast(FormatErrorMessage(ex), true); }));
                }
            });
        }

        private void CopySelectedOrVisible()
        {
            if (_bridge == null || _serverListView == null)
                return;
            List<int> indices = new List<int>();
            foreach (object item in _serverListView.SelectedItems)
            {
                ServerViewModel sv = item as ServerViewModel;
                if (sv != null)
                    indices.Add(sv.Idx);
            }
            if (indices.Count == 0)
            {
                List<ServerViewModel> vis = GetFilteredServers();
                for (int i = 0; i < vis.Count; i++)
                    indices.Add(vis[i].Idx);
            }
            if (indices.Count == 0)
            {
                ShowToast(T("Нет серверов для копирования.", "No servers to copy."), true);
                return;
            }

            Dictionary<string, object> args = new Dictionary<string, object>();
            args["server_indices"] = indices.ToArray();
            args["only_alive"] = _onlyAlive;

            Task.Run(delegate
            {
                try
                {
                    Dictionary<string, object> data = _bridge.Call("copy", args);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        int cnt = GetInt(data, "count", 0);
                        ShowToast(T("Скопировано ссылок: ", "Links copied: ") + cnt, false);
                        AppendLog("Скопировано ссылок в буфер: " + cnt, "Copied links to clipboard: " + cnt);
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(delegate { ShowToast(FormatErrorMessage(ex), true); }));
                }
            });
        }

        private void RunDiagnoseAsync()
        {
            if (_bridge == null || _busy)
                return;
            _busy = true;
            Task.Run(delegate
            {
                try
                {
                    Dictionary<string, object> data = _bridge.Call("diagnose", null);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        string file = GetStr(data, "file", "");
                        string diagFileName = System.IO.Path.GetFileName(file);
                        AppendLog("Диагностика сохранена: " + diagFileName, "Diagnostics saved: " + diagFileName);
                        ShowToast(T("Диагностика сохранена", "Diagnostics saved"), false);
                        RebuildShell();
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        AppendErrorLog("Ошибка диагностики: ", "Diagnostics error: ", ex);
                        ShowToast(FormatErrorMessage(ex), true);
                        RebuildShell();
                    }));
                }
            });
        }

        private void RunCleanLogsAsync()
        {
            if (_bridge == null || _busy)
                return;
            Task.Run(delegate
            {
                try
                {
                    Dictionary<string, object> data = _bridge.Call("clean_logs", null);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        int rem = GetInt(data, "removed", 0);
                        _logs.Clear();
                        AppendLog("Логи очищены (удалено файлов: " + rem + ").", "Logs cleared (files removed: " + rem + ").");
                        ShowToast(T("Очищено логов: ", "Logs removed: ") + rem, false);
                    }));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(delegate { ShowToast(FormatErrorMessage(ex), true); }));
                }
            });
        }

        private void RunSaveSettingsSilent()
        {
            if (_bridge == null)
                return;
            Dictionary<string, object> snapshot = new Dictionary<string, object>(_settings);
            Dictionary<string, object> args = new Dictionary<string, object>();
            args["settings"] = snapshot;
            lock (_saveSync)
            {
                Task prev = _pendingSaveTask;
                _pendingSaveTask = Task.Run(delegate
                {
                    if (prev != null)
                    {
                        try { prev.Wait(); } catch { }
                    }
                    try
                    {
                        _bridge.Call("save_settings", args);
                    }
                    catch { }
                });
            }
        }

        // Synthetic preview data (strictly Zero-Secrets, mirrors reference mockup)
        public void PopulatePreviewData()
        {
            _happRunning = true;
            _happPid = 14284;
            _scanElapsed = 0.42;
            _totalServers = 95;
            _hasPingData = true;
            _sortColumn = "ping";
            _sortAsc = true;
            _pingAliveCount = 6;
            _pingDeadCount = 3;

            _subscriptions = new List<SubViewModel>();
            SubViewModel s1 = new SubViewModel();
            s1.Key = "Nordic VPN"; s1.Id = "-100000001"; s1.Name = "Nordic VPN"; s1.ServerCount = 48;
            _subscriptions.Add(s1);
            SubViewModel s2 = new SubViewModel();
            s2.Key = "Vortex"; s2.Id = "-100000002"; s2.Name = "Vortex"; s2.ServerCount = 47;
            _subscriptions.Add(s2);

            _selectedSubKey = AllSubKey;

            _servers = new List<ServerViewModel>();
            AddPreviewSrv(0, "Finland #1", "Nordic VPN", "VLESS TCP", "fi1.example-node.test", 443, true, 38, "ok");
            AddPreviewSrv(1, "Sweden #1", "Vortex", "VLESS TCP", "se1.example-edge.test", 443, true, 54, "ok");
            AddPreviewSrv(2, "Germany #2", "Nordic VPN", "Hysteria 2", "de2.example-node.test", 6443, true, 67, "ok");
            AddPreviewSrv(3, "Latvia #1", "Vortex", "VLESS gRPC", "lv1.example-edge.test", 7443, true, 146, "ok");
            AddPreviewSrv(4, "UK London #1", "Nordic VPN", "VMess", "uk1.example-node.test", 443, true, 198, "ok");
            AddPreviewSrv(5, "USA New York", "Nordic VPN", "VLESS TCP", "us1.example-node.test", 443, true, 342, "ok");
            AddPreviewSrv(6, "Canada #1", "Vortex", "Hysteria 2", "ca1.example-edge.test", 6443, false, 0, "timeout");
            AddPreviewSrv(7, "Germany #1", "Vortex", "Trojan", "de1.example-edge.test", 443, false, 0, "refused");
            AddPreviewSrv(8, "Japan Tokyo", "Nordic VPN", "Shadowsocks", "jp1.example-node.test", 8388, false, 0, "timeout");

            _logs.Clear();
            AppendLog(
                "Подключено к клиенту Happ (PID 14284). Сканирование памяти инициализировано.",
                "Attached to Happ client (PID 14284). Memory scanning initialized.");
            AppendLog(
                "Извлечено 95 узлов из 2 подписок (Nordic VPN, Vortex).",
                "Extracted 95 raw server configs across 2 subscriptions (Nordic VPN, Vortex).");
            AppendLog(
                "Параллельная проверка TCP/QUIC завершена за 0.42с (рабочих 6, недоступных 3).",
                "Completed parallel TCP/QUIC latency check in 0.42s (6 alive, 3 unreachable).");

            RebuildShell();
        }

        private void AddPreviewSrv(int idx, string name, string sub, string protoLabel, string addr, int port, bool alive, int rtt, string status)
        {
            ServerViewModel sv = new ServerViewModel();
            sv.Idx = idx;
            sv.Name = name;
            sv.Subscription = sub;
            sv.ProtoLabel = protoLabel;
            sv.Address = addr;
            sv.Port = port;
            sv.Endpoint = addr + ":" + port;
            sv.PingChecked = true;
            sv.PingAlive = alive;
            sv.PingRttMs = rtt;
            sv.PingStatus = status;
            ApplyPingVisuals(sv);
            _servers.Add(sv);
        }

        public void RenderPreviewToPng(string outPath, bool lightMode)
        {
            RenderPreviewToPng(outPath, lightMode, "ru");
        }

        public void RenderPreviewToPng(string outPath, bool lightMode, string lang)
        {
            _lang = (lang == "en") ? "en" : "ru";
            _theme = lightMode ? AppTheme.CreateLight() : AppTheme.CreateDark();
            PopulatePreviewData();

            FrameworkElement root = _frameBorder;
            Size sz = new Size(1040, 690);
            root.Width = sz.Width;
            root.Height = sz.Height;
            root.Measure(sz);
            root.Arrange(new Rect(new Point(0, 0), sz));
            root.UpdateLayout();

            RenderTargetBitmap rtb = new RenderTargetBitmap(1040, 690, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(root);

            string dir = System.IO.Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
            {
                encoder.Save(fs);
            }
        }

        public static void RenderConfigPreviewToPng(string outPath, bool lightMode)
        {
            AppTheme theme = lightMode ? AppTheme.CreateLight() : AppTheme.CreateDark();
            List<ConfigFieldItem> fields = new List<ConfigFieldItem>();
            fields.Add(new ConfigFieldItem { Label = "Название", Value = "Finland #1" });
            fields.Add(new ConfigFieldItem { Label = "Подписка", Value = "Nordic VPN" });
            fields.Add(new ConfigFieldItem { Label = "Протокол", Value = "VLESS" });
            fields.Add(new ConfigFieldItem { Label = "Транспорт", Value = "tcp" });
            fields.Add(new ConfigFieldItem { Label = "Адрес", Value = "fi1.example-node.test" });
            fields.Add(new ConfigFieldItem { Label = "Порт", Value = "443" });
            fields.Add(new ConfigFieldItem { Label = "UUID", Value = "00000000-0000-0000-0000-000000000001" });
            fields.Add(new ConfigFieldItem { Label = "Безопасность", Value = "reality" });
            fields.Add(new ConfigFieldItem { Label = "SNI", Value = "sni.example.com" });
            fields.Add(new ConfigFieldItem { Label = "Fingerprint", Value = "chrome" });
            fields.Add(new ConfigFieldItem { Label = "PublicKey (pbk)", Value = "<PUBLIC_KEY_PLACEHOLDER>" });
            fields.Add(new ConfigFieldItem { Label = "ShortID (sid)", Value = "abcd1234" });
            fields.Add(new ConfigFieldItem { Label = "Flow", Value = "xtls-rprx-vision" });

            ServerConfigDialog dlg = new ServerConfigDialog(
                null,
                theme,
                "Finland #1",
                "Nordic VPN • VLESS (tcp)",
                "vless://00000000-0000-0000-0000-000000000001@fi1.example-node.test:443?encryption=none&security=reality&type=tcp#Finland%20%231",
                "{\n  \"remarks\": \"Finland #1\",\n  \"outbounds\": []\n}",
                fields);
            dlg.RenderPreviewToPng(outPath);
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> d, string key)
        {
            if (d != null && d.ContainsKey(key))
                return d[key] as Dictionary<string, object>;
            return null;
        }

        private static IList GetList(Dictionary<string, object> d, string key)
        {
            if (d != null && d.ContainsKey(key))
                return d[key] as IList;
            return null;
        }

        private static string GetStr(Dictionary<string, object> d, string key, string fallback)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null)
                return d[key].ToString();
            return fallback;
        }

        private static int GetInt(Dictionary<string, object> d, string key, int fallback)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null)
            {
                try { return Convert.ToInt32(d[key]); } catch { }
            }
            return fallback;
        }

        private static double GetDouble(Dictionary<string, object> d, string key, double fallback)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null)
            {
                try { return Convert.ToDouble(d[key], CultureInfo.InvariantCulture); } catch { }
            }
            return fallback;
        }

        private static bool GetBool(Dictionary<string, object> d, string key, bool fallback)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null)
            {
                try { return Convert.ToBoolean(d[key]); } catch { }
            }
            return fallback;
        }
    }
}
