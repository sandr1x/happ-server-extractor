using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace HappServerExtractorUI
{
    public class AppTheme
    {
        public static FontFamily FontDisplay = new FontFamily("Segoe UI");
        public static FontFamily FontUi = new FontFamily("Segoe UI");
        public static FontFamily FontMono = new FontFamily("Consolas");
        private static bool _fontsLoaded = false;

        public static void InitFonts(string appDir)
        {
            if (_fontsLoaded)
                return;
            _fontsLoaded = true;

            try
            {
                string fontsDir = EmbeddedAssets.ResolveFontsDirectory(appDir);
                if (!string.IsNullOrEmpty(fontsDir) && Directory.Exists(fontsDir) && File.Exists(Path.Combine(fontsDir, "Geist-Regular.ttf")))
                {
                    string uriStr = new Uri(fontsDir.TrimEnd('\\', '/') + Path.DirectorySeparatorChar).AbsoluteUri;
                    Uri baseUri = new Uri(uriStr, UriKind.Absolute);
                    FontFamily geist = new FontFamily(baseUri, "./#Geist, Segoe UI, Segoe UI Emoji, Segoe UI Symbol");
                    FontFamily geistMono = new FontFamily(baseUri, "./#Geist Mono, Consolas, Segoe UI Emoji");
                    FontDisplay = geist;
                    FontUi = geist;
                    FontMono = geistMono;
                    return;
                }
            }
            catch { }

            FontDisplay = new FontFamily("Segoe UI, Segoe UI Emoji");
            FontUi = new FontFamily("Segoe UI, Segoe UI Emoji");
            FontMono = new FontFamily("Consolas, Segoe UI Emoji");
        }

        public bool IsDark;

        // Surfaces & borders
        public Brush WindowBg;
        public Brush WindowFrameBorder;
        public Brush TopBarBg;
        public Brush TopBarBorder;
        public Brush CardBg;
        public Brush CardBorder;
        public Brush DividerBrush;
        public Brush HeroBg;
        public Brush HeroBorder;

        public Brush TableBg;
        public Brush TableHeaderBg;
        public Brush TableHeaderHoverBg;
        public Brush TableRowBorder;
        public Brush TableRowHoverBg;
        public Brush TableRowSelBg;
        public Brush TableRowSelBorder;
        public Brush TableFooterBg;

        public Brush LogHeaderBg;
        public Brush LogBodyBg;

        public Brush InputBg;
        public Brush InputBorder;

        // Segmented controls & tabs
        public Brush SegBg;
        public Brush SegBorder;
        public Brush SegDivider;
        public Brush SegActiveBg;
        public Brush SegActiveBorder;
        public Brush SegActiveFg;

        public Brush SubTabBg;
        public Brush SubTabHoverBg;
        public Brush SubTabBorder;
        public Brush SubTabActiveBg;
        public Brush SubTabActiveBorder;
        public Brush SubTabActiveFg;

        public Brush FilterActiveBg;
        public Brush FilterActiveFg;

        // Buttons
        public Brush AccentBtnBg;
        public Brush AccentBtnHover;
        public Brush AccentBtnFg;
        public Brush AccentBtnBorder;

        public Brush ExportBtnBg;
        public Brush ExportBtnHover;
        public Brush ExportBtnFg;
        public Brush ExportBtnBorder;

        public Brush SecondaryBtnBg;
        public Brush SecondaryBtnHover;
        public Brush SecondaryBtnFg;
        public Brush SecondaryBtnBorder;

        // Shared compatibility tokens (dialogs & helpers)
        public Brush RowBg;
        public Brush RowHoverBg;
        public Brush RowBorder;
        public Brush NavActiveBg;

        // Hardware toggle switches
        public Brush ToggleOnTrackBg;
        public Brush ToggleOnTrackBorder;
        public Brush ToggleOnKnob;
        public Brush ToggleOffTrackBg;
        public Brush ToggleOffTrackBorder;
        public Brush ToggleOffKnob;

        // Text & semantic colors
        public Brush TextPrimary;
        public Brush TextSecondary;
        public Brush TextMuted;

        public Brush AmberFg;
        public Brush AmberBg;
        public Brush AmberBorder;

        public Brush EmeraldFg;
        public Brush EmeraldBg;
        public Brush EmeraldBorder;
        public Brush EmeraldDot;

        public Brush RoseFg;
        public Brush RoseBg;
        public Brush RoseBorder;

        public Brush LogoAmber;
        public Brush LogoGlow;

        // Glow & interactive ring hex colors
        public string GlowHex;
        public string PressRingHex;

        // Hex strings for XAML templates (zero hardcoding drift)
        public string TableTextPrimaryHex;
        public string TableTextSecondaryHex;
        public string TableProtoHex;
        public string TableEndpointHex;
        public string HeaderBgHex;
        public string HeaderHoverHex;
        public string HeaderFgHex;
        public string HeaderBorderHex;
        public string HeaderVLineHex;
        public string RowBorderHex;
        public string RowHoverHex;
        public string RowSelBgHex;
        public string RowSelBorderHex;
        public string ScrollThumbHex;
        public string ScrollThumbHoverHex;

        public static Color C(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        public static SolidColorBrush B(string hex)
        {
            SolidColorBrush b = new SolidColorBrush(C(hex));
            b.Freeze();
            return b;
        }

        public static LinearGradientBrush Grad(string hex1, string hex2, Point start, Point end)
        {
            LinearGradientBrush g = new LinearGradientBrush(C(hex1), C(hex2), start, end);
            g.Freeze();
            return g;
        }

        public static bool DetectWindowsDarkTheme()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val != null)
                        {
                            int light = Convert.ToInt32(val);
                            return light == 0;
                        }
                    }
                }
            }
            catch { }
            return true;
        }

        public static AppTheme CreateDark()
        {
            AppTheme t = new AppTheme();
            t.IsDark = true;

            t.WindowBg = B("#181713");
            t.WindowFrameBorder = B("#3A3934");
            t.TopBarBg = B("#22211D");
            t.TopBarBorder = B("#34332E");
            t.CardBg = B("#22211D");
            t.CardBorder = B("#383732");
            t.DividerBrush = B("#32312C");
            t.HeroBg = Grad("#25241F", "#201F1B", new Point(0, 0), new Point(0, 1));
            t.HeroBorder = B("#3A3933");

            t.TableBg = B("#181814");
            t.TableHeaderBg = B("#262520");
            t.TableHeaderHoverBg = B("#2F2E28");
            t.TableRowBorder = B("#2B2A24");
            t.TableRowHoverBg = B("#22211C");
            t.TableRowSelBg = B("#2C2314");
            t.TableRowSelBorder = B("#8F6218");
            t.TableFooterBg = B("#23221E");

            t.LogHeaderBg = B("#23221E");
            t.LogBodyBg = B("#1A1915");

            t.InputBg = B("#1F1E1A");
            t.InputBorder = B("#3A3934");

            t.SegBg = B("#1C1B17");
            t.SegBorder = B("#383732");
            t.SegDivider = B("#383732");
            t.SegActiveBg = B("#1C1B17");
            t.SegActiveBorder = B("#E5A222");
            t.SegActiveFg = B("#F5B030");

            t.SubTabBg = B("#1C1B17");
            t.SubTabHoverBg = B("#272621");
            t.SubTabBorder = B("#383732");
            t.SubTabActiveBg = B("#181713");
            t.SubTabActiveBorder = B("#E5A222");
            t.SubTabActiveFg = B("#F5B030");

            t.FilterActiveBg = B("#34332E");
            t.FilterActiveFg = B("#ECEAE2");

            t.AccentBtnBg = Grad("#F6A81E", "#E5940A", new Point(0, 0), new Point(0, 1));
            t.AccentBtnHover = Grad("#FFBA38", "#F09F15", new Point(0, 0), new Point(0, 1));
            t.AccentBtnFg = B("#161511");
            t.AccentBtnBorder = B("#FCBE42");

            t.ExportBtnBg = B("#181713");
            t.ExportBtnHover = B("#262520");
            t.ExportBtnFg = B("#F5B030");
            t.ExportBtnBorder = B("#E5A222");

            t.SecondaryBtnBg = B("#33322D");
            t.SecondaryBtnHover = B("#403F39");
            t.SecondaryBtnFg = B("#E2E0D8");
            t.SecondaryBtnBorder = B("#4A4943");

            t.RowBg = B("#2B2A25");
            t.RowHoverBg = B("#35342E");
            t.RowBorder = B("#3E3D37");
            t.NavActiveBg = B("#383732");

            t.ToggleOnTrackBg = B("#593E14");
            t.ToggleOnTrackBorder = B("#BA811E");
            t.ToggleOnKnob = B("#F5A623");
            t.ToggleOffTrackBg = B("#1B1A16");
            t.ToggleOffTrackBorder = B("#44433D");
            t.ToggleOffKnob = B("#6E6C64");

            t.TextPrimary = B("#E8E6DE");
            t.TextSecondary = B("#B0AEA4");
            t.TextMuted = B("#828077");

            t.AmberFg = B("#E9A832");
            t.AmberBg = B("#3B2B13");
            t.AmberBorder = B("#CF8F1C");

            t.EmeraldFg = B("#62CA84");
            t.EmeraldBg = B("#202F22");
            t.EmeraldBorder = B("#35513A");
            t.EmeraldDot = B("#5EE07F");

            t.RoseFg = B("#D86C6C");
            t.RoseBg = B("#2D1B1A");
            t.RoseBorder = B("#5C2E2B");

            t.LogoAmber = B("#F5A623");
            t.LogoGlow = B("#55F5A623");
            t.GlowHex = "#F5A623";
            t.PressRingHex = "#FFBE3D";

            t.TableTextPrimaryHex = "#E6E4DC";
            t.TableTextSecondaryHex = "#B8B6AC";
            t.TableProtoHex = "#D8D6CC";
            t.TableEndpointHex = "#DAD8CE";
            t.HeaderBgHex = "#262520";
            t.HeaderHoverHex = "#2F2E28";
            t.HeaderFgHex = "#DDDCD2";
            t.HeaderBorderHex = "#3A3934";
            t.HeaderVLineHex = "#3D3C36";
            t.RowBorderHex = "#2B2A24";
            t.RowHoverHex = "#22211C";
            t.RowSelBgHex = "#2C2314";
            t.RowSelBorderHex = "#8F6218";
            t.ScrollThumbHex = "#44433D";
            t.ScrollThumbHoverHex = "#5E5D55";
            return t;
        }

        public static AppTheme CreateLight()
        {
            AppTheme t = new AppTheme();
            t.IsDark = false;

            t.WindowBg = B("#EAE7E1");
            t.WindowFrameBorder = B("#C4C0B7");
            t.TopBarBg = B("#F3F1EC");
            t.TopBarBorder = B("#D5D1C8");
            t.CardBg = B("#F8F7F4");
            t.CardBorder = B("#D4D0C7");
            t.DividerBrush = B("#E2DFD7");
            t.HeroBg = Grad("#FAF9F6", "#F2EFE9", new Point(0, 0), new Point(0, 1));
            t.HeroBorder = B("#D0CCC2");

            t.TableBg = B("#FFFFFF");
            t.TableHeaderBg = B("#EFECE5");
            t.TableHeaderHoverBg = B("#E5E1D8");
            t.TableRowBorder = B("#ECE9E2");
            t.TableRowHoverBg = B("#F6F4EF");
            t.TableRowSelBg = B("#FDF2DC");
            t.TableRowSelBorder = B("#DCA02C");
            t.TableFooterBg = B("#F3F1EC");

            t.LogHeaderBg = B("#F3F1EC");
            t.LogBodyBg = B("#FAF9F6");

            t.InputBg = B("#FFFFFF");
            t.InputBorder = B("#CCC8BE");

            t.SegBg = B("#E9E6DF");
            t.SegBorder = B("#CFCBC1");
            t.SegDivider = B("#CFCBC1");
            t.SegActiveBg = B("#E9E6DF");
            t.SegActiveBorder = B("#D69012");
            t.SegActiveFg = B("#9C5D04");

            t.SubTabBg = B("#F6F4EF");
            t.SubTabHoverBg = B("#ECE9E1");
            t.SubTabBorder = B("#CFCBC1");
            t.SubTabActiveBg = B("#EAE7E1");
            t.SubTabActiveBorder = B("#D69012");
            t.SubTabActiveFg = B("#9C5D04");

            t.FilterActiveBg = B("#FFFFFF");
            t.FilterActiveFg = B("#1B1A17");

            t.AccentBtnBg = Grad("#F3A114", "#E28E06", new Point(0, 0), new Point(0, 1));
            t.AccentBtnHover = Grad("#FCA91C", "#EC980E", new Point(0, 0), new Point(0, 1));
            t.AccentBtnFg = B("#171612");
            t.AccentBtnBorder = B("#C97E06");

            t.ExportBtnBg = B("#F5F3EE");
            t.ExportBtnHover = B("#EAE6DD");
            t.ExportBtnFg = B("#9C5D04");
            t.ExportBtnBorder = B("#D69012");

            t.SecondaryBtnBg = B("#E6E3DC");
            t.SecondaryBtnHover = B("#DBD7CE");
            t.SecondaryBtnFg = B("#262420");
            t.SecondaryBtnBorder = B("#C6C2B8");

            t.RowBg = B("#EDEAE3");
            t.RowHoverBg = B("#E2DFD7");
            t.RowBorder = B("#CCC8BE");
            t.NavActiveBg = B("#FFFFFF");

            t.ToggleOnTrackBg = B("#F7E0B5");
            t.ToggleOnTrackBorder = B("#D18B10");
            t.ToggleOnKnob = B("#E28E06");
            t.ToggleOffTrackBg = B("#DCD8CF");
            t.ToggleOffTrackBorder = B("#BDB8AD");
            t.ToggleOffKnob = B("#7A776F");

            t.TextPrimary = B("#1D1C19");
            t.TextSecondary = B("#55524B");
            t.TextMuted = B("#838077");

            t.AmberFg = B("#B36C04");
            t.AmberBg = B("#FDF2DC");
            t.AmberBorder = B("#D9971F");

            t.EmeraldFg = B("#1B8743");
            t.EmeraldBg = B("#E3F2E7");
            t.EmeraldBorder = B("#99CFA7");
            t.EmeraldDot = B("#22A050");

            t.RoseFg = B("#C23B3B");
            t.RoseBg = B("#FCECEC");
            t.RoseBorder = B("#E6B0B0");

            t.LogoAmber = B("#D98806");
            t.LogoGlow = B("#40D98806");
            t.GlowHex = "#E0920C";
            t.PressRingHex = "#E59812";

            t.TableTextPrimaryHex = "#1D1C19";
            t.TableTextSecondaryHex = "#5A5750";
            t.TableProtoHex = "#35332E";
            t.TableEndpointHex = "#3E3C36";
            t.HeaderBgHex = "#EFECE5";
            t.HeaderHoverHex = "#E5E1D8";
            t.HeaderFgHex = "#46443E";
            t.HeaderBorderHex = "#D4D0C7";
            t.HeaderVLineHex = "#D4D0C7";
            t.RowBorderHex = "#ECE9E2";
            t.RowHoverHex = "#F6F4EF";
            t.RowSelBgHex = "#FDF2DC";
            t.RowSelBorderHex = "#DCA02C";
            t.ScrollThumbHex = "#C4C0B7";
            t.ScrollThumbHoverHex = "#A6A298";
            return t;
        }
    }
}
