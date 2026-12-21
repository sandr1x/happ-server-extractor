using System;
using System.IO;
using System.Reflection;
using HappServerExtractorCore;

namespace HappServerExtractorUI
{
    public static class EmbeddedAssets
    {
        private static readonly string[] FontResourceNames = new string[]
        {
            "Geist-Regular.ttf",
            "Geist-Medium.ttf",
            "Geist-SemiBold.ttf",
            "Geist-Bold.ttf",
            "GeistMono-Regular.ttf",
            "GeistMono-Medium.ttf",
            "GeistMono-SemiBold.ttf"
        };

        private static string GetCacheRoot()
        {
            return Path.Combine(Path.GetTempPath(), "HappServerExtractor_Assets_" + AppInfo.Version);
        }

        public static Stream GetResourceStream(string resourceName)
        {
            if (string.IsNullOrEmpty(resourceName))
                return null;
            try
            {
                return Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            }
            catch
            {
                return null;
            }
        }

        public static byte[] GetResourceBytes(string resourceName)
        {
            using (Stream s = GetResourceStream(resourceName))
            {
                if (s == null)
                    return null;
                byte[] buf = new byte[s.Length];
                int offset = 0;
                while (offset < buf.Length)
                {
                    int read = s.Read(buf, offset, buf.Length - offset);
                    if (read <= 0)
                        break;
                    offset += read;
                }
                if (offset == buf.Length)
                    return buf;
                byte[] trimmed = new byte[offset];
                Buffer.BlockCopy(buf, 0, trimmed, 0, offset);
                return trimmed;
            }
        }

        private static bool EnsureExtractedFile(string resourceName, string targetPath)
        {
            try
            {
                byte[] data = GetResourceBytes(resourceName);
                if (data == null || data.Length == 0)
                    return false;

                if (File.Exists(targetPath))
                {
                    FileInfo fi = new FileInfo(targetPath);
                    if (fi.Length == data.Length)
                        return true;
                }

                string dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                string tmpPath = targetPath + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".tmp";
                File.WriteAllBytes(tmpPath, data);
                try
                {
                    if (File.Exists(targetPath))
                    {
                        try { File.Delete(targetPath); } catch { }
                    }
                    if (!File.Exists(targetPath))
                        File.Move(tmpPath, targetPath);
                    else
                        File.Delete(tmpPath);
                }
                catch
                {
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                }
                return File.Exists(targetPath);
            }
            catch
            {
                return File.Exists(targetPath);
            }
        }

        public static string ResolveFontsDirectory(string appDir)
        {
            // 1. Prefer adjacent assets/fonts if present next to EXE
            if (!string.IsNullOrEmpty(appDir))
            {
                string localFonts = Path.Combine(appDir, "assets", "fonts");
                if (Directory.Exists(localFonts) && File.Exists(Path.Combine(localFonts, "Geist-Regular.ttf")))
                    return localFonts;
            }

            // 2. Single-EXE flash drive mode: extract embedded Geist TTFs into deterministic %TEMP% cache
            string cacheFontsDir = Path.Combine(GetCacheRoot(), "fonts");
            bool anyOk = false;
            for (int i = 0; i < FontResourceNames.Length; i++)
            {
                string name = FontResourceNames[i];
                if (EnsureExtractedFile(name, Path.Combine(cacheFontsDir, name)))
                    anyOk = true;
            }
            if (anyOk && File.Exists(Path.Combine(cacheFontsDir, "Geist-Regular.ttf")))
                return cacheFontsDir;

            return null;
        }

        public static string ResolveAppIconPath(string appDir)
        {
            if (!string.IsNullOrEmpty(appDir))
            {
                string localIco = Path.Combine(appDir, "build", "app.ico");
                if (File.Exists(localIco))
                    return localIco;
            }

            string cacheIco = Path.Combine(GetCacheRoot(), "app.ico");
            if (EnsureExtractedFile("app.ico", cacheIco))
                return cacheIco;

            return null;
        }

        public static Stream OpenAppIconStream(string appDir)
        {
            if (!string.IsNullOrEmpty(appDir))
            {
                string localIco = Path.Combine(appDir, "build", "app.ico");
                if (File.Exists(localIco))
                {
                    try
                    {
                        return new FileStream(localIco, FileMode.Open, FileAccess.Read, FileShare.Read);
                    }
                    catch { }
                }
            }
            return GetResourceStream("app.ico");
        }
    }
}
