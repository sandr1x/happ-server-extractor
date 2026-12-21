using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HappServerExtractorCore
{
    public class ExportResult
    {
        public List<string> Links = new List<string>();
        public Dictionary<string, int> Stats = new Dictionary<string, int>();
        public Dictionary<string, string> SavedFiles = new Dictionary<string, string>();
    }

    public static class Exporter
    {
        private static readonly HashSet<string> AllSubTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "all", "все", "все подписки", "все подписки (all)"
        };

        private static readonly Regex SafeSubFileRe = new Regex(@"[\\/*?:""<>| ]+", RegexOptions.Compiled);

        private static string FormatHost(string addr)
        {
            string a = (addr ?? "").Trim();
            if (a.IndexOf(':') >= 0 && !(a.StartsWith("[", StringComparison.Ordinal) && a.EndsWith("]", StringComparison.Ordinal)))
                return "[" + a + "]";
            return a;
        }

        private static bool IsUnreserved(byte b)
        {
            return (b >= 'A' && b <= 'Z') ||
                   (b >= 'a' && b <= 'z') ||
                   (b >= '0' && b <= '9') ||
                   b == '-' || b == '_' || b == '.' || b == '~';
        }

        public static string PercentEncode(string value, bool spaceAsPlus)
        {
            if (string.IsNullOrEmpty(value))
                return "";
            byte[] utf8 = Encoding.UTF8.GetBytes(value);
            StringBuilder sb = new StringBuilder(utf8.Length * 2);
            for (int i = 0; i < utf8.Length; i++)
            {
                byte b = utf8[i];
                if (IsUnreserved(b))
                {
                    sb.Append((char)b);
                }
                else if (spaceAsPlus && b == ' ')
                {
                    sb.Append('+');
                }
                else
                {
                    sb.Append('%');
                    sb.Append(b.ToString("X2", CultureInfo.InvariantCulture));
                }
            }
            return sb.ToString();
        }

        private static string EncodeQueryParams(List<KeyValuePair<string, string>> parameters)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < parameters.Count; i++)
            {
                if (i > 0)
                    sb.Append('&');
                sb.Append(PercentEncode(parameters[i].Key, true));
                sb.Append('=');
                sb.Append(PercentEncode(parameters[i].Value ?? "", true));
            }
            return sb.ToString();
        }

        private static void AddParam(List<KeyValuePair<string, string>> list, string k, string v)
        {
            list.Add(new KeyValuePair<string, string>(k, v ?? ""));
        }

        public static string BuildVlessUri(Dictionary<string, object> s)
        {
            string uuidVal = PercentEncode(JsonUtil.GetStr(s, "uuid", ""), false);
            string host = FormatHost(JsonUtil.GetStr(s, "address", ""));
            int port = JsonUtil.GetInt(s, "port", 443);
            string net = (JsonUtil.GetStr(s, "network", "tcp") ?? "tcp").ToLowerInvariant();
            string security = (JsonUtil.GetStr(s, "security", "none") ?? "none").ToLowerInvariant();
            bool isReality = JsonUtil.GetBool(s, "is_reality", false);
            string name = JsonUtil.GetStr(s, "name", "VLESS Server");
            string tag = PercentEncode(name, false);

            List<KeyValuePair<string, string>> p = new List<KeyValuePair<string, string>>();
            string enc = JsonUtil.GetStr(s, "encryption", "");
            AddParam(p, "encryption", string.IsNullOrEmpty(enc) ? "none" : enc);

            if (isReality)
            {
                AddParam(p, "security", "reality");
                string sni = JsonUtil.GetStr(s, "sni", "");
                if (!string.IsNullOrEmpty(sni)) AddParam(p, "sni", sni);
                string fp = JsonUtil.GetStr(s, "fingerprint", "");
                if (!string.IsNullOrEmpty(fp)) AddParam(p, "fp", fp);
                string pbk = JsonUtil.GetStr(s, "publicKey", "");
                if (!string.IsNullOrEmpty(pbk)) AddParam(p, "pbk", pbk);
                AddParam(p, "sid", JsonUtil.GetStr(s, "shortId", "") ?? "");
                string spx = JsonUtil.GetStr(s, "spiderX", "");
                if (!string.IsNullOrEmpty(spx)) AddParam(p, "spx", spx);
            }
            else if (security == "tls")
            {
                AddParam(p, "security", "tls");
                string sni = JsonUtil.GetStr(s, "sni", "");
                if (!string.IsNullOrEmpty(sni)) AddParam(p, "sni", sni);
                string fp = JsonUtil.GetStr(s, "fingerprint", "");
                if (!string.IsNullOrEmpty(fp)) AddParam(p, "fp", fp);
                IList alpnList = JsonUtil.GetList(s, "alpn");
                if (alpnList != null && alpnList.Count > 0)
                {
                    List<string> parts = new List<string>();
                    for (int i = 0; i < alpnList.Count; i++)
                    {
                        if (alpnList[i] != null)
                            parts.Add(alpnList[i].ToString());
                    }
                    if (parts.Count > 0)
                        AddParam(p, "alpn", string.Join(",", parts.ToArray()));
                }
                if (JsonUtil.GetBool(s, "allow_insecure", false))
                    AddParam(p, "allowInsecure", "1");
            }
            else
            {
                AddParam(p, "security", "none");
            }

            AddParam(p, "type", net);

            if (net == "tcp")
            {
                string flow = (JsonUtil.GetStr(s, "flow", "") ?? "").Trim();
                if (!string.IsNullOrEmpty(flow))
                    AddParam(p, "flow", flow);
                else if (isReality)
                    AddParam(p, "flow", "xtls-rprx-vision");
            }
            else if (net == "grpc")
            {
                string svc = JsonUtil.GetStr(s, "serviceName", "");
                if (!string.IsNullOrEmpty(svc)) AddParam(p, "serviceName", svc);
                if (JsonUtil.GetBool(s, "grpc_multi_mode", false)) AddParam(p, "mode", "multi");
            }
            else if (net == "xhttp")
            {
                string xp = JsonUtil.GetStr(s, "xhttp_path", "");
                if (!string.IsNullOrEmpty(xp)) AddParam(p, "path", xp);
                string xm = JsonUtil.GetStr(s, "xhttp_mode", "");
                if (!string.IsNullOrEmpty(xm) && xm != "auto") AddParam(p, "mode", xm);
                string xh = JsonUtil.GetStr(s, "xhttp_host", "");
                if (!string.IsNullOrEmpty(xh)) AddParam(p, "host", xh);
            }
            else if (net == "ws")
            {
                string wp = JsonUtil.GetStr(s, "ws_path", "");
                if (!string.IsNullOrEmpty(wp)) AddParam(p, "path", wp);
                string wh = JsonUtil.GetStr(s, "ws_host", "");
                if (!string.IsNullOrEmpty(wh)) AddParam(p, "host", wh);
            }

            string qs = EncodeQueryParams(p);
            return string.Format(CultureInfo.InvariantCulture, "vless://{0}@{1}:{2}?{3}#{4}", uuidVal, host, port, qs, tag);
        }

        public static string BuildHysteriaUri(Dictionary<string, object> s)
        {
            string rawAuth = JsonUtil.GetStr(s, "auth", "");
            if (string.IsNullOrEmpty(rawAuth)) rawAuth = JsonUtil.GetStr(s, "password", "");
            if (string.IsNullOrEmpty(rawAuth)) rawAuth = JsonUtil.GetStr(s, "uuid", "");
            string auth = PercentEncode(rawAuth, false);
            string addr = JsonUtil.GetStr(s, "address", "");
            string host = FormatHost(addr);
            int port = JsonUtil.GetInt(s, "port", 443);
            string sni = JsonUtil.GetStr(s, "sni", "");
            if (string.IsNullOrEmpty(sni)) sni = addr;
            string insecure = JsonUtil.GetBool(s, "allow_insecure", false) ? "1" : "0";
            string tag = PercentEncode(JsonUtil.GetStr(s, "name", "Hysteria Server"), false);

            List<KeyValuePair<string, string>> p = new List<KeyValuePair<string, string>>();
            AddParam(p, "sni", sni);
            AddParam(p, "insecure", insecure);
            string obfs = JsonUtil.GetStr(s, "obfs", "");
            if (!string.IsNullOrEmpty(obfs))
            {
                AddParam(p, "obfs", obfs);
                string obfsPass = JsonUtil.GetStr(s, "obfs_password", "");
                if (!string.IsNullOrEmpty(obfsPass))
                    AddParam(p, "obfs-password", obfsPass);
            }

            string qs = EncodeQueryParams(p);
            return string.Format(CultureInfo.InvariantCulture, "hysteria2://{0}@{1}:{2}/?{3}#{4}", auth, host, port, qs, tag);
        }

        public static string BuildTrojanUri(Dictionary<string, object> s)
        {
            string rawPw = JsonUtil.GetStr(s, "password", "");
            if (string.IsNullOrEmpty(rawPw)) rawPw = JsonUtil.GetStr(s, "auth", "");
            if (string.IsNullOrEmpty(rawPw)) rawPw = JsonUtil.GetStr(s, "uuid", "");
            string password = PercentEncode(rawPw, false);
            string addr = JsonUtil.GetStr(s, "address", "");
            string host = FormatHost(addr);
            int port = JsonUtil.GetInt(s, "port", 443);
            string net = (JsonUtil.GetStr(s, "network", "tcp") ?? "tcp").ToLowerInvariant();
            string tag = PercentEncode(JsonUtil.GetStr(s, "name", "Trojan Server"), false);

            string secRaw = (JsonUtil.GetStr(s, "security", "tls") ?? "tls").ToLowerInvariant();
            List<KeyValuePair<string, string>> p = new List<KeyValuePair<string, string>>();
            AddParam(p, "security", secRaw != "none" ? "tls" : "none");
            AddParam(p, "type", net);

            string sni = JsonUtil.GetStr(s, "sni", "");
            if (!string.IsNullOrEmpty(sni)) AddParam(p, "sni", sni);
            string fp = JsonUtil.GetStr(s, "fingerprint", "");
            if (!string.IsNullOrEmpty(fp)) AddParam(p, "fp", fp);
            if (JsonUtil.GetBool(s, "allow_insecure", false)) AddParam(p, "allowInsecure", "1");

            if (net == "grpc")
            {
                string svc = JsonUtil.GetStr(s, "serviceName", "");
                if (!string.IsNullOrEmpty(svc)) AddParam(p, "serviceName", svc);
            }
            else if (net == "ws")
            {
                string wp = JsonUtil.GetStr(s, "ws_path", "");
                if (!string.IsNullOrEmpty(wp)) AddParam(p, "path", wp);
                string wh = JsonUtil.GetStr(s, "ws_host", "");
                if (!string.IsNullOrEmpty(wh)) AddParam(p, "host", wh);
            }

            string qs = EncodeQueryParams(p);
            return string.Format(CultureInfo.InvariantCulture, "trojan://{0}@{1}:{2}?{3}#{4}", password, host, port, qs, tag);
        }

        public static string BuildVmessUri(Dictionary<string, object> s)
        {
            string net = (JsonUtil.GetStr(s, "network", "tcp") ?? "tcp").ToLowerInvariant();
            string sec = (JsonUtil.GetStr(s, "security", "none") ?? "none").ToLowerInvariant();

            string hostVal = JsonUtil.GetStr(s, "ws_host", "");
            if (string.IsNullOrEmpty(hostVal)) hostVal = JsonUtil.GetStr(s, "xhttp_host", "");

            string pathVal = JsonUtil.GetStr(s, "ws_path", "");
            if (string.IsNullOrEmpty(pathVal)) pathVal = JsonUtil.GetStr(s, "xhttp_path", "");
            if (string.IsNullOrEmpty(pathVal)) pathVal = JsonUtil.GetStr(s, "serviceName", "");

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["v"] = "2";
            payload["ps"] = JsonUtil.GetStr(s, "name", "VMess Server");
            payload["add"] = JsonUtil.GetStr(s, "address", "");
            payload["port"] = JsonUtil.GetInt(s, "port", 443).ToString(CultureInfo.InvariantCulture);
            payload["id"] = JsonUtil.GetStr(s, "uuid", "");
            payload["aid"] = "0";
            payload["scy"] = "auto";
            payload["net"] = net;
            payload["type"] = "none";
            payload["host"] = hostVal ?? "";
            payload["path"] = pathVal ?? "";
            payload["tls"] = (sec == "tls") ? "tls" : "";
            payload["sni"] = (sec == "tls") ? (JsonUtil.GetStr(s, "sni", "") ?? "") : "";
            payload["fp"] = (sec == "tls") ? (JsonUtil.GetStr(s, "fingerprint", "") ?? "") : "";

            string json = JsonUtil.Stringify(payload, false);
            string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
            return "vmess://" + encoded;
        }

        public static string BuildShadowsocksUri(Dictionary<string, object> s)
        {
            string method = JsonUtil.GetStr(s, "method", "");
            if (string.IsNullOrEmpty(method)) method = "chacha20-ietf-poly1305";
            string password = JsonUtil.GetStr(s, "password", "");
            if (string.IsNullOrEmpty(password)) password = JsonUtil.GetStr(s, "auth", "");

            string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(method + ":" + password));
            string userinfo = b64.Replace('+', '-').Replace('/', '_').TrimEnd('=');
            string host = FormatHost(JsonUtil.GetStr(s, "address", ""));
            int port = JsonUtil.GetInt(s, "port", 443);
            string tag = PercentEncode(JsonUtil.GetStr(s, "name", "Shadowsocks Server"), false);
            return string.Format(CultureInfo.InvariantCulture, "ss://{0}@{1}:{2}#{3}", userinfo, host, port, tag);
        }

        public static string BuildServerUri(Dictionary<string, object> s, out string statKey)
        {
            string proto = (JsonUtil.GetStr(s, "protocol", "") ?? "").ToLowerInvariant();
            string net = (JsonUtil.GetStr(s, "network", "") ?? "").ToLowerInvariant();

            if (proto == "hysteria" || proto == "hysteria2")
            {
                statKey = "Hysteria 2";
                return BuildHysteriaUri(s);
            }
            if (proto == "vless")
            {
                statKey = JsonUtil.GetBool(s, "is_reality", false)
                    ? ("VLESS Reality " + net.ToUpperInvariant())
                    : ("VLESS " + net.ToUpperInvariant());
                return BuildVlessUri(s);
            }
            if (proto == "trojan")
            {
                statKey = "Trojan " + net.ToUpperInvariant();
                return BuildTrojanUri(s);
            }
            if (proto == "vmess")
            {
                statKey = "VMess " + net.ToUpperInvariant();
                return BuildVmessUri(s);
            }
            if (proto == "shadowsocks")
            {
                statKey = "Shadowsocks";
                return BuildShadowsocksUri(s);
            }

            AppLogger.Warning("Exporter", "Пропущен неподдерживаемый протокол: " + proto + " (" + JsonUtil.GetStr(s, "name", "") + ")");
            statKey = "Неизвестный (" + proto + ")";
            return null;
        }

        private static string CsvEscape(string field)
        {
            string s = field ?? "";
            if (s.IndexOfAny(new char[] { ',', '"', '\r', '\n' }) >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        public static ExportResult ExportServers(
            List<Dictionary<string, object>> servers,
            string outputDir,
            Dictionary<string, object> settings,
            string subName,
            bool isFull)
        {
            if (!Directory.Exists(outputDir))
                Directory.CreateDirectory(outputDir);

            ExportResult res = new ExportResult();
            for (int i = 0; i < servers.Count; i++)
            {
                string statKey;
                string link = BuildServerUri(servers[i], out statKey);
                if (!string.IsNullOrEmpty(link))
                {
                    res.Links.Add(link);
                    int prev;
                    res.Stats.TryGetValue(statKey, out prev);
                    res.Stats[statKey] = prev + 1;
                }
            }

            string content = res.Links.Count > 0 ? (string.Join("\n", res.Links.ToArray()) + "\n") : "";
            bool isAll = string.IsNullOrEmpty(subName) || AllSubTokens.Contains(subName.Trim());
            UTF8Encoding utf8NoBom = new UTF8Encoding(false);

            // 1. TXT for V2RayN
            if (JsonUtil.GetBool(settings, "export_txt", true))
            {
                string txtFilename = JsonUtil.GetStr(settings, "txt_filename", "happ_servers.txt");
                string txtPath = Path.Combine(outputDir, txtFilename);
                File.WriteAllText(txtPath, content, utf8NoBom);
                res.SavedFiles["txt"] = txtPath;
                AppLogger.Info("Exporter", "Сохранен файл для V2RayN: " + txtPath + " (" + res.Links.Count + " строк)");

                if (!isAll)
                {
                    string safeSub = SafeSubFileRe.Replace(subName.Trim(), "_").Trim('_');
                    if (!string.IsNullOrEmpty(safeSub))
                    {
                        string subTxtPath = Path.Combine(outputDir, "happ_servers_" + safeSub + ".txt");
                        File.WriteAllText(subTxtPath, content, utf8NoBom);
                        res.SavedFiles["sub_txt"] = subTxtPath;
                        AppLogger.Info("Exporter", "Сохранен именной файл подписки: " + subTxtPath);
                    }
                }
            }

            if (!isFull)
                return res;

            // 2. JSON dump
            if (JsonUtil.GetBool(settings, "export_json", true))
            {
                string jsonFilename = JsonUtil.GetStr(settings, "json_filename", "happ_servers_export.json");
                string jsonPath = Path.Combine(outputDir, jsonFilename);

                Dictionary<string, object> statsObj = new Dictionary<string, object>();
                foreach (KeyValuePair<string, int> kv in res.Stats)
                    statsObj[kv.Key] = kv.Value;

                Dictionary<string, object> meta = new Dictionary<string, object>();
                meta["extracted_at"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.ffffff", CultureInfo.InvariantCulture);
                meta["total_servers"] = servers.Count;
                meta["selected_subscription"] = isAll ? "Все подписки (All)" : subName;
                meta["extractor"] = "Happ Universal Server Extractor v" + AppInfo.Version;
                meta["stats"] = statsObj;

                Dictionary<string, object> exportPayload = new Dictionary<string, object>();
                exportPayload["metadata"] = meta;
                exportPayload["servers"] = servers;

                File.WriteAllText(jsonPath, JsonUtil.Stringify(exportPayload, true), utf8NoBom);
                res.SavedFiles["json"] = jsonPath;
                AppLogger.Info("Exporter", "Сохранен дамп конфигураций JSON: " + jsonPath);
            }

            // 3. CSV summary (UTF-8-SIG with BOM for Excel compatibility)
            if (JsonUtil.GetBool(settings, "export_csv", true))
            {
                string csvFilename = JsonUtil.GetStr(settings, "csv_filename", "happ_servers_summary.csv");
                string csvPath = Path.Combine(outputDir, csvFilename);
                StringBuilder csv = new StringBuilder();
                csv.AppendLine("Subscription,Name,Protocol,Address,Port,Transport,Security,Reality,SNI,Flow,Fingerprint,ShortID,PublicKey,UUID,ID");
                for (int i = 0; i < servers.Count; i++)
                {
                    Dictionary<string, object> s = servers[i];
                    string cred = JsonUtil.GetStr(s, "uuid", "");
                    if (string.IsNullOrEmpty(cred)) cred = JsonUtil.GetStr(s, "auth", "");
                    if (string.IsNullOrEmpty(cred)) cred = JsonUtil.GetStr(s, "password", "");

                    string[] row = new string[]
                    {
                        JsonUtil.GetStr(s, "subscription", ""),
                        JsonUtil.GetStr(s, "name", ""),
                        JsonUtil.GetStr(s, "protocol", ""),
                        JsonUtil.GetStr(s, "address", ""),
                        JsonUtil.GetStr(s, "port", ""),
                        JsonUtil.GetStr(s, "network", ""),
                        JsonUtil.GetStr(s, "security", ""),
                        JsonUtil.GetBool(s, "is_reality", false) ? "true" : "false",
                        JsonUtil.GetStr(s, "sni", ""),
                        JsonUtil.GetStr(s, "flow", ""),
                        JsonUtil.GetStr(s, "fingerprint", ""),
                        JsonUtil.GetStr(s, "shortId", ""),
                        JsonUtil.GetStr(s, "publicKey", ""),
                        cred,
                        JsonUtil.GetStr(s, "id", "")
                    };
                    for (int c = 0; c < row.Length; c++)
                    {
                        if (c > 0) csv.Append(',');
                        csv.Append(CsvEscape(row[c]));
                    }
                    csv.Append("\r\n");
                }
                File.WriteAllText(csvPath, csv.ToString(), new UTF8Encoding(true));
                res.SavedFiles["csv"] = csvPath;
                AppLogger.Info("Exporter", "Сохранена сводная таблица CSV: " + csvPath);
            }

            return res;
        }
    }
}
