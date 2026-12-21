using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace HappServerExtractorUI
{
    public static class UiFactory
    {
        // Иконки в сетке 24×24 (геометрия в стиле Lucide, контурные линии)
        public const string IconZap = "M13.5,2 L4,14 L11,14 L10.5,22 L20,10 L13,10 Z";
        public const string IconBolt = IconZap;
        public const string IconSun = "M12,8 A4,4 0 1,0 12,16 A4,4 0 1,0 12,8 Z M12,2 L12,4 M12,20 L12,22 M4.93,4.93 L6.34,6.34 M17.66,17.66 L19.07,19.07 M2,12 L4,12 M20,12 L22,12 M6.34,17.66 L4.93,19.07 M19.07,4.93 L17.66,6.34";
        public const string IconMoon = "M12,3 A6,6 0 0,0 21,12 A9,9 0 1,1 12,3 Z";
        public const string IconFolder = "M20,20 A2,2 0 0,0 22,18 L22,8 A2,2 0 0,0 20,6 L12.1,6 A2,2 0 0,1 10.4,5.1 L9.6,3.9 A2,2 0 0,0 7.9,3 L4,3 A2,2 0 0,0 2,5 L2,18 A2,2 0 0,0 4,20 Z";
        public const string IconImport = "M21,15 L21,19 A2,2 0 0,1 19,21 L5,21 A2,2 0 0,1 3,19 L3,15 M7,10 L12,15 L17,10 M12,15 L12,3";
        public const string IconShieldCheck = "M20,13 C20,18 16.5,20.5 12.34,21.95 A1,1 0 0,1 11.67,21.94 C7.5,20.5 4,18 4,13 L4,6 A1,1 0 0,1 5,5 C7,5 9.5,3.8 11.24,2.28 A1.17,1.17 0 0,1 12.76,2.28 C14.51,3.79 17,5 19,5 A1,1 0 0,1 20,6 Z M9,12 L11,14 L15,10";
        public const string IconDiag = IconShieldCheck;
        public const string IconCopy = "M10,8 L20,8 A2,2 0 0,1 22,10 L22,20 A2,2 0 0,1 20,22 L10,22 A2,2 0 0,1 8,20 L8,10 A2,2 0 0,1 10,8 Z M4,16 C2.9,16 2,15.1 2,14 L2,4 C2,2.9 2.9,2 4,2 L14,2 C15.1,2 16,2.9 16,4";
        public const string IconSearch = "M11,3 A8,8 0 1,0 11,19 A8,8 0 1,0 11,3 Z M21,21 L16.65,16.65";
        public const string IconServer = "M4,3 L20,3 A2,2 0 0,1 22,5 L22,9 A2,2 0 0,1 20,11 L4,11 A2,2 0 0,1 2,9 L2,5 A2,2 0 0,1 4,3 Z M4,13 L20,13 A2,2 0 0,1 22,15 L22,19 A2,2 0 0,1 20,21 L4,21 A2,2 0 0,1 2,19 L2,15 A2,2 0 0,1 4,13 Z M6,7 L6.01,7 M6,17 L6.01,17";
        public const string IconCheck = "M20,6 L9,17 L4,12";
        public const string IconWinMin = "M5,12 L19,12";
        public const string IconWinMax = "M5,5 L19,5 L19,19 L5,19 Z";
        public const string IconWinRestore = "M8,4 L20,4 L20,16 M4,8 L16,8 L16,20 L4,20 Z";
        public const string IconWinClose = "M6,6 L18,18 M18,6 L6,18";

        private static string _glowHex = "#F5A623";
        private static string _pressRingHex = "#FFB938";
        private static string _iconsDir = "";
        private static readonly Dictionary<string, ControlTemplate> _tplCache = new Dictionary<string, ControlTemplate>();
        private static readonly Dictionary<string, BitmapImage> _imgCache = new Dictionary<string, BitmapImage>();

        public static void UseTheme(AppTheme theme)
        {
            _glowHex = theme.GlowHex;
            _pressRingHex = theme.PressRingHex;
        }

        public static void InitIcons(string appDir)
        {
            if (string.IsNullOrEmpty(appDir))
                return;
            string dir = System.IO.Path.Combine(appDir, "assets", "icons");
            if (!string.Equals(_iconsDir, dir, StringComparison.OrdinalIgnoreCase))
            {
                _iconsDir = dir;
                _imgCache.Clear();
            }
        }

        public static UIElement MakeImageIcon(string fileName, double size)
        {
            if (string.IsNullOrEmpty(fileName))
                return null;
            string cacheKey = (!string.IsNullOrEmpty(_iconsDir) ? _iconsDir : "<embedded>") + "|" + fileName;
            BitmapImage bmp;
            if (!_imgCache.TryGetValue(cacheKey, out bmp))
            {
                byte[] bytes = null;
                if (!string.IsNullOrEmpty(_iconsDir))
                {
                    string fullPath = System.IO.Path.Combine(_iconsDir, fileName);
                    if (File.Exists(fullPath))
                    {
                        try { bytes = File.ReadAllBytes(fullPath); }
                        catch { bytes = null; }
                    }
                }
                if (bytes == null)
                {
                    bytes = EmbeddedAssets.GetResourceBytes(fileName);
                }
                if (bytes == null || bytes.Length == 0)
                    return null;

                try
                {
                    bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = new MemoryStream(bytes);
                    bmp.EndInit();
                    bmp.Freeze();
                    _imgCache[cacheKey] = bmp;
                }
                catch
                {
                    return null;
                }
            }

            Image img = new Image();
            img.Source = bmp;
            img.Width = size;
            img.Height = size;
            img.Stretch = Stretch.Uniform;
            img.VerticalAlignment = VerticalAlignment.Center;
            img.HorizontalAlignment = HorizontalAlignment.Center;
            img.SnapsToDevicePixels = true;
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }

        private static string F(double v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        // Контурная иконка: thickness задаётся в реальных пикселях на экране
        public static UIElement MakeIcon(string pathData, Brush stroke, double size, double thickness, bool filled)
        {
            System.Windows.Shapes.Path p = new System.Windows.Shapes.Path();
            p.Data = Geometry.Parse(pathData);
            if (filled)
            {
                p.Fill = stroke;
            }
            else
            {
                p.Stroke = stroke;
                p.StrokeThickness = thickness * 24.0 / size;
                p.StrokeStartLineCap = PenLineCap.Round;
                p.StrokeEndLineCap = PenLineCap.Round;
                p.StrokeLineJoin = PenLineJoin.Round;
            }

            Canvas c = new Canvas();
            c.Width = 24;
            c.Height = 24;
            c.Children.Add(p);

            Viewbox vb = new Viewbox();
            vb.Width = size;
            vb.Height = size;
            vb.Stretch = Stretch.Uniform;
            vb.Child = c;
            vb.VerticalAlignment = VerticalAlignment.Center;
            vb.HorizontalAlignment = HorizontalAlignment.Center;
            vb.SnapsToDevicePixels = true;
            return vb;
        }

        // Логотип в шапке окна: чёткий 256px PNG из assets/icons без мыльного DropShadowEffect на растре
        public static UIElement MakeAmberLogo(AppTheme theme)
        {
            UIElement imgEl = MakeImageIcon(theme.IsDark ? "logo_dark.png" : "logo_light.png", 24);
            if (imgEl != null)
                return imgEl;

            Canvas c = new Canvas();
            c.Width = 24;
            c.Height = 24;

            Brush stroke = theme.LogoAmber;
            const double sw = 1.55;

            System.Windows.Shapes.Path bolt = new System.Windows.Shapes.Path();
            bolt.Data = Geometry.Parse("M13.4,3 L7.6,12.6 L11.6,12.6 L10.6,21 L16.4,11.4 L12.4,11.4 Z");
            bolt.Stroke = stroke;
            bolt.StrokeThickness = sw;
            bolt.StrokeLineJoin = PenLineJoin.Round;
            c.Children.Add(bolt);

            System.Windows.Shapes.Path traces = new System.Windows.Shapes.Path();
            traces.Data = Geometry.Parse("M6.17,7.37 L9.4,9.6 M14.6,14.4 L17.83,16.63");
            traces.Stroke = stroke;
            traces.StrokeThickness = sw;
            traces.StrokeStartLineCap = PenLineCap.Round;
            traces.StrokeEndLineCap = PenLineCap.Round;
            c.Children.Add(traces);

            System.Windows.Shapes.Path rings = new System.Windows.Shapes.Path();
            GeometryGroup gg = new GeometryGroup();
            gg.Children.Add(new EllipseGeometry(new Point(4.2, 6.0), 2.4, 2.4));
            gg.Children.Add(new EllipseGeometry(new Point(19.8, 18.0), 2.4, 2.4));
            rings.Data = gg;
            rings.Stroke = stroke;
            rings.StrokeThickness = sw;
            c.Children.Add(rings);

            DropShadowEffect glow = new DropShadowEffect();
            glow.Color = ((SolidColorBrush)stroke).Color;
            glow.BlurRadius = 6;
            glow.ShadowDepth = 0;
            glow.Opacity = theme.IsDark ? 0.45 : 0.2;
            c.Effect = glow;

            Viewbox vb = new Viewbox();
            vb.Width = 22;
            vb.Height = 22;
            vb.Child = c;
            vb.VerticalAlignment = VerticalAlignment.Center;
            return vb;
        }

        // Иконка диагностики: белый/чёрный пульс под текущую тему (с векторным fallback)
        public static UIElement MakeDiagIcon(AppTheme theme, double size)
        {
            UIElement imgEl = MakeImageIcon(theme.IsDark ? "diag_dark.png" : "diag_light.png", size);
            if (imgEl != null)
                return imgEl;
            return MakeIcon(IconShieldCheck, theme.TextSecondary, size, 1.45, false);
        }

        public static Border MakeCard(Brush bg, Brush border, double radius, Thickness padding)
        {
            Border b = new Border();
            b.Background = bg;
            b.BorderBrush = border;
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(radius);
            b.Padding = padding;
            b.SnapsToDevicePixels = true;
            return b;
        }

        public static Border MakeHairlineDivider(Brush brush, double height)
        {
            Border d = new Border();
            d.Width = 1;
            d.Height = height;
            d.Background = brush;
            d.VerticalAlignment = VerticalAlignment.Center;
            d.SnapsToDevicePixels = true;
            return d;
        }

        public static Border MakePill(string text, Brush bg, Brush border, Brush fg, double fontSize, FontWeight weight)
        {
            Border b = new Border();
            b.Background = bg;
            b.BorderBrush = border;
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(4);
            b.Padding = new Thickness(7, 2, 7, 2);
            b.VerticalAlignment = VerticalAlignment.Center;
            b.SnapsToDevicePixels = true;

            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.Foreground = fg;
            tb.FontFamily = AppTheme.FontUi;
            tb.FontSize = fontSize;
            tb.FontWeight = weight;
            tb.VerticalAlignment = VerticalAlignment.Center;
            b.Child = tb;
            return b;
        }

        // ---------------- Плавный тумблер с пружинящим ходом ----------------
        public static Button MakeHardwareToggle(bool isOn, string label, AppTheme theme, Action<bool> onChanged)
        {
            const double trackW = 34, trackH = 18, knobD = 12, inset = 3;
            const double travel = trackW - inset * 2 - knobD; // 16
            const double stretch = 4;
            bool[] state = new bool[] { isOn };

            Color knobOn = ((SolidColorBrush)theme.ToggleOnKnob).Color;
            Color knobOff = ((SolidColorBrush)theme.ToggleOffKnob).Color;
            Color lblOn = ((SolidColorBrush)theme.TextPrimary).Color;
            Color lblOff = ((SolidColorBrush)theme.TextSecondary).Color;

            Grid track = new Grid();
            track.Width = trackW;
            track.Height = trackH;
            track.VerticalAlignment = VerticalAlignment.Center;

            Border offTrack = new Border();
            offTrack.CornerRadius = new CornerRadius(trackH / 2);
            offTrack.BorderThickness = new Thickness(1);
            offTrack.Background = theme.ToggleOffTrackBg;
            offTrack.BorderBrush = theme.ToggleOffTrackBorder;
            track.Children.Add(offTrack);

            Border onTrack = new Border();
            onTrack.CornerRadius = new CornerRadius(trackH / 2);
            onTrack.BorderThickness = new Thickness(1);
            onTrack.Background = theme.ToggleOnTrackBg;
            onTrack.BorderBrush = theme.ToggleOnTrackBorder;
            onTrack.Opacity = isOn ? 1 : 0;
            DropShadowEffect trackGlow = new DropShadowEffect();
            trackGlow.Color = knobOn;
            trackGlow.BlurRadius = 8;
            trackGlow.ShadowDepth = 0;
            trackGlow.Opacity = theme.IsDark ? 0.35 : 0.18;
            onTrack.Effect = trackGlow;
            track.Children.Add(onTrack);

            SolidColorBrush knobBrush = new SolidColorBrush(isOn ? knobOn : knobOff);
            Border knob = new Border();
            knob.Width = knobD;
            knob.Height = knobD;
            knob.CornerRadius = new CornerRadius(knobD / 2);
            knob.Background = knobBrush;
            knob.HorizontalAlignment = HorizontalAlignment.Left;
            knob.VerticalAlignment = VerticalAlignment.Center;
            knob.Margin = new Thickness(inset, 0, 0, 0);
            TranslateTransform tt = new TranslateTransform(isOn ? travel : 0, 0);
            knob.RenderTransform = tt;
            DropShadowEffect knobShadow = new DropShadowEffect();
            knobShadow.Color = Colors.Black;
            knobShadow.BlurRadius = 3;
            knobShadow.ShadowDepth = 1;
            knobShadow.Direction = 270;
            knobShadow.Opacity = theme.IsDark ? 0.45 : 0.22;
            knob.Effect = knobShadow;
            track.Children.Add(knob);

            SolidColorBrush lblBrush = new SolidColorBrush(isOn ? lblOn : lblOff);
            TextBlock tb = new TextBlock();
            tb.Text = label;
            tb.FontFamily = AppTheme.FontUi;
            tb.FontSize = 12.5;
            tb.Foreground = lblBrush;
            tb.Margin = new Thickness(8, 0, 0, 1);
            tb.VerticalAlignment = VerticalAlignment.Center;

            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            sp.Background = Brushes.Transparent;
            sp.Children.Add(track);
            sp.Children.Add(tb);

            Button btn = new Button();
            btn.Content = sp;
            btn.Cursor = Cursors.Hand;
            btn.FocusVisualStyle = null;
            btn.VerticalAlignment = VerticalAlignment.Center;
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            tpl.VisualTree = cp;
            btn.Template = tpl;

            Duration fast = new Duration(TimeSpan.FromMilliseconds(130));
            Duration slide = new Duration(TimeSpan.FromMilliseconds(320));
            Duration fade = new Duration(TimeSpan.FromMilliseconds(220));

            Action<bool> squeeze = delegate(bool down)
            {
                CubicEase ease = new CubicEase();
                ease.EasingMode = EasingMode.EaseOut;
                DoubleAnimation w = new DoubleAnimation(down ? knobD + stretch : knobD, fast);
                w.EasingFunction = ease;
                knob.BeginAnimation(FrameworkElement.WidthProperty, w);
                double x = state[0] ? (down ? travel - stretch : travel) : 0;
                DoubleAnimation xa = new DoubleAnimation(x, fast);
                xa.EasingFunction = ease;
                tt.BeginAnimation(TranslateTransform.XProperty, xa);
            };

            btn.PreviewMouseLeftButtonDown += delegate { squeeze(true); };
            btn.LostMouseCapture += delegate { if (!btn.IsPressed) squeeze(false); };
            btn.MouseLeave += delegate { if (Mouse.LeftButton != MouseButtonState.Pressed) return; squeeze(false); };

            btn.Click += delegate
            {
                state[0] = !state[0];
                bool on = state[0];

                BackEase spring = new BackEase();
                spring.Amplitude = 0.42;
                spring.EasingMode = EasingMode.EaseOut;
                DoubleAnimation xa = new DoubleAnimation(on ? travel : 0, slide);
                xa.EasingFunction = spring;
                tt.BeginAnimation(TranslateTransform.XProperty, xa);

                CubicEase ease = new CubicEase();
                ease.EasingMode = EasingMode.EaseOut;
                DoubleAnimation wa = new DoubleAnimation(knobD, slide);
                wa.EasingFunction = ease;
                knob.BeginAnimation(FrameworkElement.WidthProperty, wa);

                onTrack.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(on ? 1 : 0, fade));
                knobBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(on ? knobOn : knobOff, fade));
                lblBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(on ? lblOn : lblOff, fade));

                if (onChanged != null)
                    onChanged(on);
            };
            return btn;
        }

        // ---------------- Кнопки: плавный hover, янтарное кольцо и свечение при нажатии ----------------
        public static Button MakeStyledButton(
            object content, Brush bg, Brush hoverBg, Brush fg, Brush border,
            double radius, Thickness padding, double fontSize, FontWeight weight)
        {
            return MakeStyledButton(content, bg, hoverBg, fg, border, 1.0, radius, padding, fontSize, weight, -1, true);
        }

        public static Button MakeStyledButton(
            object content, Brush bg, Brush hoverBg, Brush fg, Brush border, double borderThickness,
            double radius, Thickness padding, double fontSize, FontWeight weight)
        {
            return MakeStyledButton(content, bg, hoverBg, fg, border, borderThickness, radius, padding, fontSize, weight, -1, true);
        }

        // restGlow: постоянное мягкое свечение контура (0..1), -1 = без свечения; pressFx: кольцо + свечение при нажатии
        public static Button MakeStyledButton(
            object content, Brush bg, Brush hoverBg, Brush fg, Brush border, double borderThickness,
            double radius, Thickness padding, double fontSize, FontWeight weight,
            double restGlow, bool pressFx)
        {
            Button btn = new Button();
            btn.Content = content;
            btn.Foreground = fg;
            btn.Background = bg ?? Brushes.Transparent;
            btn.BorderBrush = border ?? Brushes.Transparent;
            btn.BorderThickness = border != null ? new Thickness(borderThickness) : new Thickness(0);
            btn.Tag = hoverBg ?? bg ?? Brushes.Transparent;
            btn.Padding = padding;
            btn.FontFamily = AppTheme.FontUi;
            btn.FontSize = fontSize;
            btn.FontWeight = weight;
            btn.Cursor = Cursors.Hand;
            btn.FocusVisualStyle = null;
            btn.SnapsToDevicePixels = true;
            btn.Template = GetButtonTemplate(radius, restGlow, pressFx);
            return btn;
        }

        private static ControlTemplate GetButtonTemplate(double radius, double restGlow, bool pressFx)
        {
            bool glow = restGlow >= 0;
            string key = F(radius) + "|" + F(restGlow) + "|" + pressFx + "|" + _glowHex + "|" + _pressRingHex;
            ControlTemplate cached;
            if (_tplCache.TryGetValue(key, out cached))
                return cached;

            string R = F(radius);
            string hoverGlow = F(Math.Min(0.9, restGlow + 0.25));
            StringBuilder x = new StringBuilder();
            x.Append("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>");
            x.Append("<Grid x:Name='root' RenderTransformOrigin='0.5,0.5' Background='Transparent'>");
            x.Append("<Grid.RenderTransform><ScaleTransform ScaleX='1' ScaleY='1'/></Grid.RenderTransform>");
            if (glow)
            {
                x.Append("<Border x:Name='glow' CornerRadius='" + R + "' BorderBrush='" + _glowHex + "' BorderThickness='1.5' Margin='-1' Opacity='" + F(restGlow) + "' IsHitTestVisible='False'>");
                x.Append("<Border.Effect><BlurEffect Radius='7'/></Border.Effect></Border>");
            }
            if (pressFx)
            {
                x.Append("<Border x:Name='pglow' CornerRadius='" + R + "' BorderBrush='" + _pressRingHex + "' BorderThickness='1.8' Margin='-1' Opacity='0' IsHitTestVisible='False'>");
                x.Append("<Border.Effect><BlurEffect Radius='6'/></Border.Effect></Border>");
            }
            x.Append("<Border x:Name='fill' CornerRadius='" + R + "' Background='{TemplateBinding Background}'/>");
            x.Append("<Border x:Name='hov' CornerRadius='" + R + "' Background='{Binding Tag, RelativeSource={RelativeSource TemplatedParent}}' Opacity='0' IsHitTestVisible='False'/>");
            x.Append("<Border x:Name='bd' CornerRadius='" + R + "' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' SnapsToDevicePixels='True' IsHitTestVisible='False'/>");
            if (pressFx)
                x.Append("<Border x:Name='ring' CornerRadius='" + R + "' BorderBrush='" + _pressRingHex + "' BorderThickness='1.6' Opacity='0' IsHitTestVisible='False'/>");
            x.Append("<ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='Center' VerticalAlignment='Center' RecognizesAccessKey='False'/>");
            x.Append("</Grid>");

            x.Append("<ControlTemplate.Triggers>");
            x.Append("<Trigger Property='IsMouseOver' Value='True'>");
            x.Append("<Trigger.EnterActions><BeginStoryboard><Storyboard>");
            x.Append("<DoubleAnimation Storyboard.TargetName='hov' Storyboard.TargetProperty='Opacity' To='1' Duration='0:0:0.15'/>");
            if (glow) x.Append("<DoubleAnimation Storyboard.TargetName='glow' Storyboard.TargetProperty='Opacity' To='" + hoverGlow + "' Duration='0:0:0.2'/>");
            x.Append("</Storyboard></BeginStoryboard></Trigger.EnterActions>");
            x.Append("<Trigger.ExitActions><BeginStoryboard><Storyboard>");
            x.Append("<DoubleAnimation Storyboard.TargetName='hov' Storyboard.TargetProperty='Opacity' To='0' Duration='0:0:0.22'/>");
            if (glow) x.Append("<DoubleAnimation Storyboard.TargetName='glow' Storyboard.TargetProperty='Opacity' To='" + F(restGlow) + "' Duration='0:0:0.25'/>");
            x.Append("</Storyboard></BeginStoryboard></Trigger.ExitActions>");
            x.Append("</Trigger>");

            if (pressFx)
            {
                x.Append("<Trigger Property='IsPressed' Value='True'>");
                x.Append("<Trigger.EnterActions><BeginStoryboard><Storyboard>");
                x.Append("<DoubleAnimation Storyboard.TargetName='ring' Storyboard.TargetProperty='Opacity' To='1' Duration='0:0:0.07'/>");
                x.Append("<DoubleAnimation Storyboard.TargetName='pglow' Storyboard.TargetProperty='Opacity' To='0.48' Duration='0:0:0.09'/>");
                x.Append("<DoubleAnimation Storyboard.TargetName='root' Storyboard.TargetProperty='(UIElement.RenderTransform).(ScaleTransform.ScaleX)' To='0.975' Duration='0:0:0.08'/>");
                x.Append("<DoubleAnimation Storyboard.TargetName='root' Storyboard.TargetProperty='(UIElement.RenderTransform).(ScaleTransform.ScaleY)' To='0.975' Duration='0:0:0.08'/>");
                x.Append("</Storyboard></BeginStoryboard></Trigger.EnterActions>");
                x.Append("<Trigger.ExitActions><BeginStoryboard><Storyboard>");
                x.Append("<DoubleAnimation Storyboard.TargetName='ring' Storyboard.TargetProperty='Opacity' To='0' Duration='0:0:0.3'/>");
                x.Append("<DoubleAnimation Storyboard.TargetName='pglow' Storyboard.TargetProperty='Opacity' To='0' Duration='0:0:0.35'/>");
                x.Append("<DoubleAnimation Storyboard.TargetName='root' Storyboard.TargetProperty='(UIElement.RenderTransform).(ScaleTransform.ScaleX)' To='1' Duration='0:0:0.18'/>");
                x.Append("<DoubleAnimation Storyboard.TargetName='root' Storyboard.TargetProperty='(UIElement.RenderTransform).(ScaleTransform.ScaleY)' To='1' Duration='0:0:0.18'/>");
                x.Append("</Storyboard></BeginStoryboard></Trigger.ExitActions>");
                x.Append("</Trigger>");
            }

            x.Append("<Trigger Property='IsEnabled' Value='False'><Setter TargetName='root' Property='Opacity' Value='0.45'/></Trigger>");
            x.Append("</ControlTemplate.Triggers>");
            x.Append("</ControlTemplate>");

            ControlTemplate tpl = (ControlTemplate)XamlReader.Parse(x.ToString());
            _tplCache[key] = tpl;
            return tpl;
        }

        // ---------------- Стили таблицы и скроллбаров ----------------
        public static Style BuildMinimalScrollBarStyle(AppTheme theme)
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>" +
                "<Setter Property='Width' Value='10'/>" +
                "<Setter Property='MinWidth' Value='10'/>" +
                "<Setter Property='Background' Value='Transparent'/>" +
                "<Setter Property='Cursor' Value='Hand'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='ScrollBar'>" +
                "<Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb><Thumb.Template>" +
                "<ControlTemplate TargetType='Thumb'>" +
                "<Border x:Name='thumbBd' Background='" + theme.ScrollThumbHex + "' CornerRadius='4' Margin='2'/>" +
                "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'>" +
                "<Setter TargetName='thumbBd' Property='Background' Value='" + theme.ScrollThumbHoverHex + "'/>" +
                "</Trigger></ControlTemplate.Triggers>" +
                "</ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track>" +
                "</ControlTemplate></Setter.Value></Setter>" +
                "</Style>";
            return (Style)XamlReader.Parse(xaml);
        }

        public static Style BuildColumnHeaderStyle(AppTheme theme, bool showRightBorder)
        {
            string rThick = showRightBorder ? "1" : "0";
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='GridViewColumnHeader'>" +
                "<Setter Property='Background' Value='" + theme.HeaderBgHex + "'/>" +
                "<Setter Property='Foreground' Value='" + theme.HeaderFgHex + "'/>" +
                "<Setter Property='FontSize' Value='12.5'/>" +
                "<Setter Property='FontWeight' Value='Medium'/>" +
                "<Setter Property='HorizontalContentAlignment' Value='Left'/>" +
                "<Setter Property='Cursor' Value='Hand'/>" +
                "<Setter Property='Padding' Value='11,7,8,7'/>" +
                "<Setter Property='SnapsToDevicePixels' Value='True'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='GridViewColumnHeader'>" +
                "<Border x:Name='hdrBd' Background='{TemplateBinding Background}' BorderBrush='" + theme.HeaderBorderHex + "' BorderThickness='0,0,0,1'>" +
                "<Border BorderBrush='" + theme.HeaderVLineHex + "' BorderThickness='0,0," + rThick + ",0' Padding='{TemplateBinding Padding}'>" +
                "<ContentPresenter VerticalAlignment='Center' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'/>" +
                "</Border></Border>" +
                "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'>" +
                "<Setter TargetName='hdrBd' Property='Background' Value='" + theme.HeaderHoverHex + "'/>" +
                "</Trigger></ControlTemplate.Triggers>" +
                "</ControlTemplate></Setter.Value></Setter>" +
                "</Style>";
            Style s = (Style)XamlReader.Parse(xaml);
            s.Setters.Add(new Setter(Control.FontFamilyProperty, AppTheme.FontUi));
            return s;
        }

        public static Style BuildListViewItemStyle(AppTheme theme)
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ListViewItem'>" +
                "<Setter Property='Foreground' Value='" + theme.TableTextPrimaryHex + "'/>" +
                "<Setter Property='FontSize' Value='12'/>" +
                "<Setter Property='Padding' Value='0'/>" +
                "<Setter Property='Margin' Value='0'/>" +
                "<Setter Property='HorizontalContentAlignment' Value='Stretch'/>" +
                "<Setter Property='VerticalContentAlignment' Value='Stretch'/>" +
                "<Setter Property='MinHeight' Value='29'/>" +
                "<Setter Property='SnapsToDevicePixels' Value='True'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='ListViewItem'>" +
                "<Border x:Name='rowBd' Background='Transparent' BorderBrush='" + theme.RowBorderHex + "' BorderThickness='0,0,0,1' Padding='0'>" +
                "<GridViewRowPresenter VerticalAlignment='Stretch' Content='{TemplateBinding Content}' Columns='{TemplateBinding GridView.ColumnCollection}' Margin='0'/>" +
                "</Border>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='rowBd' Property='Background' Value='" + theme.RowHoverHex + "'/></Trigger>" +
                "<Trigger Property='IsSelected' Value='True'>" +
                "<Setter TargetName='rowBd' Property='Background' Value='" + theme.RowSelBgHex + "'/>" +
                "<Setter TargetName='rowBd' Property='BorderBrush' Value='" + theme.RowSelBorderHex + "'/>" +
                "</Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate></Setter.Value></Setter>" +
                "</Style>";
            Style s = (Style)XamlReader.Parse(xaml);
            s.Setters.Add(new Setter(Control.FontFamilyProperty, AppTheme.FontMono));
            return s;
        }

        private static DataTemplate BuildCellTemplate(string path, bool bindForeground, Brush fg, bool mono, FontWeight weight, double fontSize)
        {
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.PaddingProperty, new Thickness(11, 6.0, 8, 6.0));
            bd.SetValue(FrameworkElement.MarginProperty, new Thickness(-6, 0, -6, 0));

            FrameworkElementFactory tb = new FrameworkElementFactory(typeof(TextBlock));
            tb.SetBinding(TextBlock.TextProperty, new Binding(path));
            if (bindForeground)
                tb.SetBinding(TextBlock.ForegroundProperty, new Binding("PingFg"));
            else
                tb.SetValue(TextBlock.ForegroundProperty, fg);
            tb.SetValue(TextBlock.FontFamilyProperty, mono ? AppTheme.FontMono : AppTheme.FontUi);
            tb.SetValue(TextBlock.FontSizeProperty, fontSize);
            tb.SetValue(TextBlock.FontWeightProperty, weight);
            tb.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            tb.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(tb);

            DataTemplate dt = new DataTemplate();
            dt.VisualTree = bd;
            dt.Seal();
            return dt;
        }

        // Пинг — чистый цветной моноширинный текст без рамок
        public static DataTemplate BuildPingTextTemplate(AppTheme theme, bool showRightBorder)
        {
            return BuildCellTemplate("PingText", true, null, true, FontWeights.Medium, 12.0);
        }

        public static DataTemplate BuildCellTextTemplate(string path, string colorHex, bool mono, bool semiBold, AppTheme theme, bool showRightBorder)
        {
            return BuildCellTemplate(path, false, AppTheme.B(colorHex), mono, semiBold ? FontWeights.SemiBold : FontWeights.Normal, mono ? 12.0 : 12.5);
        }
    }
}
