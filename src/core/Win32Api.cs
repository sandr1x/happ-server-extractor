using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace HappServerExtractorCore
{
    public static class Win32Api
    {
        // Toolhelp32 & Process access constants
        public const uint TH32CS_SNAPPROCESS = 0x00000002;
        public const uint PROCESS_VM_READ = 0x0010;
        public const uint PROCESS_QUERY_INFORMATION = 0x0400;
        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        // Virtual memory constants
        public const uint MEM_COMMIT = 0x1000;
        public const uint PAGE_NOACCESS = 0x01;
        public const uint PAGE_READONLY = 0x02;
        public const uint PAGE_READWRITE = 0x04;
        public const uint PAGE_WRITECOPY = 0x08;
        public const uint PAGE_GUARD = 0x100;
        public const ulong MAX_USER_ADDRESS_X64 = 0x7FFF00000000UL;
        public const ulong MAX_REGION_SIZE = 32UL * 1024UL * 1024UL; // 32 MB

        // Clipboard & global memory constants
        public const uint CF_UNICODETEXT = 13;
        public const uint GMEM_MOVEABLE = 0x0002;

        // Console attachment constants
        private const uint ATTACH_PARENT_PROCESS = 0xFFFFFFFF;
        private const int STD_OUTPUT_HANDLE = -11;
        private const uint FILE_TYPE_UNKNOWN = 0x0000;
        private const uint FILE_TYPE_DISK = 0x0001;
        private const uint FILE_TYPE_CHAR = 0x0002;
        private const uint FILE_TYPE_PIPE = 0x0003;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public UIntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORY_BASIC_INFORMATION
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public ushort PartitionId;
            public UIntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        // --- kernel32: processes and virtual memory ---
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern UIntPtr VirtualQueryEx(IntPtr hProcess, IntPtr lpAddress, out MEMORY_BASIC_INFORMATION lpBuffer, UIntPtr dwLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, [Out] byte[] lpBuffer, UIntPtr nSize, out UIntPtr lpNumberOfBytesRead);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr hObject);

        // --- kernel32: global memory for clipboard ---
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalFree(IntPtr hMem);

        // --- kernel32: console for CLI under /target:winexe ---
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AttachConsole(uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AllocConsole();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetFileType(IntPtr hFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetConsoleOutputCP(uint wCodePageID);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetConsoleCP(uint wCodePageID);

        // --- user32: clipboard ---
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr GetClipboardData(uint uFormat);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseClipboard();

        public static bool IsValidHandle(IntPtr handle)
        {
            return handle != IntPtr.Zero && handle != INVALID_HANDLE_VALUE;
        }

        public static bool IsRegionReadable(MEMORY_BASIC_INFORMATION mbi)
        {
            if (mbi.State != MEM_COMMIT)
                return false;
            ulong regionSize = mbi.RegionSize.ToUInt64();
            if (regionSize == 0 || regionSize > MAX_REGION_SIZE)
                return false;
            uint protect = mbi.Protect;
            if ((protect & (PAGE_GUARD | PAGE_NOACCESS)) != 0)
                return false;
            return (protect & (PAGE_READONLY | PAGE_READWRITE)) != 0;
        }

        public static void EnsureConsoleForCli(bool allowAlloc)
        {
            try
            {
                IntPtr hOut = GetStdHandle(STD_OUTPUT_HANDLE);
                uint fType = IsValidHandle(hOut) ? GetFileType(hOut) : FILE_TYPE_UNKNOWN;
                bool isRedirected = (fType == FILE_TYPE_DISK || fType == FILE_TYPE_PIPE);

                if (fType == FILE_TYPE_UNKNOWN)
                {
                    if (!AttachConsole(ATTACH_PARENT_PROCESS) && allowAlloc)
                    {
                        AllocConsole();
                    }
                    SetConsoleOutputCP(65001);
                    SetConsoleCP(65001);
                }
                else if (!isRedirected)
                {
                    SetConsoleOutputCP(65001);
                    SetConsoleCP(65001);
                }

                try
                {
                    Stream stdOut = Console.OpenStandardOutput();
                    if (stdOut != null && stdOut != Stream.Null)
                    {
                        StreamWriter writer = new StreamWriter(stdOut, new UTF8Encoding(false));
                        writer.AutoFlush = true;
                        Console.SetOut(writer);
                    }
                }
                catch { }
                try
                {
                    Stream stdErr = Console.OpenStandardError();
                    if (stdErr != null && stdErr != Stream.Null)
                    {
                        StreamWriter errWriter = new StreamWriter(stdErr, new UTF8Encoding(false));
                        errWriter.AutoFlush = true;
                        Console.SetError(errWriter);
                    }
                }
                catch { }
            }
            catch { }
        }

        private static bool OpenClipboardWithRetry()
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (OpenClipboard(IntPtr.Zero))
                    return true;
                Thread.Sleep(15);
            }
            return false;
        }

        public static bool CopyViaWin32(string text)
        {
            if (text == null)
                return false;
            if (!OpenClipboardWithRetry())
                return false;

            try
            {
                if (!EmptyClipboard())
                    return false;

                byte[] bytes = Encoding.Unicode.GetBytes(text + "\0");
                IntPtr hMem = GlobalAlloc(GMEM_MOVEABLE, new UIntPtr((ulong)bytes.Length));
                if (hMem == IntPtr.Zero)
                    return false;

                IntPtr ptr = GlobalLock(hMem);
                if (ptr == IntPtr.Zero)
                {
                    GlobalFree(hMem);
                    return false;
                }

                Marshal.Copy(bytes, 0, ptr, bytes.Length);
                GlobalUnlock(hMem);

                if (SetClipboardData(CF_UNICODETEXT, hMem) == IntPtr.Zero)
                {
                    GlobalFree(hMem);
                    return false;
                }

                AppLogger.Info("Clipboard", "Текст успешно скопирован в буфер обмена через Win32 API.");
                return true;
            }
            finally
            {
                CloseClipboard();
            }
        }

        public static bool CopyToClipboard(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;

            try
            {
                if (CopyViaWin32(text))
                    return true;
            }
            catch (Exception ex)
            {
                AppLogger.Debug("Clipboard", "Win32 OpenClipboard завершился исключением: " + ex.Message);
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell";
                psi.Arguments = "-NoProfile -Command \"$input | Set-Clipboard\"";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardInput = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process proc = Process.Start(psi))
                {
                    if (proc == null)
                        return false;
                    byte[] utf8 = new UTF8Encoding(false).GetBytes(text);
                    proc.StandardInput.BaseStream.Write(utf8, 0, utf8.Length);
                    proc.StandardInput.Close();
                    if (proc.WaitForExit(5000) && proc.ExitCode == 0)
                    {
                        AppLogger.Info("Clipboard", "Текст успешно скопирован в буфер обмена через PowerShell.");
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warning("Clipboard", "PowerShell Set-Clipboard завершился ошибкой: " + ex.Message);
            }

            return false;
        }

        public static bool ClearClipboard()
        {
            try
            {
                if (OpenClipboardWithRetry())
                {
                    try
                    {
                        if (EmptyClipboard())
                        {
                            AppLogger.Info("Clipboard", "Буфер обмена очищен через Win32 API.");
                            return true;
                        }
                    }
                    finally
                    {
                        CloseClipboard();
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Debug("Clipboard", "Win32 EmptyClipboard завершился исключением: " + ex.Message);
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell";
                psi.Arguments = "-NoProfile -Command \"Set-Clipboard -Value $null\"";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process proc = Process.Start(psi))
                {
                    if (proc != null && proc.WaitForExit(5000) && proc.ExitCode == 0)
                    {
                        AppLogger.Info("Clipboard", "Буфер обмена очищен через PowerShell.");
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warning("Clipboard", "PowerShell очистка буфера завершилась ошибкой: " + ex.Message);
            }

            return false;
        }

        public static string ReadClipboardText()
        {
            if (!OpenClipboardWithRetry())
                return null;
            try
            {
                IntPtr h = GetClipboardData(CF_UNICODETEXT);
                if (h == IntPtr.Zero)
                    return null;
                IntPtr ptr = GlobalLock(h);
                if (ptr == IntPtr.Zero)
                    return null;
                try
                {
                    return Marshal.PtrToStringUni(ptr);
                }
                finally
                {
                    GlobalUnlock(h);
                }
            }
            finally
            {
                CloseClipboard();
            }
        }
    }
}
