using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace HappServerExtractorCore
{
    public class SessionDbLoadResult
    {
        public bool HasData = false;
        public string Source = "";
        public string SavedAt = "";
        public double ElapsedSec = 0.0;
        public int RegionsScanned = 0;
        public string ScannedAt = "";
        public List<Dictionary<string, object>> Servers = new List<Dictionary<string, object>>();
        public Dictionary<string, Dictionary<string, object>> SubsSummary = new Dictionary<string, Dictionary<string, object>>();
        public Dictionary<int, Dictionary<string, object>> PingResults = new Dictionary<int, Dictionary<string, object>>();
        public List<string> FilesLoaded = new List<string>();
    }

    internal sealed class ReferenceEqualityComparer<T> : IEqualityComparer<T> where T : class
    {
        public bool Equals(T x, T y)
        {
            return object.ReferenceEquals(x, y);
        }

        public int GetHashCode(T obj)
        {
            return RuntimeHelpers.GetHashCode(obj);
        }
    }

    public static class Storage
    {
        public static Dictionary<string, object> CreateDefaultSettings()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["output_dir"] = "output";
            d["logs_dir"] = "logs";
            d["auto_copy_clipboard"] = true;
            d["export_txt"] = true;
            d["export_json"] = true;
            d["export_csv"] = true;
            d["txt_filename"] = "happ_servers.txt";
            d["json_filename"] = "happ_servers_export.json";
            d["csv_filename"] = "happ_servers_summary.csv";
            d["language"] = "ru";
            d["theme"] = "system";
            return d;
        }

        public static Dictionary<string, object> LoadSettings(string baseDir)
        {
            Dictionary<string, object> settings = CreateDefaultSettings();
            if (string.IsNullOrEmpty(baseDir))
                return settings;
            string cfgPath = Path.Combine(baseDir, "config", "settings.json");
            if (File.Exists(cfgPath))
            {
                try
                {
                    string raw = File.ReadAllText(cfgPath, Encoding.UTF8);
                    Dictionary<string, object> userCfg = JsonUtil.ParseDict(raw);
                    foreach (KeyValuePair<string, object> kv in userCfg)
                        settings[kv.Key] = kv.Value;
                }
                catch (Exception ex)
                {
                    AppLogger.Warning("Storage", "Failed to read settings file " + cfgPath + ": " + ex.Message);
                }
            }
            return settings;
        }

        public static string SaveSettings(Dictionary<string, object> settings, string baseDir)
        {
            string cfgDir = Path.Combine(baseDir, "config");
            if (!Directory.Exists(cfgDir))
                Directory.CreateDirectory(cfgDir);
            string cfgPath = Path.Combine(cfgDir, "settings.json");
            Dictionary<string, object> merged = CreateDefaultSettings();
            if (settings != null)
            {
                foreach (KeyValuePair<string, object> kv in settings)
                    merged[kv.Key] = kv.Value;
            }
            AtomicWriteJson(cfgPath, merged);
            return cfgPath;
        }

        public static string GetDbPath(string appDir)
        {
            return Path.Combine(appDir, "data", "servers_db.json");
        }

        private static void AtomicWriteJson(string path, Dictionary<string, object> payload)
        {
            string fullPath = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            string tmpPath = fullPath + ".tmp";
            File.WriteAllText(tmpPath, JsonUtil.Stringify(payload, true), new UTF8Encoding(false));

            if (File.Exists(fullPath))
            {
                try
                {
                    File.Replace(tmpPath, fullPath, null, true);
                    return;
                }
                catch
                {
                    // Fallback for FAT32/exFAT flash drives where ReplaceFile may fail
                    File.Copy(tmpPath, fullPath, true);
                    try { File.Delete(tmpPath); } catch { }
                    return;
                }
            }
            File.Move(tmpPath, fullPath);
        }

        private static Dictionary<string, Dictionary<string, object>> RebuildSubsSummary(
            List<Dictionary<string, object>> servers,
            string defaultSub)
        {
            Dictionary<string, Dictionary<string, object>> summary = new Dictionary<string, Dictionary<string, object>>();
            for (int i = 0; i < servers.Count; i++)
            {
                Dictionary<string, object> s = servers[i];
                string subName = (JsonUtil.GetStr(s, "subscription", "") ?? "").Trim();
                if (string.IsNullOrEmpty(subName))
                    subName = defaultSub;
                s["subscription"] = subName;
                string subId = JsonUtil.GetStr(s, "sub_id", "");

                Dictionary<string, object> entry;
                if (!summary.TryGetValue(subName, out entry))
                {
                    entry = new Dictionary<string, object>();
                    entry["id"] = subId;
                    List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
                    list.Add(s);
                    entry["servers"] = list;
                    entry["in_memory"] = false;
                    entry["match_reason"] = "restored";
                    entry["match_score"] = 0.0;
                    entry["domain"] = "";
                    summary[subName] = entry;
                }
                else
                {
                    List<Dictionary<string, object>> list = entry["servers"] as List<Dictionary<string, object>>;
                    if (list != null)
                        list.Add(s);
                    if (string.IsNullOrEmpty(JsonUtil.GetStr(entry, "id", "")) && !string.IsNullOrEmpty(subId))
                        entry["id"] = subId;
                }
            }
            return summary;
        }

        public static string SaveSessionDb(
            string appDir,
            List<Dictionary<string, object>> servers,
            Dictionary<string, Dictionary<string, object>> subsSummary,
            Dictionary<int, Dictionary<string, object>> pingResults,
            double elapsedSec,
            int regionsScanned,
            string scannedAt,
            out string savedAt)
        {
            string dbPath = GetDbPath(appDir);
            savedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

            Dictionary<Dictionary<string, object>, int> objToIdx = new Dictionary<Dictionary<string, object>, int>(
                new ReferenceEqualityComparer<Dictionary<string, object>>());
            for (int i = 0; i < servers.Count; i++)
                objToIdx[servers[i]] = i;

            Dictionary<string, object> subsSerialized = new Dictionary<string, object>();
            if (subsSummary != null)
            {
                foreach (KeyValuePair<string, Dictionary<string, object>> kv in subsSummary)
                {
                    Dictionary<string, object> info = kv.Value;
                    List<int> indices = new List<int>();
                    List<Dictionary<string, object>> srvList = info.ContainsKey("servers") ? (info["servers"] as List<Dictionary<string, object>>) : null;
                    if (srvList != null)
                    {
                        for (int si = 0; si < srvList.Count; si++)
                        {
                            int idx;
                            if (objToIdx.TryGetValue(srvList[si], out idx))
                                indices.Add(idx);
                        }
                    }

                    Dictionary<string, object> subEntry = new Dictionary<string, object>();
                    subEntry["id"] = JsonUtil.GetStr(info, "id", "");
                    subEntry["in_memory"] = JsonUtil.GetBool(info, "in_memory", false);
                    subEntry["match_reason"] = JsonUtil.GetStr(info, "match_reason", "");
                    subEntry["match_score"] = JsonUtil.GetDouble(info, "match_score", 0.0);
                    subEntry["domain"] = JsonUtil.GetStr(info, "domain", "");
                    subEntry["server_indices"] = indices;
                    subsSerialized[kv.Key] = subEntry;
                }
            }

            Dictionary<string, object> pingSerialized = new Dictionary<string, object>();
            if (pingResults != null)
            {
                foreach (KeyValuePair<int, Dictionary<string, object>> kv in pingResults)
                    pingSerialized[kv.Key.ToString(CultureInfo.InvariantCulture)] = kv.Value;
            }

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["version"] = AppInfo.Version;
            payload["cleared"] = false;
            payload["saved_at"] = savedAt;
            payload["elapsed_sec"] = Math.Round(elapsedSec, 2);
            payload["regions_scanned"] = regionsScanned;
            payload["scanned_at"] = scannedAt ?? "";
            payload["servers"] = servers;
            payload["subscriptions"] = subsSerialized;
            payload["ping_results"] = pingSerialized;

            AtomicWriteJson(dbPath, payload);
            AppLogger.Info("Storage", string.Format(CultureInfo.InvariantCulture, "Server database saved: {0} ({1} nodes, {2} subs)", dbPath, servers.Count, subsSerialized.Count));
            return dbPath;
        }

        public static bool ClearSessionDb(string appDir)
        {
            string dbPath = GetDbPath(appDir);
            string tmpPath = dbPath + ".tmp";
            if (File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { }
            }

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["version"] = AppInfo.Version;
            payload["cleared"] = true;
            payload["saved_at"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            payload["elapsed_sec"] = 0.0;
            payload["regions_scanned"] = 0;
            payload["scanned_at"] = "";
            payload["servers"] = new List<object>();
            payload["subscriptions"] = new Dictionary<string, object>();
            payload["ping_results"] = new Dictionary<string, object>();

            try
            {
                AtomicWriteJson(dbPath, payload);
                AppLogger.Info("Storage", "Local server database cleared: " + dbPath);
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Warning("Storage", "Failed to clear server database " + dbPath + ": " + ex.Message);
                return false;
            }
        }

        private static string PercentDecode(string s, bool plusAsSpace)
        {
            if (string.IsNullOrEmpty(s))
                return "";
            if (plusAsSpace)
                s = s.Replace('+', ' ');
            try
            {
                return Uri.UnescapeDataString(s);
            }
            catch
            {
                return s;
            }
        }

        private static byte[] DecodeBase64Flexible(string raw, bool urlSafe)
        {
            string s = (raw ?? "").Trim();
            if (urlSafe)
                s = s.Replace('-', '+').Replace('_', '/');
            int pad = (4 - (s.Length % 4)) % 4;
            if (pad > 0)
                s = s + new string('=', pad);
            return Convert.FromBase64String(s);
        }

        private static bool SplitUriManual(
            string uri,
            out string scheme,
            out string username,
            out string password,
            out string host,
            out int port,
            out string query,
            out string fragment)
        {
            scheme = "";
            username = "";
            password = null;
            host = "";
            port = 443;
            query = "";
            fragment = "";

            int schemeSep = uri.IndexOf("://", StringComparison.Ordinal);
            if (schemeSep <= 0)
                return false;
            scheme = uri.Substring(0, schemeSep).ToLowerInvariant();
            string rest = uri.Substring(schemeSep + 3);

            int hashIdx = rest.IndexOf('#');
            if (hashIdx >= 0)
            {
                fragment = rest.Substring(hashIdx + 1);
                rest = rest.Substring(0, hashIdx);
            }

            int qIdx = rest.IndexOf('?');
            if (qIdx >= 0)
            {
                query = rest.Substring(qIdx + 1);
                rest = rest.Substring(0, qIdx);
            }

            int slashIdx = rest.IndexOf('/');
            string authority = (slashIdx >= 0) ? rest.Substring(0, slashIdx) : rest;

            string hostPort = authority;
            int atIdx = authority.LastIndexOf('@');
            if (atIdx >= 0)
            {
                string userInfo = authority.Substring(0, atIdx);
                hostPort = authority.Substring(atIdx + 1);
                int colonUi = userInfo.IndexOf(':');
                if (colonUi >= 0)
                {
                    username = userInfo.Substring(0, colonUi);
                    password = userInfo.Substring(colonUi + 1);
                }
                else
                {
                    username = userInfo;
                }
            }

            if (string.IsNullOrEmpty(hostPort))
                return false;

            if (hostPort.StartsWith("[", StringComparison.Ordinal))
            {
                int closeBracket = hostPort.IndexOf(']');
                if (closeBracket <= 0)
                    return false;
                host = hostPort.Substring(1, closeBracket - 1);
                if (closeBracket + 1 < hostPort.Length && hostPort[closeBracket + 1] == ':')
                {
                    string portStr = hostPort.Substring(closeBracket + 2);
                    int pVal;
                    if (int.TryParse(portStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out pVal) && pVal >= 1 && pVal <= 65535)
                        port = pVal;
                }
            }
            else
            {
                int lastColon = hostPort.LastIndexOf(':');
                if (lastColon > 0)
                {
                    string portStr = hostPort.Substring(lastColon + 1);
                    int pVal;
                    if (int.TryParse(portStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out pVal) && pVal >= 1 && pVal <= 65535)
                    {
                        host = hostPort.Substring(0, lastColon);
                        port = pVal;
                    }
                    else
                    {
                        host = hostPort;
                    }
                }
                else
                {
                    host = hostPort;
                }
            }

            return !string.IsNullOrEmpty(host);
        }

        private static Dictionary<string, string> ParseQueryString(string query)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(query))
                return map;
            string[] pairs = query.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                string pair = pairs[i];
                if (string.IsNullOrEmpty(pair))
                    continue;
                int eq = pair.IndexOf('=');
                string k;
                string v;
                if (eq >= 0)
                {
                    k = PercentDecode(pair.Substring(0, eq), true);
                    v = PercentDecode(pair.Substring(eq + 1), true);
                }
                else
                {
                    k = PercentDecode(pair, true);
                    v = "";
                }
                if (!map.ContainsKey(k))
                    map[k] = v;
            }
            return map;
        }

        private static string Q1(Dictionary<string, string> qs, string key, string fallback)
        {
            string val;
            if (qs.TryGetValue(key, out val))
                return val;
            return fallback;
        }

        public static Dictionary<string, object> ParseUriLine(string line, int idx, string subName)
        {
            string uri = (line ?? "").Trim();
            if (string.IsNullOrEmpty(uri) || uri.IndexOf("://", StringComparison.Ordinal) == -1)
                return null;
            string low = uri.ToLowerInvariant();

            try
            {
                if (low.StartsWith("vmess://", StringComparison.Ordinal))
                {
                    string rawB64 = uri.Substring(8).Trim();
                    string decoded = Encoding.UTF8.GetString(DecodeBase64Flexible(rawB64, false));
                    Dictionary<string, object> data = JsonUtil.ParseDict(decoded);
                    string add = JsonUtil.GetStr(data, "add", "");
                    if (string.IsNullOrEmpty(add))
                        return null;
                    int vPort = JsonUtil.GetInt(data, "port", 443);
                    string net = (JsonUtil.GetStr(data, "net", "tcp") ?? "tcp").ToLowerInvariant();
                    string sec = string.Equals(JsonUtil.GetStr(data, "tls", ""), "tls", StringComparison.OrdinalIgnoreCase) ? "tls" : "none";
                    string ps = JsonUtil.GetStr(data, "ps", "");

                    Dictionary<string, object> srv = new Dictionary<string, object>();
                    srv["id"] = "txt_" + idx;
                    srv["name"] = !string.IsNullOrEmpty(ps) ? ps : (add + ":" + vPort);
                    srv["subscription"] = subName;
                    srv["sub_id"] = "";
                    srv["protocol"] = "vmess";
                    srv["network"] = net;
                    srv["security"] = sec;
                    srv["is_reality"] = false;
                    srv["address"] = add;
                    srv["port"] = vPort;
                    srv["uuid"] = JsonUtil.GetStr(data, "id", "");
                    srv["sni"] = JsonUtil.GetStr(data, "sni", "");
                    srv["fingerprint"] = JsonUtil.GetStr(data, "fp", "");
                    if (net == "ws")
                    {
                        srv["ws_path"] = JsonUtil.GetStr(data, "path", "");
                        srv["ws_host"] = JsonUtil.GetStr(data, "host", "");
                    }
                    else if (net == "grpc")
                    {
                        srv["serviceName"] = JsonUtil.GetStr(data, "path", "");
                    }
                    return srv;
                }

                string scheme, username, password, host, query, fragment;
                int port;
                if (!SplitUriManual(uri, out scheme, out username, out password, out host, out port, out query, out fragment))
                    return null;

                string name = PercentDecode(fragment, false).Trim();
                Dictionary<string, string> qs = ParseQueryString(query);

                if (scheme == "vless")
                {
                    string sec = Q1(qs, "security", "none").ToLowerInvariant();
                    string net = Q1(qs, "type", "tcp").ToLowerInvariant();
                    string ai = Q1(qs, "allowInsecure", "0").ToLowerInvariant();

                    Dictionary<string, object> srv = new Dictionary<string, object>();
                    srv["id"] = "txt_" + idx;
                    srv["name"] = !string.IsNullOrEmpty(name) ? name : (host + ":" + port);
                    srv["subscription"] = subName;
                    srv["sub_id"] = "";
                    srv["protocol"] = "vless";
                    srv["network"] = net;
                    srv["security"] = sec;
                    srv["is_reality"] = (sec == "reality");
                    srv["address"] = host;
                    srv["port"] = port;
                    srv["uuid"] = PercentDecode(username, false);
                    srv["encryption"] = Q1(qs, "encryption", "none");
                    srv["sni"] = Q1(qs, "sni", "");
                    srv["fingerprint"] = Q1(qs, "fp", "");
                    srv["publicKey"] = Q1(qs, "pbk", "");
                    srv["shortId"] = Q1(qs, "sid", "");
                    srv["spiderX"] = Q1(qs, "spx", "");
                    srv["flow"] = (net == "tcp") ? Q1(qs, "flow", "") : "";
                    srv["allow_insecure"] = (ai == "1" || ai == "true");

                    string alpnRaw = Q1(qs, "alpn", "");
                    if (!string.IsNullOrEmpty(alpnRaw))
                    {
                        List<object> alpn = new List<object>();
                        string[] parts = alpnRaw.Split(',');
                        for (int i = 0; i < parts.Length; i++)
                        {
                            string pStr = parts[i].Trim();
                            if (!string.IsNullOrEmpty(pStr))
                                alpn.Add(pStr);
                        }
                        srv["alpn"] = alpn;
                    }
                    if (net == "grpc")
                    {
                        srv["serviceName"] = Q1(qs, "serviceName", "");
                        if (Q1(qs, "mode", "") == "multi")
                            srv["grpc_multi_mode"] = true;
                    }
                    else if (net == "xhttp")
                    {
                        srv["xhttp_path"] = Q1(qs, "path", "");
                        srv["xhttp_mode"] = Q1(qs, "mode", "auto");
                        srv["xhttp_host"] = Q1(qs, "host", "");
                    }
                    else if (net == "ws")
                    {
                        srv["ws_path"] = Q1(qs, "path", "");
                        srv["ws_host"] = Q1(qs, "host", "");
                    }
                    return srv;
                }

                if (scheme == "hysteria2" || scheme == "hy2" || scheme == "hysteria")
                {
                    string auth = PercentDecode(username, false);
                    string ins = Q1(qs, "insecure", "0").ToLowerInvariant();
                    Dictionary<string, object> srv = new Dictionary<string, object>();
                    srv["id"] = "txt_" + idx;
                    srv["name"] = !string.IsNullOrEmpty(name) ? name : (host + ":" + port);
                    srv["subscription"] = subName;
                    srv["sub_id"] = "";
                    srv["protocol"] = "hysteria2";
                    srv["network"] = "udp";
                    srv["security"] = "tls";
                    srv["is_reality"] = false;
                    srv["address"] = host;
                    srv["port"] = port;
                    srv["auth"] = auth;
                    srv["password"] = auth;
                    srv["sni"] = Q1(qs, "sni", host);
                    srv["allow_insecure"] = (ins == "1" || ins == "true");
                    srv["obfs"] = Q1(qs, "obfs", "");
                    srv["obfs_password"] = Q1(qs, "obfs-password", "");
                    return srv;
                }

                if (scheme == "trojan")
                {
                    string pw = PercentDecode(username, false);
                    string net = Q1(qs, "type", "tcp").ToLowerInvariant();
                    string ai = Q1(qs, "allowInsecure", "0").ToLowerInvariant();
                    Dictionary<string, object> srv = new Dictionary<string, object>();
                    srv["id"] = "txt_" + idx;
                    srv["name"] = !string.IsNullOrEmpty(name) ? name : (host + ":" + port);
                    srv["subscription"] = subName;
                    srv["sub_id"] = "";
                    srv["protocol"] = "trojan";
                    srv["network"] = net;
                    srv["security"] = Q1(qs, "security", "tls").ToLowerInvariant();
                    srv["is_reality"] = false;
                    srv["address"] = host;
                    srv["port"] = port;
                    srv["password"] = pw;
                    srv["auth"] = pw;
                    srv["sni"] = Q1(qs, "sni", "");
                    srv["fingerprint"] = Q1(qs, "fp", "");
                    srv["allow_insecure"] = (ai == "1" || ai == "true");
                    if (net == "grpc")
                    {
                        srv["serviceName"] = Q1(qs, "serviceName", "");
                    }
                    else if (net == "ws")
                    {
                        srv["ws_path"] = Q1(qs, "path", "");
                        srv["ws_host"] = Q1(qs, "host", "");
                    }
                    return srv;
                }

                if (scheme == "ss")
                {
                    string method = "";
                    string ssPass = "";
                    if (password != null)
                    {
                        method = PercentDecode(username, false);
                        ssPass = PercentDecode(password, false);
                    }
                    else
                    {
                        try
                        {
                            string decoded = Encoding.UTF8.GetString(DecodeBase64Flexible(username, true));
                            int colon = decoded.IndexOf(':');
                            if (colon >= 0)
                            {
                                method = decoded.Substring(0, colon);
                                ssPass = decoded.Substring(colon + 1);
                            }
                        }
                        catch { }
                    }

                    Dictionary<string, object> srv = new Dictionary<string, object>();
                    srv["id"] = "txt_" + idx;
                    srv["name"] = !string.IsNullOrEmpty(name) ? name : (host + ":" + port);
                    srv["subscription"] = subName;
                    srv["sub_id"] = "";
                    srv["protocol"] = "shadowsocks";
                    srv["network"] = "tcp";
                    srv["security"] = "none";
                    srv["is_reality"] = false;
                    srv["address"] = host;
                    srv["port"] = port;
                    srv["method"] = !string.IsNullOrEmpty(method) ? method : "chacha20-ietf-poly1305";
                    srv["password"] = ssPass;
                    srv["auth"] = ssPass;
                    return srv;
                }
            }
            catch
            {
                return null;
            }

            return null;
        }

        public static bool HasOutputFiles(string outputDir, Dictionary<string, object> settings)
        {
            if (string.IsNullOrEmpty(outputDir) || !Directory.Exists(outputDir))
                return false;

            string jsonPath = Path.Combine(outputDir, JsonUtil.GetStr(settings, "json_filename", "happ_servers_export.json"));
            if (File.Exists(jsonPath) && new FileInfo(jsonPath).Length > 10)
                return true;

            string txtPath = Path.Combine(outputDir, JsonUtil.GetStr(settings, "txt_filename", "happ_servers.txt"));
            if (File.Exists(txtPath) && new FileInfo(txtPath).Length > 10)
                return true;

            try
            {
                string[] files = Directory.GetFiles(outputDir, "*.txt");
                for (int i = 0; i < files.Length; i++)
                {
                    string fn = Path.GetFileName(files[i]).ToLowerInvariant();
                    if (fn.StartsWith("happ_servers_", StringComparison.Ordinal) && new FileInfo(files[i]).Length > 10)
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static SessionDbLoadResult LoadJsonExportFile(string jsonPath)
        {
            try
            {
                string raw = File.ReadAllText(jsonPath, Encoding.UTF8);
                object parsed = JsonUtil.Parse(raw);
                IList rawServers = null;
                Dictionary<string, object> meta = new Dictionary<string, object>();

                if (parsed is IList)
                {
                    rawServers = (IList)parsed;
                }
                else if (parsed is Dictionary<string, object>)
                {
                    Dictionary<string, object> d = (Dictionary<string, object>)parsed;
                    rawServers = JsonUtil.GetList(d, "servers");
                    Dictionary<string, object> m = JsonUtil.GetDict(d, "metadata");
                    if (m != null) meta = m;
                }
                else
                {
                    return null;
                }

                if (rawServers == null || rawServers.Count == 0)
                    return null;

                List<Dictionary<string, object>> servers = new List<Dictionary<string, object>>();
                for (int i = 0; i < rawServers.Count; i++)
                {
                    Dictionary<string, object> s = rawServers[i] as Dictionary<string, object>;
                    if (s != null)
                        servers.Add(s);
                }
                if (servers.Count == 0)
                    return null;

                SessionDbLoadResult res = new SessionDbLoadResult();
                res.HasData = true;
                res.Source = "output_json";
                res.SavedAt = JsonUtil.GetStr(meta, "extracted_at", "");
                res.Servers = servers;
                res.SubsSummary = RebuildSubsSummary(servers, "Сохранённый экспорт");
                res.FilesLoaded.Add(Path.GetFileName(jsonPath));
                return res;
            }
            catch (Exception ex)
            {
                AppLogger.Warning("Storage", "Failed to import JSON file " + jsonPath + ": " + ex.Message);
                return null;
            }
        }

        private static SessionDbLoadResult LoadTxtExportFiles(List<KeyValuePair<string, string>> txtCandidates)
        {
            List<Dictionary<string, object>> servers = new List<Dictionary<string, object>>();
            HashSet<string> seenKeys = new HashSet<string>(StringComparer.Ordinal);
            List<string> loadedNames = new List<string>();

            for (int ci = 0; ci < txtCandidates.Count; ci++)
            {
                string fpath = txtCandidates[ci].Key;
                string subLbl = txtCandidates[ci].Value;
                int before = servers.Count;
                try
                {
                    string[] lines = File.ReadAllLines(fpath, Encoding.UTF8);
                    for (int li = 0; li < lines.Length; li++)
                    {
                        Dictionary<string, object> srv = ParseUriLine(lines[li], servers.Count, subLbl);
                        if (srv == null)
                            continue;
                        string dedupKey = string.Format(
                            CultureInfo.InvariantCulture,
                            "{0}|{1}|{2}|{3}|{4}",
                            JsonUtil.GetStr(srv, "protocol", ""),
                            JsonUtil.GetStr(srv, "address", ""),
                            JsonUtil.GetInt(srv, "port", 0),
                            JsonUtil.GetStr(srv, "name", ""),
                            JsonUtil.GetStr(srv, "subscription", ""));
                        if (seenKeys.Contains(dedupKey))
                            continue;
                        seenKeys.Add(dedupKey);
                        servers.Add(srv);
                    }
                    if (servers.Count > before)
                        loadedNames.Add(Path.GetFileName(fpath));
                }
                catch (Exception ex)
                {
                    AppLogger.Warning("Storage", "Failed to read TXT file " + fpath + ": " + ex.Message);
                }
            }

            if (servers.Count == 0)
                return null;

            SessionDbLoadResult res = new SessionDbLoadResult();
            res.HasData = true;
            res.Source = "output_txt";
            res.Servers = servers;
            res.SubsSummary = RebuildSubsSummary(servers, "Экспорт (TXT)");
            res.FilesLoaded = loadedNames;
            return res;
        }

        public static SessionDbLoadResult ImportFromOutput(string outputDir, Dictionary<string, object> settings, string filePath)
        {
            if (!string.IsNullOrEmpty(filePath))
            {
                if (!File.Exists(filePath))
                    throw CoreError.Attach(
                        new FileNotFoundException("Файл не найден: " + filePath, filePath),
                        "Файл не найден: " + filePath,
                        "File not found: " + filePath);
                if (filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    SessionDbLoadResult jRes = LoadJsonExportFile(filePath);
                    return jRes ?? new SessionDbLoadResult();
                }

                string baseName = Path.GetFileNameWithoutExtension(filePath);
                string subLbl;
                if (baseName.StartsWith("happ_servers_", StringComparison.OrdinalIgnoreCase))
                    subLbl = baseName.Substring("happ_servers_".Length).Replace('_', ' ').Trim();
                else
                    subLbl = baseName.Replace('_', ' ').Trim();
                if (string.IsNullOrEmpty(subLbl))
                    subLbl = "Импорт (TXT)";

                List<KeyValuePair<string, string>> singleList = new List<KeyValuePair<string, string>>();
                singleList.Add(new KeyValuePair<string, string>(filePath, subLbl));
                SessionDbLoadResult tRes = LoadTxtExportFiles(singleList);
                return tRes ?? new SessionDbLoadResult();
            }

            if (string.IsNullOrEmpty(outputDir) || !Directory.Exists(outputDir))
                return new SessionDbLoadResult();

            string jsonPath = Path.Combine(outputDir, JsonUtil.GetStr(settings, "json_filename", "happ_servers_export.json"));
            List<KeyValuePair<string, string>> txtCandidates = new List<KeyValuePair<string, string>>();

            List<string> namedFiles = new List<string>();
            try
            {
                string[] allFiles = Directory.GetFiles(outputDir);
                for (int i = 0; i < allFiles.Length; i++)
                {
                    string fn = Path.GetFileName(allFiles[i]);
                    if (fn.StartsWith("happ_servers_", StringComparison.OrdinalIgnoreCase) &&
                        fn.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                    {
                        namedFiles.Add(fn);
                    }
                }
            }
            catch { }
            namedFiles.Sort(StringComparer.Ordinal);

            for (int i = 0; i < namedFiles.Count; i++)
            {
                string fn = namedFiles[i];
                string subLbl = fn.Substring("happ_servers_".Length, fn.Length - "happ_servers_".Length - 4).Replace('_', ' ').Trim();
                if (string.IsNullOrEmpty(subLbl))
                    subLbl = "Экспорт (TXT)";
                txtCandidates.Add(new KeyValuePair<string, string>(Path.Combine(outputDir, fn), subLbl));
            }
            if (txtCandidates.Count == 0)
            {
                string mainTxt = Path.Combine(outputDir, JsonUtil.GetStr(settings, "txt_filename", "happ_servers.txt"));
                if (File.Exists(mainTxt))
                    txtCandidates.Add(new KeyValuePair<string, string>(mainTxt, "Экспорт (TXT)"));
            }

            bool jsonExists = File.Exists(jsonPath);
            if (jsonExists)
            {
                DateTime jsonMtime = File.GetLastWriteTimeUtc(jsonPath);
                DateTime newestTxtMtime = DateTime.MinValue;
                for (int i = 0; i < txtCandidates.Count; i++)
                {
                    DateTime t = File.GetLastWriteTimeUtc(txtCandidates[i].Key);
                    if (t > newestTxtMtime)
                        newestTxtMtime = t;
                }
                if (txtCandidates.Count == 0 || jsonMtime.AddSeconds(2.0) >= newestTxtMtime)
                {
                    SessionDbLoadResult res = LoadJsonExportFile(jsonPath);
                    if (res != null)
                    {
                        AppLogger.Info("Storage", "Imported server list from " + jsonPath + " (" + res.Servers.Count + " nodes)");
                        return res;
                    }
                }
            }

            if (txtCandidates.Count > 0)
            {
                SessionDbLoadResult res = LoadTxtExportFiles(txtCandidates);
                if (res != null)
                {
                    AppLogger.Info("Storage", "Imported server list from TXT in output/: " + res.Servers.Count + " nodes");
                    return res;
                }
            }

            if (jsonExists)
            {
                SessionDbLoadResult res = LoadJsonExportFile(jsonPath);
                if (res != null)
                    return res;
            }

            return new SessionDbLoadResult();
        }

        public static SessionDbLoadResult LoadSessionDb(string appDir, string outputDir, Dictionary<string, object> settings)
        {
            string dbPath = GetDbPath(appDir);

            // 1. Primary local DB: data/servers_db.json
            if (File.Exists(dbPath))
            {
                try
                {
                    string raw = File.ReadAllText(dbPath, Encoding.UTF8);
                    Dictionary<string, object> data = JsonUtil.ParseDict(raw);
                    if (JsonUtil.GetBool(data, "cleared", false))
                        return new SessionDbLoadResult();

                    IList rawServers = JsonUtil.GetList(data, "servers");
                    if (rawServers == null || rawServers.Count == 0)
                        return new SessionDbLoadResult();

                    List<Dictionary<string, object>> servers = new List<Dictionary<string, object>>();
                    for (int i = 0; i < rawServers.Count; i++)
                    {
                        Dictionary<string, object> s = rawServers[i] as Dictionary<string, object>;
                        if (s != null)
                            servers.Add(s);
                    }
                    if (servers.Count == 0)
                        return new SessionDbLoadResult();

                    Dictionary<string, Dictionary<string, object>> subsSummary = new Dictionary<string, Dictionary<string, object>>();
                    Dictionary<string, object> rawSubs = JsonUtil.GetDict(data, "subscriptions");
                    if (rawSubs != null && rawSubs.Count > 0)
                    {
                        foreach (KeyValuePair<string, object> kv in rawSubs)
                        {
                            Dictionary<string, object> info = kv.Value as Dictionary<string, object>;
                            if (info == null) continue;
                            List<Dictionary<string, object>> srvList = new List<Dictionary<string, object>>();
                            IList idxList = JsonUtil.GetList(info, "server_indices");
                            if (idxList != null)
                            {
                                for (int ii = 0; ii < idxList.Count; ii++)
                                {
                                    try
                                    {
                                        int idxVal = Convert.ToInt32(idxList[ii], CultureInfo.InvariantCulture);
                                        if (idxVal >= 0 && idxVal < servers.Count)
                                            srvList.Add(servers[idxVal]);
                                    }
                                    catch { }
                                }
                            }
                            if (srvList.Count > 0)
                            {
                                Dictionary<string, object> subEntry = new Dictionary<string, object>();
                                subEntry["id"] = JsonUtil.GetStr(info, "id", "");
                                subEntry["servers"] = srvList;
                                subEntry["in_memory"] = JsonUtil.GetBool(info, "in_memory", false);
                                subEntry["match_reason"] = JsonUtil.GetStr(info, "match_reason", "");
                                subEntry["match_score"] = JsonUtil.GetDouble(info, "match_score", 0.0);
                                subEntry["domain"] = JsonUtil.GetStr(info, "domain", "");
                                subsSummary[kv.Key] = subEntry;
                            }
                        }
                    }
                    if (subsSummary.Count == 0)
                        subsSummary = RebuildSubsSummary(servers, "Сохранённый экспорт");

                    Dictionary<int, Dictionary<string, object>> pingResults = new Dictionary<int, Dictionary<string, object>>();
                    Dictionary<string, object> rawPings = JsonUtil.GetDict(data, "ping_results");
                    if (rawPings != null)
                    {
                        foreach (KeyValuePair<string, object> kv in rawPings)
                        {
                            int idx;
                            if (int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out idx) &&
                                idx >= 0 && idx < servers.Count)
                            {
                                Dictionary<string, object> pv = kv.Value as Dictionary<string, object>;
                                if (pv != null)
                                    pingResults[idx] = pv;
                            }
                        }
                    }

                    AppLogger.Info("Storage", string.Format(CultureInfo.InvariantCulture, "Loaded server database from {0} ({1} nodes, {2} subs)", dbPath, servers.Count, subsSummary.Count));
                    SessionDbLoadResult res = new SessionDbLoadResult();
                    res.HasData = true;
                    res.Source = "db";
                    res.SavedAt = JsonUtil.GetStr(data, "saved_at", "");
                    res.ElapsedSec = JsonUtil.GetDouble(data, "elapsed_sec", 0.0);
                    res.RegionsScanned = JsonUtil.GetInt(data, "regions_scanned", 0);
                    res.ScannedAt = JsonUtil.GetStr(data, "scanned_at", "");
                    res.Servers = servers;
                    res.SubsSummary = subsSummary;
                    res.PingResults = pingResults;
                    return res;
                }
                catch (Exception ex)
                {
                    AppLogger.Warning("Storage", "Failed to read server database " + dbPath + ": " + ex.Message);
                    return new SessionDbLoadResult();
                }
            }

            // 2. Fallback: import from output/
            return ImportFromOutput(outputDir, settings, null);
        }
    }
}
