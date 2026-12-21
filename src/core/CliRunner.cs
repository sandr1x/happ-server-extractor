using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace HappServerExtractorCore
{
    public static class CliRunner
    {
        public static bool HasCliFlags(string[] args)
        {
            if (args == null || args.Length == 0)
                return false;
            for (int i = 0; i < args.Length; i++)
            {
                string low = (args[i] ?? "").Trim().ToLowerInvariant();
                if (low == "--quick" || low == "--full" || low == "--status" ||
                    low == "--diagnose" || low == "--clean" || low == "--sub" ||
                    low == "--help" || low == "-h")
                {
                    return true;
                }
            }
            return false;
        }

        private static void PrintHeader()
        {
            Console.WriteLine(new string('=', 65));
            Console.WriteLine("      " + AppInfo.AppName.ToUpperInvariant() + " FOR V2RAYN (v" + AppInfo.Version + " Portable)");
            Console.WriteLine(new string('=', 65));
        }

        private static void PrintHelp()
        {
            PrintHeader();
            Console.WriteLine("Использование: HappServerExtractor.exe [опции]");
            Console.WriteLine("  (без флагов)         Запуск графического интерфейса WPF (GUI)");
            Console.WriteLine("  --quick              Быстрое извлечение (TXT) и копирование в буфер");
            Console.WriteLine("  --full               Полное извлечение (TXT + JSON + CSV)");
            Console.WriteLine("  --sub <имя|id|№|all> Выбор подписки для --quick / --full");
            Console.WriteLine("  --status             Проверка процесса и установки Happ");
            Console.WriteLine("  --diagnose           Сбор JSON-отчёта диагностики в logs/");
            Console.WriteLine("  --clean              Очистка логов и временных файлов");
            Console.WriteLine("  --help, -h           Показать эту справку");
            Console.WriteLine(new string('=', 65));
        }

        private static int RunStatus()
        {
            PrintHeader();
            Dictionary<string, object> proc = Detector.FindHappProcess();
            Dictionary<string, object> inst = Detector.DetectHappInstallation();

            Console.WriteLine("Статус приложения Happ:");
            if (proc != null)
            {
                Console.WriteLine("  [✓] Процесс Happ.exe запущен (PID: " + JsonUtil.GetInt(proc, "pid", 0) + ")");
                string pPath = JsonUtil.GetStr(proc, "path", null);
                if (!string.IsNullOrEmpty(pPath))
                    Console.WriteLine("      Исполняемый файл: " + pPath);
            }
            else
            {
                Console.WriteLine("  [x] Процесс Happ.exe НЕ запущен");
            }

            Console.WriteLine("\nСтатус локальной установки:");
            if (JsonUtil.GetBool(inst, "installed", false))
            {
                Console.WriteLine("  [✓] Happ обнаружен в системе (Источник: " + JsonUtil.GetStr(inst, "detection_source", "") + ")");
                string exePath = JsonUtil.GetStr(inst, "exe_path", null);
                if (!string.IsNullOrEmpty(exePath))
                    Console.WriteLine("      Путь к программе: " + exePath);
                string dataDir = JsonUtil.GetStr(inst, "data_dir", null);
                if (!string.IsNullOrEmpty(dataDir))
                    Console.WriteLine("      Папка данных:     " + dataDir);
                if (JsonUtil.GetBool(inst, "db_exists", false))
                    Console.WriteLine("      База данных:      " + JsonUtil.GetStr(inst, "db_path", "") + " (Найдена)");
            }
            else
            {
                Console.WriteLine("  [x] Установка Happ не обнаружена в стандартных каталогах");
            }
            Console.WriteLine(new string('=', 65));
            return 0;
        }

        private static int RunDiagnose(string logsDir)
        {
            PrintHeader();
            Dictionary<string, object> diag = Detector.GetSystemDiagnosis();
            if (!Directory.Exists(logsDir))
                Directory.CreateDirectory(logsDir);
            string diagFile = Path.Combine(
                logsDir,
                "diagnostics_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".json");
            File.WriteAllText(diagFile, JsonUtil.Stringify(diag, true), new UTF8Encoding(false));

            Dictionary<string, object> inst = JsonUtil.GetDict(diag, "happ_installation");
            Console.WriteLine("Результаты системной диагностики:");
            Console.WriteLine("  - Версия утилиты:      v" + JsonUtil.GetStr(diag, "extractor_version", AppInfo.Version));
            Console.WriteLine("  - Среда выполнения:    " + JsonUtil.GetStr(diag, "runtime", ".NET x64"));
            Console.WriteLine("  - Платформа:           " + JsonUtil.GetStr(diag, "platform", "win32"));
            Console.WriteLine("  - Процесс Happ:        " +
                (JsonUtil.GetBool(diag, "happ_running", false) ? "Активен" : "Не запущен") +
                " (процессов: " + JsonUtil.GetInt(diag, "happ_process_count", 0) + ")");
            Console.WriteLine("  - Установка Happ:      " +
                (inst != null && JsonUtil.GetBool(inst, "installed", false) ? "Найдена" : "Не найдена"));
            Console.WriteLine("\nДетальный отчет сохранен: " + diagFile);
            Console.WriteLine(new string('=', 65));
            return 0;
        }

        private static int RunClean(string logsDir)
        {
            PrintHeader();
            int count = AppLogger.CleanLogs(logsDir);
            Console.WriteLine("Очистка завершена. Удалено временных файлов логов: " + count);
            Console.WriteLine(new string('=', 65));
            return 0;
        }

        private static string ChooseSubscriptionInteractive(Dictionary<string, Dictionary<string, object>> subsSummary, int totalServers)
        {
            List<string> subNames = new List<string>(subsSummary.Keys);
            while (true)
            {
                Console.WriteLine("\n" + new string('=', 65));
                Console.WriteLine("          ВЫБОР ПОДПИСКИ ДЛЯ ИЗВЛЕЧЕНИЯ СЕРВЕРОВ");
                Console.WriteLine(new string('=', 65));
                for (int i = 0; i < subNames.Count; i++)
                {
                    string name = subNames[i];
                    Dictionary<string, object> info = subsSummary[name];
                    string reason = JsonUtil.GetStr(info, "match_reason", "");
                    string tag = !string.IsNullOrEmpty(reason) ? (" [" + reason + "]") : "";
                    Console.WriteLine(string.Format(
                        CultureInfo.InvariantCulture,
                        "  {0}. {1,-32} ({2,3} серв.){3}",
                        i + 1, name, JsonUtil.GetInt(info, "server_count", 0), tag));
                }
                Console.WriteLine(string.Format("  {0}. [Все подписки] Экспортировать всё ({1} серв.)", subNames.Count + 1, totalServers));
                Console.WriteLine("  0. Отмена");
                Console.WriteLine(new string('=', 65));
                Console.Write(string.Format("Выберите вариант [0-{0}]: ", subNames.Count + 1));

                string choice = Console.ReadLine();
                if (choice == null)
                    return null;
                choice = choice.Trim();
                if (choice == "0")
                    return null;
                int idx;
                if (int.TryParse(choice, NumberStyles.Integer, CultureInfo.InvariantCulture, out idx))
                {
                    if (idx >= 1 && idx <= subNames.Count)
                        return subNames[idx - 1];
                    if (idx == subNames.Count + 1)
                        return "all";
                }
                Console.WriteLine("[!] Неверный ввод. Пожалуйста, укажите цифру из списка.");
            }
        }

        private static bool ResolveSubscription(
            Dictionary<string, Dictionary<string, object>> subsSummary,
            int totalServers,
            string subArg,
            out string selectedNameOut,
            out List<Dictionary<string, object>> selectedServersOut)
        {
            selectedNameOut = null;
            selectedServersOut = null;
            List<string> subNames = new List<string>(subsSummary.Keys);

            if (subsSummary.Count == 1 && string.IsNullOrEmpty(subArg))
            {
                string onlyName = subNames[0];
                selectedNameOut = onlyName;
                selectedServersOut = subsSummary[onlyName]["servers"] as List<Dictionary<string, object>>;
                return true;
            }

            string selectedName = null;
            if (!string.IsNullOrEmpty(subArg))
            {
                string argClean = subArg.Trim();
                string argLow = argClean.ToLowerInvariant();
                int numChoice;
                if (argLow == "all" || argLow == "все" || argLow == "все подписки" || argLow == "0")
                {
                    selectedName = "all";
                }
                else if (int.TryParse(argClean, NumberStyles.Integer, CultureInfo.InvariantCulture, out numChoice))
                {
                    if (numChoice >= 1 && numChoice <= subNames.Count)
                        selectedName = subNames[numChoice - 1];
                    else if (numChoice == subNames.Count + 1)
                        selectedName = "all";
                }
                else
                {
                    for (int i = 0; i < subNames.Count; i++)
                    {
                        string name = subNames[i];
                        Dictionary<string, object> info = subsSummary[name];
                        if (name.ToLowerInvariant().Contains(argLow) ||
                            string.Equals(JsonUtil.GetStr(info, "id", ""), argClean, StringComparison.OrdinalIgnoreCase))
                        {
                            selectedName = name;
                            break;
                        }
                    }
                    if (selectedName == null)
                    {
                        Console.WriteLine("[!] Подписка '" + subArg + "' не найдена. Доступны: " + string.Join(", ", subNames.ToArray()));
                        return false;
                    }
                }
            }
            else
            {
                selectedName = ChooseSubscriptionInteractive(subsSummary, totalServers);
                if (string.IsNullOrEmpty(selectedName))
                    return false;
            }

            string selLow = (selectedName ?? "").ToLowerInvariant();
            if (selLow == "all" || selLow == "все" || selLow == "все подписки")
            {
                List<Dictionary<string, object>> allSrv = new List<Dictionary<string, object>>();
                foreach (Dictionary<string, object> info in subsSummary.Values)
                {
                    List<Dictionary<string, object>> list = info["servers"] as List<Dictionary<string, object>>;
                    if (list != null)
                        allSrv.AddRange(list);
                }
                selectedNameOut = "Все подписки (All)";
                selectedServersOut = allSrv;
                return true;
            }

            selectedNameOut = selectedName;
            selectedServersOut = subsSummary[selectedName]["servers"] as List<Dictionary<string, object>>;
            return true;
        }

        private static int RunExtraction(string appDir, Dictionary<string, object> settings, bool isFull, string subArg)
        {
            PrintHeader();
            string logsDir = Path.Combine(appDir, JsonUtil.GetStr(settings, "logs_dir", "logs"));
            AppLogger.Configure(logsDir, true);

            Dictionary<string, object> proc = Detector.FindHappProcess();
            if (proc == null)
            {
                Dictionary<string, object> inst = Detector.DetectHappInstallation();
                Console.WriteLine("\n[ВНИМАНИЕ] Прокси-клиент Happ в данный момент ПОЛНОСТЬЮ ВЫКЛЮЧЕН.");
                string exePath = JsonUtil.GetStr(inst, "exe_path", null);
                if (JsonUtil.GetBool(inst, "installed", false) && !string.IsNullOrEmpty(exePath))
                    Console.WriteLine("Обнаружен исполняемый файл: " + exePath);
                Console.WriteLine("\nДля извлечения серверов необходимо:");
                Console.WriteLine("  1. Запустить клиент Happ.exe");
                Console.WriteLine("  2. Убедиться, что подписка обновлена (серверы видны в интерфейсе)");
                Console.WriteLine("  3. Повторить команду извлечения");
                Console.WriteLine(new string('=', 65));
                return 2;
            }

            int pid = JsonUtil.GetInt(proc, "pid", 0);
            Console.WriteLine("[*] Подключение к процессу Happ.exe (PID: " + pid + ")...");

            List<Dictionary<string, object>> logSubs = SubscriptionMatcher.ParseSubscriptionsFromLog(null);
            List<string> candidateSids = new List<string>();
            for (int i = 0; i < logSubs.Count; i++)
                candidateSids.Add(JsonUtil.GetStr(logSubs[i], "id", ""));

            MemoryScanResult scanRes;
            try
            {
                scanRes = MemoryScanner.ScanHappMemoryFull(pid, candidateSids);
            }
            catch (UnauthorizedAccessException ex)
            {
                Console.WriteLine("\n[ОШИБКА ДОСТУПА] " + ex.Message);
                return 1;
            }
            catch (Exception ex)
            {
                Console.WriteLine("\n[СБОЙ СКАНИРОВАНИЯ] Произошла непредвиденная ошибка: " + ex.Message);
                AppLogger.Error("CliRunner", "Сбой при сканировании памяти: " + ex.ToString());
                return 1;
            }

            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "[*] Сканирование завершено за {0:0.00}с (регионов: {1}, найдено конфигураций: {2})",
                scanRes.ElapsedSec, scanRes.RegionsScanned, scanRes.RawConfigs.Count));

            if (scanRes.RawConfigs.Count == 0)
            {
                Console.WriteLine("\n[ПРЕДУПРЕЖДЕНИЕ] В памяти Happ не найдено конфигураций серверов.");
                Console.WriteLine("Возможно, в приложении еще не загружена подписка. Нажмите 'Обновить' в Happ.");
                return 1;
            }

            Console.WriteLine("[*] Нормализация и классификация серверов по подпискам...");
            List<Dictionary<string, object>> servers = Normalizer.NormalizeAndDeduplicate(scanRes.RawConfigs);
            if (servers.Count == 0)
            {
                Console.WriteLine("\n[ОШИБКА] Не удалось извлечь ни одного валидного сервера.");
                return 1;
            }

            Dictionary<string, Dictionary<string, object>> subsSummary = SubscriptionMatcher.ClassifyServersBySubscription(
                servers, null, scanRes.MemSubTitles, scanRes.MemSubRecords, null);

            string selectedSubName;
            List<Dictionary<string, object>> filteredServers;
            if (!ResolveSubscription(subsSummary, servers.Count, subArg, out selectedSubName, out filteredServers))
            {
                Console.WriteLine("\nОперация извлечения отменена.");
                return 0;
            }

            string outputDir = Path.Combine(appDir, JsonUtil.GetStr(settings, "output_dir", "output"));
            ExportResult exp = Exporter.ExportServers(filteredServers, outputDir, settings, selectedSubName, isFull);

            string savedAt;
            try
            {
                Storage.SaveSessionDb(
                    appDir,
                    servers,
                    subsSummary,
                    new Dictionary<int, Dictionary<string, object>>(),
                    scanRes.ElapsedSec,
                    scanRes.RegionsScanned,
                    DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                    out savedAt);
            }
            catch { }

            bool copied = false;
            if (JsonUtil.GetBool(settings, "auto_copy_clipboard", true) && exp.Links.Count > 0)
                copied = Win32Api.CopyToClipboard(string.Join("\n", exp.Links.ToArray()) + "\n");

            Console.WriteLine("\n" + new string('=', 65));
            Console.WriteLine("  [✓] УСПЕШНО ИЗВЛЕЧЕНО СЕРВЕРОВ: " + exp.Links.Count);
            Console.WriteLine("  Подписка: " + selectedSubName);
            Dictionary<string, object> selInfo;
            if (subsSummary.TryGetValue(selectedSubName, out selInfo))
            {
                Console.WriteLine("  ID / совпадение: " + JsonUtil.GetStr(selInfo, "id", "") +
                    " (" + JsonUtil.GetStr(selInfo, "match_reason", "") + ")");
            }
            Console.WriteLine(new string('=', 65));
            Console.WriteLine("Разбивка по протоколам и транспортам:");
            List<string> statKeys = new List<string>(exp.Stats.Keys);
            statKeys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < statKeys.Count; i++)
            {
                string k = statKeys[i];
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  • {0,-25}: {1} узлов", k, exp.Stats[k]));
            }
            Console.WriteLine(new string('-', 65));
            if (exp.SavedFiles.ContainsKey("txt"))
                Console.WriteLine("Файл для V2RayN: " + exp.SavedFiles["txt"]);
            if (exp.SavedFiles.ContainsKey("sub_txt"))
                Console.WriteLine("Файл подписки:   " + exp.SavedFiles["sub_txt"]);
            if (isFull)
            {
                if (exp.SavedFiles.ContainsKey("json"))
                    Console.WriteLine("Дамп JSON:       " + exp.SavedFiles["json"]);
                if (exp.SavedFiles.ContainsKey("csv"))
                    Console.WriteLine("Таблица CSV:     " + exp.SavedFiles["csv"]);
            }
            if (copied)
            {
                Console.WriteLine("\n[✓] Все ссылки автоматически скопированы в буфер обмена!");
                Console.WriteLine("    Перейдите в V2RayN и нажмите Ctrl+V для добавления серверов.");
            }
            Console.WriteLine(new string('=', 65));
            return 0;
        }

        public static int Run(string appDir, string[] args)
        {
            Win32Api.EnsureConsoleForCli(false);

            bool flagQuick = false;
            bool flagFull = false;
            bool flagStatus = false;
            bool flagDiagnose = false;
            bool flagClean = false;
            bool flagHelp = false;
            string subArg = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = (args[i] ?? "").Trim();
                string low = a.ToLowerInvariant();
                if (low == "--quick") flagQuick = true;
                else if (low == "--full") flagFull = true;
                else if (low == "--status") flagStatus = true;
                else if (low == "--diagnose") flagDiagnose = true;
                else if (low == "--clean") flagClean = true;
                else if (low == "--help" || low == "-h") flagHelp = true;
                else if (low == "--sub" && i + 1 < args.Length)
                {
                    subArg = args[++i];
                }
                else if (low.StartsWith("--sub=", StringComparison.Ordinal))
                {
                    subArg = a.Substring(6);
                }
            }

            if (flagHelp)
            {
                PrintHelp();
                return 0;
            }

            Dictionary<string, object> settings = Storage.LoadSettings(appDir);
            string logsDir = Path.Combine(appDir, JsonUtil.GetStr(settings, "logs_dir", "logs"));

            if (flagStatus) return RunStatus();
            if (flagDiagnose) return RunDiagnose(logsDir);
            if (flagClean) return RunClean(logsDir);
            if (flagFull) return RunExtraction(appDir, settings, true, subArg);
            if (flagQuick) return RunExtraction(appDir, settings, false, subArg);

            PrintHelp();
            return 0;
        }
    }
}
