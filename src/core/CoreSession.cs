using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace HappServerExtractorCore
{
    public class CoreSession : IDisposable
    {
        private static readonly Regex ReInvisible = new Regex(@"[\u200b\u200e\u200f\u3164\ufeff\u00a0]+", RegexOptions.Compiled);
        private static readonly Regex ReNoiseChars = new Regex(@"[#\d\[\]()]", RegexOptions.Compiled);
        private static readonly Regex ReWordSplit = new Regex(@"[\s|⋙↔️🔀💠⚡🐉—–\-_/]+", RegexOptions.Compiled);

        private readonly object _lockObj = new object();
        public readonly string AppDir;
        public Dictionary<string, object> Settings;
        public string LogsDir;
        public string OutputDir;

        public List<Dictionary<string, object>> Servers = new List<Dictionary<string, object>>();
        public Dictionary<string, Dictionary<string, object>> SubsSummary = new Dictionary<string, Dictionary<string, object>>();
        public Dictionary<int, Dictionary<string, object>> PingResults = new Dictionary<int, Dictionary<string, object>>();

        public double LastScanElapsed = 0.0;
        public int LastScanRegions = 0;
        public string LastScanAt = "";
        public string LoadedSource = "";
        public string LastSavedAt = "";

        public CoreSession(string appDir, Dictionary<string, object> settings)
        {
            AppDir = appDir;
            Settings = settings != null
                ? new Dictionary<string, object>(settings)
                : Storage.LoadSettings(appDir);
            LogsDir = Path.Combine(AppDir, JsonUtil.GetStr(Settings, "logs_dir", "logs"));
            OutputDir = Path.Combine(AppDir, JsonUtil.GetStr(Settings, "output_dir", "output"));
            AppLogger.Configure(LogsDir, true);
            LoadPersistedState();
        }

        private void LoadPersistedState()
        {
            SessionDbLoadResult restored = Storage.LoadSessionDb(AppDir, OutputDir, Settings);
            if (!restored.HasData)
                return;
            Servers = restored.Servers;
            SubsSummary = restored.SubsSummary;
            PingResults = restored.PingResults;
            LastScanElapsed = restored.ElapsedSec;
            LastScanRegions = restored.RegionsScanned;
            LastScanAt = restored.ScannedAt;
            LoadedSource = restored.Source;
            LastSavedAt = restored.SavedAt;
        }

        private void PersistState()
        {
            if (Servers.Count == 0)
                return;
            try
            {
                string savedAt;
                Storage.SaveSessionDb(
                    AppDir,
                    Servers,
                    SubsSummary,
                    PingResults,
                    LastScanElapsed,
                    LastScanRegions,
                    LastScanAt,
                    out savedAt);
                LastSavedAt = savedAt;
                LoadedSource = "db";
            }
            catch (Exception ex)
            {
                AppLogger.Warning("CoreSession", "Failed to save local server database: " + ex.Message);
            }
        }

        private static bool IsVlessReality(Dictionary<string, object> s)
        {
            return string.Equals(JsonUtil.GetStr(s, "protocol", ""), "vless", StringComparison.OrdinalIgnoreCase) &&
                   JsonUtil.GetBool(s, "is_reality", false);
        }

        private static bool IsHysteria(Dictionary<string, object> s)
        {
            string p = (JsonUtil.GetStr(s, "protocol", "") ?? "").ToLowerInvariant();
            return p == "hysteria" || p == "hysteria2";
        }

        private static bool IsRegionalIndicator(string s, int index)
        {
            if (index + 1 >= s.Length)
                return false;
            if (!char.IsHighSurrogate(s[index]) || !char.IsLowSurrogate(s[index + 1]))
                return false;
            int cp = char.ConvertToUtf32(s[index], s[index + 1]);
            return cp >= 0x1F1E6 && cp <= 0x1F1FF;
        }

        public static string ExtractGroupLabel(string name)
        {
            string clean = (name ?? "").Trim();
            string flag = "";
            System.Text.StringBuilder restSb = new System.Text.StringBuilder(clean.Length);

            for (int i = 0; i < clean.Length; i++)
            {
                if (i + 3 < clean.Length && IsRegionalIndicator(clean, i) && IsRegionalIndicator(clean, i + 2))
                {
                    if (string.IsNullOrEmpty(flag))
                        flag = clean.Substring(i, 4);
                    i += 3;
                    continue;
                }
                restSb.Append(clean[i]);
            }

            string rest = ReInvisible.Replace(restSb.ToString(), " ");
            rest = ReNoiseChars.Replace(rest, " ");
            string[] parts = ReWordSplit.Split(rest);
            string word = "Узел";
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length >= 2)
                {
                    word = parts[i].Length > 10 ? parts[i].Substring(0, 10) : parts[i];
                    break;
                }
            }
            return !string.IsNullOrEmpty(flag) ? (flag + " " + word) : word;
        }

        public static Dictionary<string, object> ComputeStats(List<Dictionary<string, object>> servers)
        {
            int total = servers.Count;
            int tcp = 0, grpc = 0, xhttp = 0, ws = 0, hy2 = 0, other = 0;
            int vlessReality = 0, vlessOther = 0;
            Dictionary<string, int> barCounts = new Dictionary<string, int>();
            Dictionary<string, Dictionary<string, int>> barCats = new Dictionary<string, Dictionary<string, int>>();

            for (int i = 0; i < servers.Count; i++)
            {
                Dictionary<string, object> s = servers[i];
                string proto = (JsonUtil.GetStr(s, "protocol", "") ?? "").ToLowerInvariant();
                string net = (JsonUtil.GetStr(s, "network", "") ?? "").ToLowerInvariant();
                bool isReal = JsonUtil.GetBool(s, "is_reality", false);
                string cat;

                if (proto == "hysteria" || proto == "hysteria2")
                {
                    hy2++;
                    cat = "hy2";
                }
                else if (proto == "vless")
                {
                    if (isReal) vlessReality++;
                    else vlessOther++;

                    if (net == "tcp") { tcp++; cat = "tcp"; }
                    else if (net == "grpc") { grpc++; cat = "grpc"; }
                    else if (net == "xhttp") { xhttp++; cat = "xhttp"; }
                    else if (net == "ws") { ws++; cat = "other"; }
                    else { other++; cat = "other"; }
                }
                else
                {
                    other++;
                    cat = "other";
                }

                string label = ExtractGroupLabel(JsonUtil.GetStr(s, "name", ""));
                int prevCnt;
                barCounts.TryGetValue(label, out prevCnt);
                barCounts[label] = prevCnt + 1;

                Dictionary<string, int> catMap;
                if (!barCats.TryGetValue(label, out catMap))
                {
                    catMap = new Dictionary<string, int>();
                    barCats[label] = catMap;
                }
                int prevCat;
                catMap.TryGetValue(cat, out prevCat);
                catMap[cat] = prevCat + 1;
            }

            List<KeyValuePair<string, int>> topBars = new List<KeyValuePair<string, int>>(barCounts);
            topBars.Sort(delegate(KeyValuePair<string, int> a, KeyValuePair<string, int> b) { return b.Value.CompareTo(a.Value); });
            if (topBars.Count > 16)
                topBars.RemoveRange(16, topBars.Count - 16);

            List<object> countryBars = new List<object>();
            for (int i = 0; i < topBars.Count; i++)
            {
                string label = topBars[i].Key;
                string dominant = "tcp";
                int maxC = -1;
                Dictionary<string, int> catMap;
                if (barCats.TryGetValue(label, out catMap))
                {
                    foreach (KeyValuePair<string, int> ck in catMap)
                    {
                        if (ck.Value > maxC)
                        {
                            maxC = ck.Value;
                            dominant = ck.Key;
                        }
                    }
                }
                Dictionary<string, object> bar = new Dictionary<string, object>();
                bar["label"] = label;
                bar["count"] = topBars[i].Value;
                bar["category"] = dominant;
                countryBars.Add(bar);
            }

            countryBars.Sort(delegate(object a, object b)
            {
                return JsonUtil.GetInt((Dictionary<string, object>)a, "count", 0)
                    .CompareTo(JsonUtil.GetInt((Dictionary<string, object>)b, "count", 0));
            });

            int vlessTotal = vlessReality + vlessOther;
            double pctVless = total > 0 ? Math.Round(((double)vlessReality / total) * 100.0, 1) : 0.0;
            double pctHy2 = total > 0 ? Math.Round(((double)hy2 / total) * 100.0, 1) : 0.0;

            Dictionary<string, object> protoCounts = new Dictionary<string, object>();
            protoCounts["tcp"] = tcp;
            protoCounts["grpc"] = grpc;
            protoCounts["xhttp"] = xhttp;
            protoCounts["ws"] = ws;
            protoCounts["hy2"] = hy2;
            protoCounts["other"] = other;

            Dictionary<string, object> stats = new Dictionary<string, object>();
            stats["total"] = total;
            stats["vless_total"] = vlessTotal;
            stats["vless_reality"] = vlessReality;
            stats["vless_other"] = vlessOther;
            stats["hy2"] = hy2;
            stats["other_proto"] = other;
            stats["pct_vless"] = pctVless;
            stats["pct_hy2"] = pctHy2;
            stats["protocol_counts"] = protoCounts;
            stats["country_bars"] = countryBars;
            return stats;
        }

        // Strictly Zero-Secrets projection for UI tables
        public static Dictionary<string, object> SanitizeServer(int idx, Dictionary<string, object> s)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["idx"] = idx;
            d["name"] = JsonUtil.GetStr(s, "name", "");
            d["subscription"] = JsonUtil.GetStr(s, "subscription", "");
            d["sub_id"] = JsonUtil.GetStr(s, "sub_id", "");
            d["protocol"] = JsonUtil.GetStr(s, "protocol", "");
            d["network"] = JsonUtil.GetStr(s, "network", "");
            d["security"] = JsonUtil.GetStr(s, "security", "");
            d["is_reality"] = JsonUtil.GetBool(s, "is_reality", false);
            d["address"] = JsonUtil.GetStr(s, "address", "");
            d["port"] = JsonUtil.GetInt(s, "port", 0);
            d["sni"] = JsonUtil.GetStr(s, "sni", "");
            return d;
        }

        private List<object> BuildSubEntries()
        {
            List<object> list = new List<object>();
            foreach (KeyValuePair<string, Dictionary<string, object>> kv in SubsSummary)
            {
                Dictionary<string, object> info = kv.Value;
                List<Dictionary<string, object>> srvs = info.ContainsKey("servers")
                    ? (info["servers"] as List<Dictionary<string, object>>)
                    : null;
                if (srvs == null) srvs = new List<Dictionary<string, object>>();

                int cnt = srvs.Count;
                int vlessCnt = 0;
                int vlessRealCnt = 0;
                int hy2Cnt = 0;
                for (int i = 0; i < srvs.Count; i++)
                {
                    Dictionary<string, object> s = srvs[i];
                    bool vr = IsVlessReality(s);
                    if (vr) vlessRealCnt++;
                    if (vr || string.Equals(JsonUtil.GetStr(s, "protocol", ""), "vless", StringComparison.OrdinalIgnoreCase))
                        vlessCnt++;
                    if (IsHysteria(s)) hy2Cnt++;
                }
                int otherCnt = Math.Max(0, cnt - vlessCnt - hy2Cnt);

                Dictionary<string, object> entry = new Dictionary<string, object>();
                entry["key"] = kv.Key;
                entry["id"] = JsonUtil.GetStr(info, "id", "");
                entry["name"] = kv.Key;
                entry["server_count"] = cnt;
                entry["vless_count"] = vlessCnt;
                entry["vless_reality_count"] = vlessRealCnt;
                entry["hy2_count"] = hy2Cnt;
                entry["other_count"] = otherCnt;
                entry["pct_vless"] = cnt > 0 ? Math.Round(((double)vlessRealCnt / cnt) * 100.0, 1) : 0.0;
                entry["pct_hy2"] = cnt > 0 ? Math.Round(((double)hy2Cnt / cnt) * 100.0, 1) : 0.0;
                entry["in_memory"] = JsonUtil.GetBool(info, "in_memory", false);
                entry["match_reason"] = JsonUtil.GetStr(info, "match_reason", "");
                entry["match_score"] = JsonUtil.GetDouble(info, "match_score", 0.0);
                entry["domain"] = JsonUtil.GetStr(info, "domain", "");
                list.Add(entry);
            }
            return list;
        }

        private List<object> BuildSanitizedServers()
        {
            List<object> list = new List<object>(Servers.Count);
            for (int i = 0; i < Servers.Count; i++)
                list.Add(SanitizeServer(i, Servers[i]));
            return list;
        }

        private List<KeyValuePair<int, Dictionary<string, object>>> SelectIndexedServers(
            string subKey,
            IList serverIndices,
            bool onlyAlive,
            out string label)
        {
            List<KeyValuePair<int, Dictionary<string, object>>> chosen = new List<KeyValuePair<int, Dictionary<string, object>>>();

            if (serverIndices != null)
            {
                for (int i = 0; i < serverIndices.Count; i++)
                {
                    try
                    {
                        int idx = Convert.ToInt32(serverIndices[i], CultureInfo.InvariantCulture);
                        if (idx >= 0 && idx < Servers.Count)
                            chosen.Add(new KeyValuePair<int, Dictionary<string, object>>(idx, Servers[idx]));
                    }
                    catch { }
                }
                label = "Выбранные узлы";
            }
            else if (string.IsNullOrEmpty(subKey) || subKey == "__ALL__" || subKey == "all" || subKey == "Все подписки (All)")
            {
                for (int i = 0; i < Servers.Count; i++)
                    chosen.Add(new KeyValuePair<int, Dictionary<string, object>>(i, Servers[i]));
                label = "Все подписки (All)";
            }
            else
            {
                string targetName = subKey;
                if (!SubsSummary.ContainsKey(subKey))
                {
                    foreach (KeyValuePair<string, Dictionary<string, object>> kv in SubsSummary)
                    {
                        if (JsonUtil.GetStr(kv.Value, "id", "") == subKey)
                        {
                            targetName = kv.Key;
                            break;
                        }
                    }
                }

                Dictionary<string, object> subInfo;
                if (SubsSummary.TryGetValue(targetName, out subInfo))
                {
                    HashSet<Dictionary<string, object>> targetSet = new HashSet<Dictionary<string, object>>(
                        new ReferenceEqualityComparer<Dictionary<string, object>>());
                    List<Dictionary<string, object>> srvs = subInfo["servers"] as List<Dictionary<string, object>>;
                    if (srvs != null)
                    {
                        for (int i = 0; i < srvs.Count; i++)
                            targetSet.Add(srvs[i]);
                    }
                    for (int i = 0; i < Servers.Count; i++)
                    {
                        if (targetSet.Contains(Servers[i]))
                            chosen.Add(new KeyValuePair<int, Dictionary<string, object>>(i, Servers[i]));
                    }
                    label = targetName;
                }
                else
                {
                    label = subKey;
                }
            }

            if (onlyAlive && PingResults.Count > 0)
            {
                List<KeyValuePair<int, Dictionary<string, object>>> aliveOnly = new List<KeyValuePair<int, Dictionary<string, object>>>();
                for (int i = 0; i < chosen.Count; i++)
                {
                    Dictionary<string, object> pr;
                    if (PingResults.TryGetValue(chosen[i].Key, out pr) && JsonUtil.GetBool(pr, "alive", false))
                        aliveOnly.Add(chosen[i]);
                }
                chosen = aliveOnly;
            }

            return chosen;
        }

        private List<Dictionary<string, object>> SelectServers(string subKey, IList serverIndices, bool onlyAlive, out string label)
        {
            List<KeyValuePair<int, Dictionary<string, object>>> pairs = SelectIndexedServers(subKey, serverIndices, onlyAlive, out label);
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>(pairs.Count);
            for (int i = 0; i < pairs.Count; i++)
                list.Add(pairs[i].Value);
            return list;
        }

        // Direct synchronous call for WPF UI (replaces PythonBridge.Call)
        public Dictionary<string, object> Call(string cmd, Dictionary<string, object> extra)
        {
            Dictionary<string, object> req = new Dictionary<string, object>();
            req["cmd"] = cmd;
            if (extra != null)
            {
                foreach (KeyValuePair<string, object> kv in extra)
                    req[kv.Key] = kv.Value;
            }

            Dictionary<string, object> resp = HandleCommand(req);
            if (!JsonUtil.GetBool(resp, "ok", false))
            {
                string errFallback = JsonUtil.GetStr(resp, "error", "Неизвестная ошибка ядра.");
                string errRu = JsonUtil.GetStr(resp, "error_ru", errFallback);
                string errEn = JsonUtil.GetStr(resp, "error_en", resp.ContainsKey("error") ? errFallback : "Unknown core error.");
                throw new CoreCallException(errRu, errEn);
            }
            Dictionary<string, object> data = JsonUtil.GetDict(resp, "data");
            return data ?? new Dictionary<string, object>();
        }

        public Dictionary<string, object> HandleCommand(Dictionary<string, object> req)
        {
            lock (_lockObj)
            {
                string cmd = (JsonUtil.GetStr(req, "cmd", "") ?? "").Trim().ToLowerInvariant();
                object reqId = (req != null && req.ContainsKey("id")) ? req["id"] : null;

                Dictionary<string, object> resp = new Dictionary<string, object>();
                resp["id"] = reqId;

                try
                {
                    Dictionary<string, object> data;
                    if (cmd == "status") data = CmdStatus();
                    else if (cmd == "scan") data = CmdScan();
                    else if (cmd == "ping") data = CmdPing(req);
                    else if (cmd == "get_server_config") data = CmdGetServerConfig(req);
                    else if (cmd == "export") data = CmdExport(req);
                    else if (cmd == "copy") data = CmdCopy(req);
                    else if (cmd == "diagnose") data = CmdDiagnose();
                    else if (cmd == "clean_logs") data = CmdCleanLogs();
                    else if (cmd == "clear") data = CmdClear(req);
                    else if (cmd == "import_output") data = CmdImportOutput(req);
                    else if (cmd == "save_settings") data = CmdSaveSettings(req);
                    else if (cmd == "get_settings")
                    {
                        data = new Dictionary<string, object>();
                        data["settings"] = new Dictionary<string, object>(Settings);
                    }
                    else if (cmd == "quit")
                    {
                        data = new Dictionary<string, object>();
                        data["bye"] = true;
                    }
                    else
                    {
                        string unknownRu = "Неизвестная команда: " + cmd;
                        string unknownEn = "Unknown command: " + cmd;
                        resp["ok"] = false;
                        resp["error"] = unknownRu;
                        resp["error_ru"] = unknownRu;
                        resp["error_en"] = unknownEn;
                        return resp;
                    }

                    resp["ok"] = true;
                    resp["data"] = data;
                    return resp;
                }
                catch (Exception ex)
                {
                    string errRu = CoreError.GetRu(ex);
                    string errEn = CoreError.GetEn(ex);
                    AppLogger.Error("CoreSession", "Command '" + cmd + "' failed: " + errEn);
                    resp["ok"] = false;
                    resp["error"] = errRu;
                    resp["error_ru"] = errRu;
                    resp["error_en"] = errEn;
                    return resp;
                }
            }
        }

        private Dictionary<string, object> CmdStatus()
        {
            Dictionary<string, object> proc = Detector.FindHappProcess();
            Dictionary<string, object> inst = Detector.DetectHappInstallation();
            List<Dictionary<string, object>> allProcs = Detector.FindAllHappProcesses();

            Dictionary<string, object> pingsDict = new Dictionary<string, object>();
            foreach (KeyValuePair<int, Dictionary<string, object>> kv in PingResults)
                pingsDict[kv.Key.ToString(CultureInfo.InvariantCulture)] = kv.Value;

            Dictionary<string, object> cachedSession = new Dictionary<string, object>();
            cachedSession["has_data"] = Servers.Count > 0;
            cachedSession["source"] = LoadedSource;
            cachedSession["saved_at"] = LastSavedAt;
            cachedSession["elapsed_sec"] = LastScanElapsed;
            cachedSession["regions_scanned"] = LastScanRegions;
            cachedSession["scanned_at"] = LastScanAt;
            cachedSession["total_servers"] = Servers.Count;
            cachedSession["subscription_count"] = SubsSummary.Count;
            cachedSession["subscriptions"] = BuildSubEntries();
            cachedSession["servers"] = BuildSanitizedServers();
            cachedSession["ping_results"] = pingsDict;

            Dictionary<string, object> data = new Dictionary<string, object>();
            data["app_name"] = AppInfo.AppName;
            data["version"] = AppInfo.Version;
            data["app_dir"] = AppDir;
            data["output_dir"] = OutputDir;
            data["logs_dir"] = LogsDir;
            data["happ_running"] = (proc != null);
            data["happ_process_count"] = allProcs.Count;
            data["happ_process"] = proc;
            data["happ_installation"] = inst;
            data["settings"] = new Dictionary<string, object>(Settings);
            data["is_64bit"] = Environment.Is64BitProcess;
            data["runtime"] = ".NET Framework " + Environment.Version.ToString();
            data["output_has_files"] = Storage.HasOutputFiles(OutputDir, Settings);
            data["cached_session"] = cachedSession;
            return data;
        }

        private Dictionary<string, object> CmdScan()
        {
            Dictionary<string, object> proc = Detector.FindHappProcess();
            if (proc == null)
                throw CoreError.InvalidOp(
                    "Процесс Happ.exe не запущен. Откройте Happ и обновите подписки.",
                    "Happ.exe is not running. Open Happ and update your subscriptions.");

            int pid = JsonUtil.GetInt(proc, "pid", 0);
            List<Dictionary<string, object>> logSubs = SubscriptionMatcher.ParseSubscriptionsFromLog(null);
            List<string> candidateSids = new List<string>();
            for (int i = 0; i < logSubs.Count; i++)
                candidateSids.Add(JsonUtil.GetStr(logSubs[i], "id", ""));

            MemoryScanResult scanRes = MemoryScanner.ScanHappMemoryFull(pid, candidateSids);
            if (scanRes.RawConfigs.Count == 0)
                throw CoreError.InvalidOp(
                    "В памяти Happ не найдено конфигураций серверов. Нажмите 'Обновить' в Happ.",
                    "No server configurations found in Happ memory. Click 'Update' in Happ.");

            List<Dictionary<string, object>> servers = Normalizer.NormalizeAndDeduplicate(scanRes.RawConfigs);
            if (servers.Count == 0)
                throw CoreError.InvalidOp(
                    "Не удалось нормализовать ни одного валидного сервера.",
                    "Failed to normalize any valid servers.");

            Dictionary<string, Dictionary<string, object>> subsSummary = SubscriptionMatcher.ClassifyServersBySubscription(
                servers,
                null,
                scanRes.MemSubTitles,
                scanRes.MemSubRecords,
                null);

            Servers = servers;
            SubsSummary = subsSummary;
            PingResults = new Dictionary<int, Dictionary<string, object>>();
            LastScanElapsed = Math.Round(scanRes.ElapsedSec, 2);
            LastScanRegions = scanRes.RegionsScanned;
            LastScanAt = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            PersistState();

            Dictionary<string, object> data = new Dictionary<string, object>();
            data["pid"] = pid;
            data["elapsed_sec"] = LastScanElapsed;
            data["regions_scanned"] = LastScanRegions;
            data["scanned_at"] = LastScanAt;
            data["total_servers"] = Servers.Count;
            data["subscription_count"] = SubsSummary.Count;
            data["subscriptions"] = BuildSubEntries();
            data["servers"] = BuildSanitizedServers();
            data["stats"] = ComputeStats(Servers);
            return data;
        }

        private Dictionary<string, object> CmdPing(Dictionary<string, object> req)
        {
            string subKey = JsonUtil.GetStr(req, "sub_key", null);
            IList indices = JsonUtil.GetList(req, "server_indices");
            double timeout = JsonUtil.GetDouble(req, "timeout", 2.5);
            timeout = Math.Max(0.5, Math.Min(timeout, 10.0));

            string subName;
            List<KeyValuePair<int, Dictionary<string, object>>> indexed = SelectIndexedServers(subKey, indices, false, out subName);
            if (indexed.Count == 0)
                throw CoreError.InvalidOp(
                    "Нет серверов для проверки пинга. Сначала извлеките серверы из Happ.",
                    "No servers available to ping. Extract servers from Happ first.");

            Stopwatch sw = Stopwatch.StartNew();
            Dictionary<int, Dictionary<string, object>> batch = Pinger.PingServersBatch(indexed, timeout, 24);
            sw.Stop();
            double elapsed = Math.Round(sw.Elapsed.TotalSeconds, 2);

            foreach (KeyValuePair<int, Dictionary<string, object>> kv in batch)
                PingResults[kv.Key] = kv.Value;
            PersistState();

            int aliveCount = 0;
            int? bestMs = null;
            Dictionary<string, object> resultsStr = new Dictionary<string, object>();
            foreach (KeyValuePair<int, Dictionary<string, object>> kv in batch)
            {
                resultsStr[kv.Key.ToString(CultureInfo.InvariantCulture)] = kv.Value;
                if (JsonUtil.GetBool(kv.Value, "alive", false))
                {
                    aliveCount++;
                    int rtt = JsonUtil.GetInt(kv.Value, "rtt_ms", 0);
                    if (rtt > 0 && (!bestMs.HasValue || rtt < bestMs.Value))
                        bestMs = rtt;
                }
            }

            Dictionary<string, object> data = new Dictionary<string, object>();
            data["sub_name"] = subName;
            data["total"] = batch.Count;
            data["alive_count"] = aliveCount;
            data["dead_count"] = batch.Count - aliveCount;
            data["best_ms"] = bestMs.HasValue ? (object)bestMs.Value : null;
            data["elapsed_sec"] = elapsed;
            data["results"] = resultsStr;
            return data;
        }

        private static void AddFieldIfKept(List<object> list, string label, string value, HashSet<string> alwaysKeep)
        {
            if (!string.IsNullOrEmpty(value) || alwaysKeep.Contains(label))
            {
                Dictionary<string, object> fd = new Dictionary<string, object>();
                fd["label"] = label;
                fd["value"] = value ?? "";
                list.Add(fd);
            }
        }

        private Dictionary<string, object> CmdGetServerConfig(Dictionary<string, object> req)
        {
            int idx = JsonUtil.GetInt(req, "idx", -1);
            if (idx < 0 || idx >= Servers.Count)
                throw CoreError.Attach(
                    new ArgumentOutOfRangeException("idx", "Сервер с индексом " + idx + " не найден."),
                    "Сервер с индексом " + idx + " не найден.",
                    "Server with index " + idx + " was not found.");

            Dictionary<string, object> s = Servers[idx];
            string statKey;
            string uri = Exporter.BuildServerUri(s, out statKey) ?? "";

            string rawJson = "";
            if (s.ContainsKey("full_config") && s["full_config"] != null)
                rawJson = JsonUtil.Stringify(s["full_config"], true);
            else if (s.ContainsKey("outbound") && s["outbound"] != null)
                rawJson = JsonUtil.Stringify(s["outbound"], true);

            string alpnStr = "";
            IList alpnVal = JsonUtil.GetList(s, "alpn");
            if (alpnVal != null && alpnVal.Count > 0)
            {
                List<string> parts = new List<string>();
                for (int i = 0; i < alpnVal.Count; i++)
                    if (alpnVal[i] != null) parts.Add(alpnVal[i].ToString());
                alpnStr = string.Join(", ", parts.ToArray());
            }
            else
            {
                alpnStr = JsonUtil.GetStr(s, "alpn", "");
            }

            string pwAuth = JsonUtil.GetStr(s, "password", "");
            if (string.IsNullOrEmpty(pwAuth)) pwAuth = JsonUtil.GetStr(s, "auth", "");
            string net = JsonUtil.GetStr(s, "network", "").ToLowerInvariant();

            HashSet<string> alwaysKeep = new HashSet<string>(StringComparer.Ordinal)
            {
                "Название", "Подписка", "Протокол", "Транспорт", "Адрес", "Порт", "Безопасность"
            };

            List<object> filteredFields = new List<object>();
            AddFieldIfKept(filteredFields, "Название", JsonUtil.GetStr(s, "name", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "Подписка", JsonUtil.GetStr(s, "subscription", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "Протокол", JsonUtil.GetStr(s, "protocol", "").ToUpperInvariant(), alwaysKeep);
            AddFieldIfKept(filteredFields, "Транспорт", net, alwaysKeep);
            AddFieldIfKept(filteredFields, "Адрес", JsonUtil.GetStr(s, "address", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "Порт", JsonUtil.GetStr(s, "port", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "UUID", JsonUtil.GetStr(s, "uuid", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "Пароль / Auth", pwAuth, alwaysKeep);
            AddFieldIfKept(filteredFields, "Метод (SS)", JsonUtil.GetStr(s, "method", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "Шифрование", JsonUtil.GetStr(s, "encryption", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "Безопасность", JsonUtil.GetStr(s, "security", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "SNI", JsonUtil.GetStr(s, "sni", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "Fingerprint", JsonUtil.GetStr(s, "fingerprint", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "PublicKey (pbk)", JsonUtil.GetStr(s, "publicKey", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "ShortID (sid)", JsonUtil.GetStr(s, "shortId", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "SpiderX (spx)", JsonUtil.GetStr(s, "spiderX", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "Flow", JsonUtil.GetStr(s, "flow", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "ServiceName (gRPC)", JsonUtil.GetStr(s, "serviceName", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "Path (xHTTP)", JsonUtil.GetStr(s, "xhttp_path", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "Mode (xHTTP)", net == "xhttp" ? JsonUtil.GetStr(s, "xhttp_mode", "") : "", alwaysKeep);
            AddFieldIfKept(filteredFields, "Host (xHTTP)", JsonUtil.GetStr(s, "xhttp_host", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "Path (WS)", JsonUtil.GetStr(s, "ws_path", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "Host (WS)", JsonUtil.GetStr(s, "ws_host", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "ALPN", alpnStr, alwaysKeep);
            AddFieldIfKept(filteredFields, "Obfs", JsonUtil.GetStr(s, "obfs", ""), alwaysKeep);
            AddFieldIfKept(filteredFields, "Obfs Password", JsonUtil.GetStr(s, "obfs_password", ""), alwaysKeep);

            Dictionary<string, object> data = new Dictionary<string, object>();
            data["idx"] = idx;
            data["name"] = JsonUtil.GetStr(s, "name", "");
            data["subscription"] = JsonUtil.GetStr(s, "subscription", "");
            data["protocol"] = JsonUtil.GetStr(s, "protocol", "");
            data["network"] = JsonUtil.GetStr(s, "network", "");
            data["uri"] = uri;
            data["fields"] = filteredFields;
            data["raw_json"] = rawJson;
            return data;
        }

        private Dictionary<string, object> CmdExport(Dictionary<string, object> req)
        {
            string mode = (JsonUtil.GetStr(req, "mode", "full") ?? "full").Trim().ToLowerInvariant();
            string subKey = JsonUtil.GetStr(req, "sub_key", null);
            bool onlyAlive = JsonUtil.GetBool(req, "only_alive", false);

            string subName;
            List<Dictionary<string, object>> targetServers = SelectServers(subKey, null, onlyAlive, out subName);
            if (targetServers.Count == 0)
            {
                if (onlyAlive && PingResults.Count > 0)
                    throw CoreError.InvalidOp(
                        "Нет рабочих серверов в выбранной подписке по результатам пинга.",
                        "No alive servers in the selected subscription based on ping results.");
                throw CoreError.InvalidOp(
                    "Нет серверов для экспорта. Сначала выполните сканирование Happ.",
                    "No servers to export. Extract servers from Happ first.");
            }

            Dictionary<string, object> cfg = new Dictionary<string, object>(Settings);
            bool isFull;
            bool doCopy;

            if (mode == "v2rayn")
            {
                cfg["export_txt"] = true;
                cfg["export_json"] = false;
                cfg["export_csv"] = false;
                isFull = false;
                doCopy = JsonUtil.GetBool(cfg, "auto_copy_clipboard", true);
            }
            else if (mode == "json_only")
            {
                cfg["export_txt"] = false;
                cfg["export_json"] = true;
                cfg["export_csv"] = false;
                isFull = true;
                doCopy = false;
            }
            else if (mode == "clipboard_only")
            {
                List<string> links = new List<string>();
                Dictionary<string, object> statsObj = new Dictionary<string, object>();
                for (int i = 0; i < targetServers.Count; i++)
                {
                    string sk;
                    string uri = Exporter.BuildServerUri(targetServers[i], out sk);
                    if (!string.IsNullOrEmpty(uri))
                    {
                        links.Add(uri);
                        int prev = JsonUtil.GetInt(statsObj, sk, 0);
                        statsObj[sk] = prev + 1;
                    }
                }
                bool copiedCb = links.Count > 0 && Win32Api.CopyToClipboard(string.Join("\n", links.ToArray()) + "\n");
                PersistState();

                Dictionary<string, object> cbData = new Dictionary<string, object>();
                cbData["mode"] = mode;
                cbData["sub_name"] = subName;
                cbData["count"] = links.Count;
                cbData["stats"] = statsObj;
                cbData["saved_files"] = new Dictionary<string, object>();
                cbData["copied"] = copiedCb;
                return cbData;
            }
            else
            {
                isFull = JsonUtil.GetBool(cfg, "export_json", true) || JsonUtil.GetBool(cfg, "export_csv", true);
                doCopy = JsonUtil.GetBool(cfg, "auto_copy_clipboard", true);
            }

            ExportResult exp = Exporter.ExportServers(targetServers, OutputDir, cfg, subName, isFull);
            bool copied = false;
            if (doCopy && exp.Links.Count > 0)
                copied = Win32Api.CopyToClipboard(string.Join("\n", exp.Links.ToArray()) + "\n");

            PersistState();

            Dictionary<string, object> statsDict = new Dictionary<string, object>();
            foreach (KeyValuePair<string, int> kv in exp.Stats)
                statsDict[kv.Key] = kv.Value;

            Dictionary<string, object> filesDict = new Dictionary<string, object>();
            foreach (KeyValuePair<string, string> kv in exp.SavedFiles)
                filesDict[kv.Key] = kv.Value;

            Dictionary<string, object> data = new Dictionary<string, object>();
            data["mode"] = mode;
            data["sub_name"] = subName;
            data["count"] = exp.Links.Count;
            data["stats"] = statsDict;
            data["saved_files"] = filesDict;
            data["copied"] = copied;
            return data;
        }

        private Dictionary<string, object> CmdCopy(Dictionary<string, object> req)
        {
            string subKey = JsonUtil.GetStr(req, "sub_key", null);
            IList indices = JsonUtil.GetList(req, "server_indices");
            bool onlyAlive = JsonUtil.GetBool(req, "only_alive", false);

            string subName;
            List<Dictionary<string, object>> targetServers = SelectServers(subKey, indices, onlyAlive, out subName);
            if (targetServers.Count == 0)
            {
                if (onlyAlive && PingResults.Count > 0)
                    throw CoreError.InvalidOp(
                        "Нет рабочих серверов для копирования по результатам пинга.",
                        "No alive servers to copy based on ping results.");
                throw CoreError.InvalidOp(
                    "Нет серверов для копирования.",
                    "No servers to copy.");
            }

            List<string> links = new List<string>();
            for (int i = 0; i < targetServers.Count; i++)
            {
                string sk;
                string uri = Exporter.BuildServerUri(targetServers[i], out sk);
                if (!string.IsNullOrEmpty(uri))
                    links.Add(uri);
            }
            if (links.Count == 0)
                throw CoreError.InvalidOp(
                    "Не удалось сформировать ни одной ссылки.",
                    "Failed to build any share links.");

            bool copied = Win32Api.CopyToClipboard(string.Join("\n", links.ToArray()) + "\n");
            Dictionary<string, object> data = new Dictionary<string, object>();
            data["sub_name"] = subName;
            data["count"] = links.Count;
            data["copied"] = copied;
            return data;
        }

        private Dictionary<string, object> CmdDiagnose()
        {
            if (!Directory.Exists(LogsDir))
                Directory.CreateDirectory(LogsDir);
            Dictionary<string, object> diag = Detector.GetSystemDiagnosis();
            string diagFile = Path.Combine(
                LogsDir,
                "diagnostics_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".json");
            File.WriteAllText(diagFile, JsonUtil.Stringify(diag, true), new System.Text.UTF8Encoding(false));

            Dictionary<string, object> data = new Dictionary<string, object>();
            data["file"] = diagFile;
            data["diagnostics"] = diag;
            return data;
        }

        private Dictionary<string, object> CmdCleanLogs()
        {
            int count = AppLogger.CleanLogs(LogsDir);
            Dictionary<string, object> data = new Dictionary<string, object>();
            data["removed"] = count;
            return data;
        }

        private Dictionary<string, object> CmdClear(Dictionary<string, object> req)
        {
            int prevCount = Servers.Count;
            Servers = new List<Dictionary<string, object>>();
            SubsSummary = new Dictionary<string, Dictionary<string, object>>();
            PingResults = new Dictionary<int, Dictionary<string, object>>();
            LastScanElapsed = 0.0;
            LastScanRegions = 0;
            LastScanAt = "";
            LoadedSource = "";
            LastSavedAt = "";

            bool dbCleared = Storage.ClearSessionDb(AppDir);
            bool shouldClearCb = JsonUtil.GetBool(req, "clear_clipboard", true);
            bool cbCleared = shouldClearCb && Win32Api.ClearClipboard();

            AppLogger.Info(
                "CoreSession",
                string.Format(CultureInfo.InvariantCulture, "Server list cleared (previous_nodes={0}, db_cleared={1}, cb_cleared={2})", prevCount, dbCleared, cbCleared));

            Dictionary<string, object> data = new Dictionary<string, object>();
            data["cleared"] = prevCount;
            data["db_cleared"] = dbCleared;
            data["clipboard_cleared"] = cbCleared;
            data["output_has_files"] = Storage.HasOutputFiles(OutputDir, Settings);
            return data;
        }

        private Dictionary<string, object> CmdImportOutput(Dictionary<string, object> req)
        {
            string filePath = JsonUtil.GetStr(req, "file_path", null);
            if (filePath != null)
            {
                filePath = filePath.Trim();
                if (filePath.Length == 0)
                    filePath = null;
            }

            SessionDbLoadResult res = Storage.ImportFromOutput(OutputDir, Settings, filePath);
            if (!res.HasData)
            {
                if (!string.IsNullOrEmpty(filePath))
                    throw CoreError.InvalidOp(
                        "В выбранном файле не найдено валидных серверов: " + Path.GetFileName(filePath),
                        "No valid servers found in the selected file: " + Path.GetFileName(filePath));
                throw CoreError.InvalidOp(
                    "В папке output не найдено сохранённых файлов серверов (.json / .txt).",
                    "No saved server files (.json / .txt) found in the output folder.");
            }

            Servers = res.Servers;
            SubsSummary = res.SubsSummary;
            PingResults = new Dictionary<int, Dictionary<string, object>>();
            LastScanElapsed = 0.0;
            LastScanRegions = 0;
            LastScanAt = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            LoadedSource = res.Source;
            PersistState();

            List<object> filesObj = new List<object>();
            for (int i = 0; i < res.FilesLoaded.Count; i++)
                filesObj.Add(res.FilesLoaded[i]);

            Dictionary<string, object> data = new Dictionary<string, object>();
            data["source"] = res.Source;
            data["files_loaded"] = filesObj;
            data["total_servers"] = Servers.Count;
            data["subscription_count"] = SubsSummary.Count;
            data["subscriptions"] = BuildSubEntries();
            data["servers"] = BuildSanitizedServers();
            data["output_has_files"] = Storage.HasOutputFiles(OutputDir, Settings);
            return data;
        }

        private Dictionary<string, object> CmdSaveSettings(Dictionary<string, object> req)
        {
            Dictionary<string, object> incoming = JsonUtil.GetDict(req, "settings");
            if (incoming == null)
                throw CoreError.Attach(
                    new ArgumentException("Некорректный объект settings."),
                    "Некорректный объект settings.",
                    "Invalid settings object.");
            foreach (KeyValuePair<string, object> kv in incoming)
                Settings[kv.Key] = kv.Value;

            string savedPath = Storage.SaveSettings(Settings, AppDir);
            LogsDir = Path.Combine(AppDir, JsonUtil.GetStr(Settings, "logs_dir", "logs"));
            OutputDir = Path.Combine(AppDir, JsonUtil.GetStr(Settings, "output_dir", "output"));
            AppLogger.Configure(LogsDir, true);

            Dictionary<string, object> data = new Dictionary<string, object>();
            data["path"] = savedPath;
            data["settings"] = new Dictionary<string, object>(Settings);
            return data;
        }

        public void Dispose()
        {
            // No external processes to clean up in pure C# standalone mode
        }
    }
}
