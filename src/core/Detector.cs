using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace HappServerExtractorCore
{
    public static class Detector
    {
        private static string GetProcessImagePath(uint pid)
        {
            IntPtr handle = Win32Api.OpenProcess(Win32Api.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (!Win32Api.IsValidHandle(handle))
                handle = Win32Api.OpenProcess(Win32Api.PROCESS_QUERY_INFORMATION, false, pid);
            if (!Win32Api.IsValidHandle(handle))
                return null;

            try
            {
                StringBuilder buf = new StringBuilder(1024);
                uint size = (uint)buf.Capacity;
                if (Win32Api.QueryFullProcessImageNameW(handle, 0, buf, ref size))
                    return buf.ToString();
            }
            finally
            {
                Win32Api.CloseHandle(handle);
            }
            return null;
        }

        public static List<Dictionary<string, object>> FindAllHappProcesses()
        {
            List<Dictionary<string, object>> found = new List<Dictionary<string, object>>();
            IntPtr snapshot = Win32Api.CreateToolhelp32Snapshot(Win32Api.TH32CS_SNAPPROCESS, 0);
            if (!Win32Api.IsValidHandle(snapshot))
                return found;

            Win32Api.PROCESSENTRY32W entry = new Win32Api.PROCESSENTRY32W();
            entry.dwSize = (uint)Marshal.SizeOf(typeof(Win32Api.PROCESSENTRY32W));

            try
            {
                bool success = Win32Api.Process32FirstW(snapshot, ref entry);
                while (success)
                {
                    string exeName = entry.szExeFile ?? "";
                    if (string.Equals(exeName, "happ.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        uint pid = entry.th32ProcessID;
                        Dictionary<string, object> p = new Dictionary<string, object>();
                        p["pid"] = (int)pid;
                        p["name"] = exeName;
                        p["path"] = GetProcessImagePath(pid);
                        p["parent_pid"] = (int)entry.th32ParentProcessID;
                        p["threads"] = (int)entry.cntThreads;
                        found.Add(p);
                    }
                    success = Win32Api.Process32NextW(snapshot, ref entry);
                }
            }
            finally
            {
                Win32Api.CloseHandle(snapshot);
            }

            return found;
        }

        public static Dictionary<string, object> FindHappProcess()
        {
            List<Dictionary<string, object>> found = FindAllHappProcesses();
            if (found.Count == 0)
                return null;
            if (found.Count == 1)
                return found[0];

            HashSet<int> pids = new HashSet<int>();
            for (int i = 0; i < found.Count; i++)
                pids.Add(JsonUtil.GetInt(found[i], "pid", 0));

            found.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                bool aRoot = !pids.Contains(JsonUtil.GetInt(a, "parent_pid", 0));
                bool bRoot = !pids.Contains(JsonUtil.GetInt(b, "parent_pid", 0));
                int cmp = bRoot.CompareTo(aRoot);
                if (cmp != 0) return cmp;

                bool aPath = !string.IsNullOrEmpty(JsonUtil.GetStr(a, "path", null));
                bool bPath = !string.IsNullOrEmpty(JsonUtil.GetStr(b, "path", null));
                cmp = bPath.CompareTo(aPath);
                if (cmp != 0) return cmp;

                int aThreads = JsonUtil.GetInt(a, "threads", 0);
                int bThreads = JsonUtil.GetInt(b, "threads", 0);
                return bThreads.CompareTo(aThreads);
            });

            return found[0];
        }

        public static Dictionary<string, object> DetectHappInstallation()
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            res["installed"] = false;
            res["exe_path"] = null;
            res["data_dir"] = null;
            res["db_path"] = null;
            res["db_exists"] = false;
            res["detection_source"] = null;

            // 1. %LOCALAPPDATA%\Happ
            string localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (!string.IsNullOrEmpty(localAppData))
            {
                string potentialData = Path.Combine(localAppData, "Happ");
                if (Directory.Exists(potentialData))
                {
                    res["data_dir"] = potentialData;
                    string potentialDb = Path.Combine(potentialData, "subs.db");
                    if (File.Exists(potentialDb))
                    {
                        res["db_path"] = potentialDb;
                        res["db_exists"] = true;
                        res["installed"] = true;
                        res["detection_source"] = "LOCALAPPDATA";
                    }
                }
            }

            // 2. Standard directories
            List<string> candidateExePaths = new List<string>();
            string programFiles = Environment.GetEnvironmentVariable("ProgramFiles");
            if (string.IsNullOrEmpty(programFiles))
                programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            candidateExePaths.Add(Path.Combine(programFiles, "FlyFrogLLC", "Happ", "Happ.exe"));

            string programFilesX86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
            if (!string.IsNullOrEmpty(programFilesX86))
                candidateExePaths.Add(Path.Combine(programFilesX86, "FlyFrogLLC", "Happ", "Happ.exe"));

            if (!string.IsNullOrEmpty(localAppData))
            {
                candidateExePaths.Add(Path.Combine(localAppData, "Programs", "Happ", "Happ.exe"));
                candidateExePaths.Add(Path.Combine(localAppData, "FlyFrogLLC", "Happ", "Happ.exe"));
            }

            for (int i = 0; i < candidateExePaths.Count; i++)
            {
                if (File.Exists(candidateExePaths[i]))
                {
                    res["exe_path"] = candidateExePaths[i];
                    res["installed"] = true;
                    if (res["detection_source"] == null)
                        res["detection_source"] = "Filesystem";
                    break;
                }
            }

            // 3. Windows Registry Uninstall fallback
            if (res["exe_path"] == null)
            {
                RegistryKey[] roots = new RegistryKey[] { Registry.CurrentUser, Registry.LocalMachine, Registry.LocalMachine };
                string[] paths = new string[]
                {
                    @"Software\Microsoft\Windows\CurrentVersion\Uninstall",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                    @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
                };

                bool foundInReg = false;
                for (int r = 0; r < roots.Length && !foundInReg; r++)
                {
                    try
                    {
                        using (RegistryKey parentKey = roots[r].OpenSubKey(paths[r], false))
                        {
                            if (parentKey == null)
                                continue;
                            string[] subNames = parentKey.GetSubKeyNames();
                            for (int i = 0; i < subNames.Length && !foundInReg; i++)
                            {
                                try
                                {
                                    using (RegistryKey appKey = parentKey.OpenSubKey(subNames[i], false))
                                    {
                                        if (appKey == null)
                                            continue;
                                        object dispObj = appKey.GetValue("DisplayName");
                                        if (dispObj == null)
                                            continue;
                                        string disp = dispObj.ToString();
                                        if (disp.ToLowerInvariant().Contains("happ"))
                                        {
                                            object locObj = appKey.GetValue("InstallLocation");
                                            if (locObj != null)
                                            {
                                                string installLoc = locObj.ToString();
                                                if (!string.IsNullOrEmpty(installLoc))
                                                {
                                                    string testP = Path.Combine(installLoc, "Happ.exe");
                                                    if (File.Exists(testP))
                                                    {
                                                        res["exe_path"] = testP;
                                                        res["installed"] = true;
                                                        if (res["detection_source"] == null)
                                                            res["detection_source"] = "Registry";
                                                        foundInReg = true;
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }
            }

            return res;
        }

        public static Dictionary<string, object> GetSystemDiagnosis()
        {
            List<Dictionary<string, object>> allProcesses = FindAllHappProcesses();
            Dictionary<string, object> runningProcess = FindHappProcess();
            Dictionary<string, object> installation = DetectHappInstallation();

            Dictionary<string, object> diag = new Dictionary<string, object>();
            diag["extractor_version"] = AppInfo.Version;
            diag["runtime"] = ".NET Framework " + Environment.Version.ToString() + " (Standalone C# x64)";
            diag["is_64bit"] = Environment.Is64BitProcess;
            diag["platform"] = "win32";
            diag["os_version"] = Environment.OSVersion.ToString();
            diag["happ_running"] = (runningProcess != null);
            diag["happ_process_count"] = allProcesses.Count;
            diag["happ_process"] = runningProcess;
            diag["happ_installation"] = installation;
            return diag;
        }
    }
}
