using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace HappServerExtractorCore
{
    public static class Normalizer
    {
        private static readonly HashSet<string> AllowedProtocols = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "vless", "vmess", "trojan", "shadowsocks", "hysteria2", "hysteria"
        };

        private static readonly HashSet<string> LoopbackHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "127.0.0.1", "localhost", "::1", "0.0.0.0"
        };

        private static Dictionary<string, object> FirstDict(object value)
        {
            IList list = value as IList;
            if (list != null && list.Count > 0)
            {
                Dictionary<string, object> d = list[0] as Dictionary<string, object>;
                if (d != null)
                    return d;
            }
            return new Dictionary<string, object>();
        }

        private static string ExtractHostHeader(object headersObj)
        {
            Dictionary<string, object> headers = headersObj as Dictionary<string, object>;
            if (headers == null)
                return "";
            foreach (KeyValuePair<string, object> kv in headers)
            {
                if (string.Equals(kv.Key, "host", StringComparison.OrdinalIgnoreCase))
                {
                    IList list = kv.Value as IList;
                    if (list != null)
                        return list.Count > 0 && list[0] != null ? list[0].ToString().Trim() : "";
                    return kv.Value != null ? kv.Value.ToString().Trim() : "";
                }
            }
            return "";
        }

        private static int ParsePort(object rawPort)
        {
            if (rawPort == null)
                return 0;
            try
            {
                int p = Convert.ToInt32(rawPort, CultureInfo.InvariantCulture);
                return (p >= 1 && p <= 65535) ? p : 0;
            }
            catch
            {
                return 0;
            }
        }

        private static string FirstNonEmpty(params string[] vals)
        {
            for (int i = 0; i < vals.Length; i++)
            {
                if (!string.IsNullOrEmpty(vals[i]))
                    return vals[i];
            }
            return "";
        }

        public static List<Dictionary<string, object>> NormalizeAndDeduplicate(List<Dictionary<string, object>> rawConfigs)
        {
            Dictionary<string, Dictionary<string, object>> allServers = new Dictionary<string, Dictionary<string, object>>();
            List<string> orderedKeys = new List<string>();
            Dictionary<string, int> configSizes = new Dictionary<string, int>();

            if (rawConfigs == null)
                return new List<Dictionary<string, object>>();

            for (int ci = 0; ci < rawConfigs.Count; ci++)
            {
                Dictionary<string, object> cfg = rawConfigs[ci];
                if (cfg == null)
                    continue;

                IList obs = JsonUtil.GetList(cfg, "outbounds");
                if (obs == null)
                    continue;

                Dictionary<string, object> chosen = null;
                Dictionary<string, object> firstProxy = null;
                for (int oi = 0; oi < obs.Count; oi++)
                {
                    Dictionary<string, object> o = obs[oi] as Dictionary<string, object>;
                    if (o == null)
                        continue;
                    string protoCheck = (JsonUtil.GetStr(o, "protocol", "") ?? "").ToLowerInvariant();
                    if (!AllowedProtocols.Contains(protoCheck))
                        continue;
                    if (firstProxy == null)
                        firstProxy = o;
                    if (string.Equals(JsonUtil.GetStr(o, "tag", ""), "proxy", StringComparison.Ordinal))
                    {
                        chosen = o;
                        break;
                    }
                }
                if (chosen == null)
                    chosen = firstProxy;
                if (chosen == null)
                    continue;

                Dictionary<string, object> p = chosen;
                string protocol = (JsonUtil.GetStr(p, "protocol", "") ?? "").ToLowerInvariant();
                Dictionary<string, object> settings = JsonUtil.GetDict(p, "settings") ?? new Dictionary<string, object>();

                Dictionary<string, object> vnext = FirstDict(settings.ContainsKey("vnext") ? settings["vnext"] : null);
                Dictionary<string, object> srv = FirstDict(settings.ContainsKey("servers") ? settings["servers"] : null);
                Dictionary<string, object> user = FirstDict(vnext.ContainsKey("users") ? vnext["users"] : null);

                string address = FirstNonEmpty(
                    JsonUtil.GetStr(vnext, "address", ""),
                    JsonUtil.GetStr(srv, "address", ""),
                    JsonUtil.GetStr(settings, "address", "")).Trim();

                object rawPortObj = null;
                if (vnext.ContainsKey("port") && vnext["port"] != null) rawPortObj = vnext["port"];
                else if (srv.ContainsKey("port") && srv["port"] != null) rawPortObj = srv["port"];
                else if (settings.ContainsKey("port") && settings["port"] != null) rawPortObj = settings["port"];
                int port = ParsePort(rawPortObj);

                if (string.IsNullOrEmpty(address) || LoopbackHosts.Contains(address) || port == 0)
                    continue;

                string uuidVal = (JsonUtil.GetStr(user, "id", "") ?? "").Trim();
                string encryption = FirstNonEmpty(JsonUtil.GetStr(user, "encryption", ""), "none").Trim();
                string password = FirstNonEmpty(JsonUtil.GetStr(srv, "password", ""), JsonUtil.GetStr(settings, "password", "")).Trim();
                string method = FirstNonEmpty(JsonUtil.GetStr(srv, "method", ""), JsonUtil.GetStr(settings, "method", "")).Trim();
                string rawFlow = (JsonUtil.GetStr(user, "flow", "") ?? "").Trim();

                // StreamSettings
                Dictionary<string, object> stream = JsonUtil.GetDict(p, "streamSettings") ?? new Dictionary<string, object>();
                string defaultNet = (protocol == "hysteria" || protocol == "hysteria2") ? "udp" : "tcp";
                string network = FirstNonEmpty(JsonUtil.GetStr(stream, "network", ""), defaultNet).ToLowerInvariant();
                string security = FirstNonEmpty(JsonUtil.GetStr(stream, "security", ""), "none").ToLowerInvariant();

                // Disallow xtls-rprx-vision on non-TCP transports (gRPC, xHTTP, WS)
                string flow = (network == "tcp") ? rawFlow : "";

                // Reality & TLS
                Dictionary<string, object> reality = JsonUtil.GetDict(stream, "realitySettings") ?? new Dictionary<string, object>();
                Dictionary<string, object> tls = JsonUtil.GetDict(stream, "tlsSettings") ?? new Dictionary<string, object>();
                bool isReality = (security == "reality") || (reality.Count > 0);
                if (isReality && security == "none")
                    security = "reality";

                string pubkey = (JsonUtil.GetStr(reality, "publicKey", "") ?? "").Trim();
                string shortid = (JsonUtil.GetStr(reality, "shortId", "") ?? "").Trim();
                string spiderX = (JsonUtil.GetStr(reality, "spiderX", "") ?? "").Trim();
                string fingerprint = FirstNonEmpty(
                    JsonUtil.GetStr(reality, "fingerprint", ""),
                    JsonUtil.GetStr(tls, "fingerprint", ""),
                    "chrome").Trim();
                bool allowInsecure = JsonUtil.GetBool(tls, "allowInsecure", false);

                List<object> alpn = new List<object>();
                IList alpnRaw = JsonUtil.GetList(tls, "alpn");
                if (alpnRaw != null)
                {
                    for (int ai = 0; ai < alpnRaw.Count; ai++)
                    {
                        if (alpnRaw[ai] != null)
                        {
                            string aStr = alpnRaw[ai].ToString().Trim();
                            if (!string.IsNullOrEmpty(aStr))
                                alpn.Add(aStr);
                        }
                    }
                }

                string sni = FirstNonEmpty(
                    JsonUtil.GetStr(reality, "serverName", ""),
                    JsonUtil.GetStr(tls, "serverName", ""),
                    address).Trim();

                // gRPC
                Dictionary<string, object> grpcSettings = JsonUtil.GetDict(stream, "grpcSettings") ?? new Dictionary<string, object>();
                string serviceName = (JsonUtil.GetStr(grpcSettings, "serviceName", "") ?? "").Trim();
                bool grpcMultiMode = JsonUtil.GetBool(grpcSettings, "multiMode", false);

                // xHTTP / SplitHTTP
                Dictionary<string, object> xhttpSettings = JsonUtil.GetDict(stream, "xhttpSettings") ?? new Dictionary<string, object>();
                string xhttpPath = (JsonUtil.GetStr(xhttpSettings, "path", "") ?? "").Trim();
                string xhttpMode = FirstNonEmpty(JsonUtil.GetStr(xhttpSettings, "mode", ""), "auto").Trim();
                string xhttpHost = (JsonUtil.GetStr(xhttpSettings, "host", "") ?? "").Trim();

                // WebSocket
                Dictionary<string, object> wsSettings = JsonUtil.GetDict(stream, "wsSettings") ?? new Dictionary<string, object>();
                string wsPath = (JsonUtil.GetStr(wsSettings, "path", "") ?? "").Trim();
                string wsHost = FirstNonEmpty(
                    JsonUtil.GetStr(wsSettings, "host", ""),
                    ExtractHostHeader(wsSettings.ContainsKey("headers") ? wsSettings["headers"] : null)).Trim();

                // Hysteria / Hysteria 2
                Dictionary<string, object> hy1 = JsonUtil.GetDict(stream, "hysteriaSettings") ?? new Dictionary<string, object>();
                Dictionary<string, object> hy2 = JsonUtil.GetDict(stream, "hysteria2Settings") ?? new Dictionary<string, object>();
                string auth = FirstNonEmpty(
                    JsonUtil.GetStr(hy1, "auth", ""),
                    JsonUtil.GetStr(hy2, "password", ""),
                    JsonUtil.GetStr(settings, "auth", ""),
                    password,
                    uuidVal).Trim();

                Dictionary<string, object> obfsObj = JsonUtil.GetDict(hy2, "obfs") ?? new Dictionary<string, object>();
                string obfs = FirstNonEmpty(JsonUtil.GetStr(obfsObj, "type", ""), JsonUtil.GetStr(hy1, "obfs", "")).Trim();
                string obfsPassword = (JsonUtil.GetStr(obfsObj, "password", "") ?? "").Trim();

                string remark = FirstNonEmpty(JsonUtil.GetStr(cfg, "remarks", ""), address + ":" + port).Trim();

                string cred = FirstNonEmpty(uuidVal, auth, password).ToLowerInvariant();
                string credPrefix = (cred.Length >= 8) ? cred.Substring(0, 8) : (!string.IsNullOrEmpty(cred) ? cred : "nocred");

                string key = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}|{1}|{2}|{3}|{4}|{5}",
                    protocol, remark, address, port, network, credPrefix);

                Dictionary<string, object> serverEntry = new Dictionary<string, object>();
                serverEntry["id"] = key;
                serverEntry["name"] = remark;
                serverEntry["protocol"] = protocol;
                serverEntry["address"] = address;
                serverEntry["port"] = port;
                serverEntry["uuid"] = uuidVal;
                serverEntry["flow"] = flow;
                serverEntry["network"] = network;
                serverEntry["security"] = security;
                serverEntry["is_reality"] = isReality;
                serverEntry["sni"] = sni;
                serverEntry["publicKey"] = pubkey;
                serverEntry["shortId"] = shortid;
                serverEntry["fingerprint"] = fingerprint;
                serverEntry["serviceName"] = serviceName;
                serverEntry["grpc_multi_mode"] = grpcMultiMode;
                serverEntry["xhttp_path"] = xhttpPath;
                serverEntry["xhttp_mode"] = xhttpMode;
                serverEntry["xhttp_host"] = xhttpHost;
                serverEntry["ws_path"] = wsPath;
                serverEntry["ws_host"] = wsHost;
                serverEntry["allow_insecure"] = allowInsecure;
                serverEntry["alpn"] = alpn;
                serverEntry["spiderX"] = spiderX;
                serverEntry["auth"] = auth;
                serverEntry["password"] = !string.IsNullOrEmpty(password) ? password : auth;
                serverEntry["method"] = method;
                serverEntry["encryption"] = encryption;
                serverEntry["obfs"] = obfs;
                serverEntry["obfs_password"] = obfsPassword;
                serverEntry["streamSettings"] = stream;
                serverEntry["settings"] = settings;
                serverEntry["outbound"] = p;
                serverEntry["full_config"] = cfg;

                int cfgSize = JsonUtil.Stringify(cfg, false).Length;
                if (!allServers.ContainsKey(key))
                {
                    orderedKeys.Add(key);
                    allServers[key] = serverEntry;
                    configSizes[key] = cfgSize;
                }
                else if (cfgSize > configSizes[key])
                {
                    allServers[key] = serverEntry;
                    configSizes[key] = cfgSize;
                }
            }

            List<Dictionary<string, object>> result = new List<Dictionary<string, object>>(orderedKeys.Count);
            for (int i = 0; i < orderedKeys.Count; i++)
                result.Add(allServers[orderedKeys[i]]);

            AppLogger.Info("Normalizer", "Нормализовано уникальных серверов: " + result.Count);
            return result;
        }
    }
}
