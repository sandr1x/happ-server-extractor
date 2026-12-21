using System;
using System.IO;
using System.Text;
using System.Windows;
using HappServerExtractorCore;

namespace HappServerExtractorUI
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            string appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);

            // Native pure C# CLI flags (--quick, --full, --sub, --status, --diagnose, --clean, --help)
            if (CliRunner.HasCliFlags(args))
            {
                return CliRunner.Run(appDir, args);
            }

            AppTheme.InitFonts(appDir);
            UiFactory.InitIcons(appDir);

            // Hidden PNG preview render mode for visual UI verification
            if (args != null && args.Length >= 2 &&
                (args[0].Equals("--render-preview", StringComparison.OrdinalIgnoreCase) ||
                 args[0].Equals("--render-preview-light", StringComparison.OrdinalIgnoreCase) ||
                 args[0].Equals("--render-preview-en", StringComparison.OrdinalIgnoreCase) ||
                 args[0].Equals("--render-preview-en-light", StringComparison.OrdinalIgnoreCase)))
            {
                bool light = args[0].Equals("--render-preview-light", StringComparison.OrdinalIgnoreCase) ||
                             args[0].Equals("--render-preview-en-light", StringComparison.OrdinalIgnoreCase);
                string lang = (args[0].Equals("--render-preview-en", StringComparison.OrdinalIgnoreCase) ||
                               args[0].Equals("--render-preview-en-light", StringComparison.OrdinalIgnoreCase)) ? "en" : "ru";
                string outPath = args[1];
                try
                {
                    MainWindow win = new MainWindow(appDir, true);
                    win.RenderPreviewToPng(outPath, light, lang);
                    return 0;
                }
                catch (Exception ex)
                {
                    File.WriteAllText(outPath + ".err.txt", ex.ToString(), Encoding.UTF8);
                    return 2;
                }
            }

            // Hidden PNG preview render mode for server config dialog
            if (args != null && args.Length >= 2 &&
                args[0].Equals("--render-config-preview", StringComparison.OrdinalIgnoreCase))
            {
                string outPath = args[1];
                try
                {
                    MainWindow.RenderConfigPreviewToPng(outPath, false);
                    return 0;
                }
                catch (Exception ex)
                {
                    File.WriteAllText(outPath + ".err.txt", ex.ToString(), Encoding.UTF8);
                    return 2;
                }
            }

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow mainWindow = new MainWindow(appDir, false);
            app.Run(mainWindow);
            return 0;
        }
    }
}
