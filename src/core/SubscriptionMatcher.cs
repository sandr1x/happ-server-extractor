using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace HappServerExtractorCore
{
    public static class SubscriptionMatcher
    {
        private static readonly Regex ReTimestamp = new Regex(@"^\[(\d{2}\.\d{2}\.\d{4}\s+\d{2}:\d{2}:\d{2})\]", RegexOptions.Compiled);
        private static readonly Regex ReStartUrl = new Regex(@"Subscription #(-?\d+)\s+starting update from:\s+(\S+)", RegexOptions.Compiled);
        private static readonly Regex ReStartNoUrl = new Regex(@"Subscription #(-?\d+)\s+starting update\s*$", RegexOptions.Compiled);
        private static readonly Regex ReFetch = new Regex(@"\[UPDATE\]\[INFO\]\s+(.*?)\s+fetching subscription from\s+(\S+)", RegexOptions.Compiled);
        private static readonly Regex ReResult = new Regex(@"Subscription #(-?\d+)\s+(?:added|updated) successfully:\s+(\d+)\s+server", RegexOptions.Compiled);
        private static readonly Regex ReHttpPrefix = new Regex(@"^https?://", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ReChunkSplit = new Regex(@"[\s|,;@:/\\]+", RegexOptions.Compiled);
        private static readonly Regex ReTokenClean = new Regex(@"[^a-z0-9а-яё]+", RegexOptions.Compiled);

        private static readonly HashSet<string> StopTokens = new HashSet<string>(StringComparer.Ordinal)
        {
            "vpn", "proxy", "prox", "server", "servers", "sub", "sublink", "link",
            "http", "https", "free", "pro", "vip", "fast", "best", "official",
            "channel", "telegram", "info", "bot", "net", "org", "com", "app",
            "online", "live", "cloud", "cdn", "api", "www", "regx", "node", "nodes"
        };

        private static readonly string[] SingleServerSchemes = new string[]
        {
            "vless://", "vmess://", "trojan://", "ss://", "hysteria://", "hysteria2://"
        };

        private static DateTime? ParseTimestamp(string line)
        {
            Match m = ReTimestamp.Match(line);
            if (!m.Success)
                return null;
            DateTime dt;
            if (DateTime.TryParseExact(m.Groups[1].Value, "dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                return dt;
            return null;
        }

        private static string ExtractDomain(string urlOrDom)
        {
            string s = (urlOrDom ?? "").Trim().ToLowerInvariant();
            if (s == "<hidden>" || s == "")
                return s;
            s = ReHttpPrefix.Replace(s, "");
            int slash = s.IndexOf('/');
            if (slash >= 0) s = s.Substring(0, slash);
            int q = s.IndexOf('?');
            if (q >= 0) s = s.Substring(0, q);
            int colon = s.IndexOf(':');
            if (colon >= 0) s = s.Substring(0, colon);
            return s;
        }

        private static bool StartsWithSingleServerScheme(string url)
        {
            string low = url.ToLowerInvariant();
            for (int i = 0; i < SingleServerSchemes.Length; i++)
            {
                if (low.StartsWith(SingleServerSchemes[i], StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private class PendingSubEntry
        {
            public string Sid;
            public string Domain;
            public int LineIdx;
        }

        public static List<Dictionary<string, object>> ParseSubscriptionsFromLog(string logPath)
        {
            string path = logPath;
            if (string.IsNullOrEmpty(path))
            {
                string localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "";
                path = Path.Combine(localAppData, "Happ", "logs", "subscription_log.txt");
            }
            if (!File.Exists(path))
                return new List<Dictionary<string, object>>();

            string[] lines;
            try
            {
                lines = File.ReadAllLines(path, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                AppLogger.Warning("Subscription", "Не удалось прочитать subscription_log.txt: " + ex.Message);
                return new List<Dictionary<string, object>>();
            }

            Dictionary<string, Dictionary<string, object>> subMeta = new Dictionary<string, Dictionary<string, object>>();
            List<PendingSubEntry> pendingByDomain = new List<PendingSubEntry>();
            List<PendingSubEntry> pendingHidden = new List<PendingSubEntry>();
            DateTime? latestTs = null;

            for (int idx = 0; idx < lines.Length; idx++)
            {
                string line = lines[idx];
                DateTime? ts = ParseTimestamp(line);
                if (ts.HasValue && (!latestTs.HasValue || ts.Value > latestTs.Value))
                    latestTs = ts;

                // 1. Start update with URL
                Match mS = ReStartUrl.Match(line);
                if (mS.Success)
                {
                    string sid = mS.Groups[1].Value;
                    string url = mS.Groups[2].Value;
                    if (StartsWithSingleServerScheme(url))
                        continue;
                    string dom = ExtractDomain(url);
                    if (string.IsNullOrEmpty(dom))
                        continue;

                    Dictionary<string, object> meta;
                    if (!subMeta.TryGetValue(sid, out meta))
                    {
                        meta = new Dictionary<string, object>();
                        subMeta[sid] = meta;
                    }
                    meta["domain"] = dom;
                    pendingByDomain.Add(new PendingSubEntry { Sid = sid, Domain = dom, LineIdx = idx });
                    if (pendingByDomain.Count > 20)
                        pendingByDomain.RemoveAt(0);
                    continue;
                }

                // 2. Start update without URL (<hidden>)
                Match mSn = ReStartNoUrl.Match(line);
                if (mSn.Success)
                {
                    string sid = mSn.Groups[1].Value;
                    pendingHidden.Add(new PendingSubEntry { Sid = sid, Domain = "<hidden>", LineIdx = idx });
                    if (pendingHidden.Count > 10)
                        pendingHidden.RemoveAt(0);
                    continue;
                }

                // 3. [UPDATE][INFO] <Name> fetching subscription from <dom>
                Match mF = ReFetch.Match(line);
                if (mF.Success)
                {
                    string name = mF.Groups[1].Value.Trim();
                    string fetchDom = ExtractDomain(mF.Groups[2].Value);

                    PendingSubEntry matchedEntry = null;
                    if (fetchDom == "<hidden>")
                    {
                        for (int i = pendingHidden.Count - 1; i >= 0; i--)
                        {
                            if (idx - pendingHidden[i].LineIdx <= 5)
                            {
                                matchedEntry = pendingHidden[i];
                                pendingHidden.RemoveAt(i);
                                break;
                            }
                        }
                    }
                    else
                    {
                        for (int i = pendingByDomain.Count - 1; i >= 0; i--)
                        {
                            PendingSubEntry cand = pendingByDomain[i];
                            if (idx - cand.LineIdx <= 20 && cand.Domain == fetchDom)
                            {
                                matchedEntry = cand;
                                pendingByDomain.RemoveAt(i);
                                break;
                            }
                        }
                    }

                    if (matchedEntry != null)
                    {
                        string sid = matchedEntry.Sid;
                        Dictionary<string, object> meta;
                        if (!subMeta.TryGetValue(sid, out meta))
                        {
                            meta = new Dictionary<string, object>();
                            subMeta[sid] = meta;
                        }
                        if (!string.IsNullOrEmpty(fetchDom) && fetchDom != "<hidden>")
                            meta["domain"] = fetchDom;

                        string existingName = JsonUtil.GetStr(meta, "name", null);
                        if (!string.IsNullOrEmpty(name) && (!MemoryScanner.IsDomainName(name) || string.IsNullOrEmpty(existingName)))
                            meta["name"] = MemoryScanner.PickBetterTitle(existingName, name);
                    }
                    continue;
                }

                // 4. Added/updated successfully: N server(s)
                Match mR = ReResult.Match(line);
                if (mR.Success)
                {
                    string sid = mR.Groups[1].Value;
                    int cnt;
                    if (int.TryParse(mR.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out cnt) && cnt > 1)
                    {
                        Dictionary<string, object> meta;
                        if (!subMeta.TryGetValue(sid, out meta))
                        {
                            meta = new Dictionary<string, object>();
                            subMeta[sid] = meta;
                        }
                        meta["count"] = cnt;
                        meta["last_line_idx"] = idx;
                        if (ts.HasValue)
                            meta["last_updated"] = ts.Value;
                    }
                }
            }

            List<Dictionary<string, object>> subs = new List<Dictionary<string, object>>();
            DateTime? recentCutoff = latestTs.HasValue ? (DateTime?)(latestTs.Value.AddHours(-48)) : null;

            foreach (KeyValuePair<string, Dictionary<string, object>> kv in subMeta)
            {
                string sid = kv.Key;
                Dictionary<string, object> meta = kv.Value;
                int cnt = JsonUtil.GetInt(meta, "count", 0);
                if (cnt <= 1)
                    continue;

                DateTime? lastUpd = null;
                if (meta.ContainsKey("last_updated") && meta["last_updated"] is DateTime)
                    lastUpd = (DateTime)meta["last_updated"];

                bool isRecent = lastUpd.HasValue && recentCutoff.HasValue && lastUpd.Value >= recentCutoff.Value;
                Dictionary<string, object> entry = new Dictionary<string, object>();
                entry["id"] = sid;
                entry["count"] = cnt;
                entry["name"] = JsonUtil.GetStr(meta, "name", null);
                entry["domain"] = JsonUtil.GetStr(meta, "domain", null);
                entry["last_updated"] = lastUpd;
                entry["last_line_idx"] = JsonUtil.GetInt(meta, "last_line_idx", -1);
                entry["is_recent"] = isRecent;
                subs.Add(entry);
            }

            subs.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return JsonUtil.GetInt(b, "last_line_idx", -1).CompareTo(JsonUtil.GetInt(a, "last_line_idx", -1));
            });
            return subs;
        }

        public static HashSet<string> ExtractBrandTokens(string name, string domain)
        {
            HashSet<string> tokens = new HashSet<string>(StringComparer.Ordinal);

            if (!string.IsNullOrEmpty(name))
            {
                string[] chunks = ReChunkSplit.Split(name.ToLowerInvariant());
                for (int i = 0; i < chunks.Length; i++)
                {
                    string cleaned = ReTokenClean.Replace(chunks[i], "");
                    if (cleaned.Length >= 4 && !StopTokens.Contains(cleaned))
                    {
                        tokens.Add(cleaned);
                        if (cleaned.EndsWith("vpn", StringComparison.Ordinal) && cleaned.Length >= 7)
                        {
                            string stem = cleaned.Substring(0, cleaned.Length - 3);
                            if (!StopTokens.Contains(stem))
                                tokens.Add(stem);
                        }
                    }
                }
            }

            if (!string.IsNullOrEmpty(domain) && domain != "<hidden>")
            {
                string domClean = ExtractDomain(domain);
                string[] rawLabels = domClean.Split('.');
                List<string> labels = new List<string>();
                for (int i = 0; i < rawLabels.Length; i++)
                {
                    if (!string.IsNullOrEmpty(rawLabels[i]))
                        labels.Add(rawLabels[i]);
                }
                if (labels.Count >= 2)
                    labels.RemoveAt(labels.Count - 1);

                for (int i = 0; i < labels.Count; i++)
                {
                    string lbl = labels[i];
                    if (StopTokens.Contains(lbl))
                        continue;
                    if (lbl.Length >= 4)
                    {
                        tokens.Add(lbl);
                        if (lbl.StartsWith("s", StringComparison.Ordinal) &&
                            lbl.Length >= 7 &&
                            lbl.IndexOf('-') == -1 &&
                            !StopTokens.Contains(lbl.Substring(1)))
                        {
                            tokens.Add(lbl.Substring(1));
                        }
                    }
                    string[] subParts = lbl.Split('-');
                    for (int sp = 0; sp < subParts.Length; sp++)
                    {
                        string part = subParts[sp];
                        if (part.Length >= 4 && !StopTokens.Contains(part))
                            tokens.Add(part);
                    }
                }
            }

            return tokens;
        }

        private static double TokenMatchRatio(List<Dictionary<string, object>> group, HashSet<string> tokens)
        {
            if (group == null || group.Count == 0 || tokens == null || tokens.Count == 0)
                return 0.0;
            int hits = 0;
            for (int i = 0; i < group.Count; i++)
            {
                Dictionary<string, object> s = group[i];
                string haystack = (
                    (JsonUtil.GetStr(s, "address", "") ?? "") + " " +
                    (JsonUtil.GetStr(s, "sni", "") ?? "") + " " +
                    (JsonUtil.GetStr(s, "name", "") ?? "")).ToLowerInvariant();
                foreach (string tok in tokens)
                {
                    if (haystack.Contains(tok))
                    {
                        hits++;
                        break;
                    }
                }
            }
            return (double)hits / (double)group.Count;
        }

        private static double RecordOverlapRatio(List<Dictionary<string, object>> group, Dictionary<string, object> rec)
        {
            if (group == null || group.Count == 0 || rec == null)
                return 0.0;

            HashSet<string> recNames = rec.ContainsKey("server_names") ? (rec["server_names"] as HashSet<string>) : null;
            HashSet<string> recHosts = rec.ContainsKey("server_hosts") ? (rec["server_hosts"] as HashSet<string>) : null;
            HashSet<string> recCreds = rec.ContainsKey("cred_prefixes") ? (rec["cred_prefixes"] as HashSet<string>) : null;
            if (recNames == null) recNames = new HashSet<string>();
            if (recHosts == null) recHosts = new HashSet<string>();
            if (recCreds == null) recCreds = new HashSet<string>();

            int hits = 0;
            for (int i = 0; i < group.Count; i++)
            {
                Dictionary<string, object> s = group[i];
                string sName = (JsonUtil.GetStr(s, "name", "") ?? "").Trim();
                string sHost = (JsonUtil.GetStr(s, "address", "") ?? "").Trim().ToLowerInvariant();
                string rawCred = JsonUtil.GetStr(s, "uuid", "");
                if (string.IsNullOrEmpty(rawCred)) rawCred = JsonUtil.GetStr(s, "auth", "");
                if (string.IsNullOrEmpty(rawCred)) rawCred = JsonUtil.GetStr(s, "password", "");
                rawCred = (rawCred ?? "").Trim().ToLowerInvariant();
                string sCred = rawCred.Length >= 8 ? rawCred.Substring(0, 8) : rawCred;

                if ((!string.IsNullOrEmpty(sName) && recNames.Contains(sName)) ||
                    (!string.IsNullOrEmpty(sHost) && recHosts.Contains(sHost) && !string.IsNullOrEmpty(sCred) && recCreds.Contains(sCred)))
                {
                    hits++;
                }
            }
            return (double)hits / (double)group.Count;
        }

        private static void ScorePair(
            List<Dictionary<string, object>> group,
            Dictionary<string, object> sub,
            Dictionary<string, Dictionary<string, object>> memSubRecords,
            bool hasAnyMemSubs,
            out double score,
            out string reason)
        {
            score = 0.0;
            List<string> reasons = new List<string>();
            int cnt = group.Count;
            string sid = JsonUtil.GetStr(sub, "id", "");

            // Tier 0: direct overlap with decrypted serverMap in memory
            Dictionary<string, object> rec = null;
            if (memSubRecords != null)
            {
                memSubRecords.TryGetValue(sid, out rec);
                string subDom = JsonUtil.GetStr(sub, "domain", null);
                if (rec == null && !string.IsNullOrEmpty(subDom))
                    memSubRecords.TryGetValue(subDom.ToLowerInvariant(), out rec);
            }
            if (rec != null)
            {
                double overlap = RecordOverlapRatio(group, rec);
                if (overlap > 0.0)
                {
                    score += 10000.0 * overlap;
                    reasons.Add(string.Format(CultureInfo.InvariantCulture, "serverMap({0:0}%)", overlap * 100.0));
                }
            }

            // Tier 1: brand tokens from name and domain
            HashSet<string> tokens = ExtractBrandTokens(JsonUtil.GetStr(sub, "name", null), JsonUtil.GetStr(sub, "domain", null));
            double ratio = TokenMatchRatio(group, tokens);
            if (ratio > 0.0)
            {
                double tokenScore = Math.Max(150.0, 500.0 * ratio);
                score += tokenScore;
                reasons.Add(string.Format(CultureInfo.InvariantCulture, "domain/brand({0:0}%)", ratio * 100.0));
            }

            // Tier 2: server count proximity
            int subCnt = JsonUtil.GetInt(sub, "count", 0);
            if (subCnt > 0)
            {
                int diff = Math.Abs(subCnt - cnt);
                int tol = Math.Max(5, (int)(0.15 * subCnt));
                if (diff == 0)
                {
                    score += 120.0;
                    reasons.Add("count(exact)");
                }
                else if (diff == 1)
                {
                    score += 70.0;
                    reasons.Add("count(±1)");
                }
                else if (diff == 2)
                {
                    score += 35.0;
                    reasons.Add("count(±2)");
                }
                else if (diff == 3)
                {
                    score += 15.0;
                    reasons.Add("count(±3)");
                }
                else if (diff <= tol)
                {
                    score += 5.0;
                    reasons.Add("count(±" + diff + ")");
                }
                else
                {
                    score -= 40.0;
                }
            }

            // Tier 3: in_memory and recency
            if (JsonUtil.GetBool(sub, "in_memory", false))
            {
                score += 250.0;
                reasons.Add("in_memory");
            }
            else if (hasAnyMemSubs)
            {
                score -= 80.0;
            }

            if (JsonUtil.GetBool(sub, "is_recent", false))
            {
                score += 60.0;
                reasons.Add("recent");
            }

            reason = reasons.Count > 0 ? string.Join(", ", reasons.ToArray()) : "fallback";
        }

        private class DpResult
        {
            public double Score;
            public List<KeyValuePair<int, int>> Pairs;
        }

        private static DpResult SolveDp(
            int ci,
            int usedMask,
            int numClusters,
            int numSubs,
            List<double[]> scoreMatrix,
            Dictionary<long, DpResult> memo)
        {
            if (ci == numClusters)
                return new DpResult { Score = 0.0, Pairs = new List<KeyValuePair<int, int>>() };

            long key = (((long)ci) << 24) | (uint)usedMask;
            DpResult cached;
            if (memo.TryGetValue(key, out cached))
                return cached;

            DpResult skip = SolveDp(ci + 1, usedMask, numClusters, numSubs, scoreMatrix, memo);
            double bestScore = skip.Score;
            List<KeyValuePair<int, int>> bestPairs = skip.Pairs;

            double[] row = scoreMatrix[ci];
            for (int si = 0; si < numSubs; si++)
            {
                if ((usedMask & (1 << si)) != 0 || row[si] <= 0.0)
                    continue;
                DpResult sub = SolveDp(ci + 1, usedMask | (1 << si), numClusters, numSubs, scoreMatrix, memo);
                double total = row[si] + sub.Score;
                if (total > bestScore)
                {
                    bestScore = total;
                    List<KeyValuePair<int, int>> nextPairs = new List<KeyValuePair<int, int>>(sub.Pairs.Count + 1);
                    nextPairs.Add(new KeyValuePair<int, int>(ci, si));
                    nextPairs.AddRange(sub.Pairs);
                    bestPairs = nextPairs;
                }
            }

            DpResult res = new DpResult { Score = bestScore, Pairs = bestPairs };
            memo[key] = res;
            return res;
        }

        private struct EdgeWeight
        {
            public double Val;
            public int Ci;
            public int Si;
        }

        public static Dictionary<int, int> SolveOptimalAssignment(List<double[]> scoreMatrix)
        {
            Dictionary<int, int> assignment = new Dictionary<int, int>();
            int numClusters = scoreMatrix.Count;
            int numSubs = numClusters > 0 ? scoreMatrix[0].Length : 0;
            if (numClusters == 0 || numSubs == 0)
                return assignment;

            if (numClusters <= 12 && numSubs <= 16)
            {
                Dictionary<long, DpResult> memo = new Dictionary<long, DpResult>();
                DpResult dp = SolveDp(0, 0, numClusters, numSubs, scoreMatrix, memo);
                for (int i = 0; i < dp.Pairs.Count; i++)
                    assignment[dp.Pairs[i].Key] = dp.Pairs[i].Value;
                return assignment;
            }

            List<EdgeWeight> edges = new List<EdgeWeight>();
            for (int ci = 0; ci < numClusters; ci++)
            {
                for (int si = 0; si < numSubs; si++)
                {
                    double val = scoreMatrix[ci][si];
                    if (val > 0.0)
                        edges.Add(new EdgeWeight { Val = val, Ci = ci, Si = si });
                }
            }
            edges.Sort(delegate(EdgeWeight a, EdgeWeight b) { return b.Val.CompareTo(a.Val); });

            HashSet<int> usedC = new HashSet<int>();
            HashSet<int> usedS = new HashSet<int>();
            for (int i = 0; i < edges.Count; i++)
            {
                EdgeWeight e = edges[i];
                if (!usedC.Contains(e.Ci) && !usedS.Contains(e.Si))
                {
                    assignment[e.Ci] = e.Si;
                    usedC.Add(e.Ci);
                    usedS.Add(e.Si);
                }
            }
            return assignment;
        }

        private static Dictionary<string, List<Dictionary<string, object>>> ClusterServers(List<Dictionary<string, object>> servers, out List<string> keyOrder)
        {
            Dictionary<string, List<Dictionary<string, object>>> clusters = new Dictionary<string, List<Dictionary<string, object>>>();
            keyOrder = new List<string>();
            for (int i = 0; i < servers.Count; i++)
            {
                Dictionary<string, object> s = servers[i];
                string cred = JsonUtil.GetStr(s, "uuid", "");
                if (string.IsNullOrEmpty(cred)) cred = JsonUtil.GetStr(s, "auth", "");
                if (string.IsNullOrEmpty(cred)) cred = JsonUtil.GetStr(s, "password", "");
                cred = (cred ?? "").Trim().ToLowerInvariant();

                string key;
                if (cred.Length >= 8)
                {
                    key = cred.Substring(0, 8);
                }
                else
                {
                    string addr = (JsonUtil.GetStr(s, "address", "") ?? "").Trim().ToLowerInvariant();
                    string[] parts = addr.Split('.');
                    if (parts.Length >= 2)
                        key = "dom:" + parts[parts.Length - 2] + "." + parts[parts.Length - 1];
                    else
                        key = "no-cred";
                }

                List<Dictionary<string, object>> grp;
                if (!clusters.TryGetValue(key, out grp))
                {
                    grp = new List<Dictionary<string, object>>();
                    clusters[key] = grp;
                    keyOrder.Add(key);
                }
                grp.Add(s);
            }
            return clusters;
        }

        public static Dictionary<string, Dictionary<string, object>> ClassifyServersBySubscription(
            List<Dictionary<string, object>> servers,
            int? pid,
            Dictionary<string, string> memTitles,
            Dictionary<string, Dictionary<string, object>> memSubRecords,
            string logPath)
        {
            List<Dictionary<string, object>> logSubs = ParseSubscriptionsFromLog(logPath);
            List<string> candidateSids = new List<string>();
            for (int i = 0; i < logSubs.Count; i++)
                candidateSids.Add(JsonUtil.GetStr(logSubs[i], "id", ""));

            Dictionary<string, string> resolvedMemTitles = memTitles != null
                ? new Dictionary<string, string>(memTitles)
                : new Dictionary<string, string>();
            Dictionary<string, Dictionary<string, object>> resolvedMemRecords = memSubRecords != null
                ? new Dictionary<string, Dictionary<string, object>>(memSubRecords)
                : new Dictionary<string, Dictionary<string, object>>();

            if (pid.HasValue && pid.Value > 0 && memTitles == null && memSubRecords == null)
            {
                try
                {
                    MemoryScanResult scanRes = MemoryScanner.ScanHappMemoryFull(pid.Value, candidateSids);
                    resolvedMemTitles = scanRes.MemSubTitles;
                    resolvedMemRecords = scanRes.MemSubRecords;
                }
                catch (Exception ex)
                {
                    AppLogger.Warning("Subscription", "Не удалось извлечь метаданные подписок из памяти: " + ex.Message);
                }
            }

            Dictionary<string, Dictionary<string, object>> candidatesById = new Dictionary<string, Dictionary<string, object>>();
            List<string> candidateOrder = new List<string>();

            for (int i = 0; i < logSubs.Count; i++)
            {
                Dictionary<string, object> s = logSubs[i];
                string sid = JsonUtil.GetStr(s, "id", "");
                Dictionary<string, object> item = new Dictionary<string, object>(s);

                string logName = (JsonUtil.GetStr(item, "name", "") ?? "").Trim();
                string mName;
                if (resolvedMemTitles.TryGetValue(sid, out mName) && !string.IsNullOrEmpty(mName) && mName.Length > 2)
                {
                    if (string.IsNullOrEmpty(logName) ||
                        MemoryScanner.IsDomainName(logName) ||
                        MemoryScanner.HasSuspiciousMojibake(logName))
                    {
                        item["name"] = MemoryScanner.PickBetterTitle(logName, mName);
                    }
                }
                item["in_memory"] = resolvedMemTitles.ContainsKey(sid) || resolvedMemRecords.ContainsKey(sid);
                if (!candidatesById.ContainsKey(sid))
                    candidateOrder.Add(sid);
                candidatesById[sid] = item;
            }

            foreach (KeyValuePair<string, string> kv in resolvedMemTitles)
            {
                string sid = kv.Key;
                string mName = kv.Value;
                if (!candidatesById.ContainsKey(sid) &&
                    !MemoryScanner.IsDomainName(mName) &&
                    !MemoryScanner.HasSuspiciousMojibake(mName))
                {
                    Dictionary<string, object> item = new Dictionary<string, object>();
                    item["id"] = sid;
                    item["count"] = 0;
                    item["name"] = mName;
                    item["domain"] = null;
                    item["last_updated"] = null;
                    item["last_line_idx"] = -1;
                    item["is_recent"] = false;
                    item["in_memory"] = true;
                    candidatesById[sid] = item;
                    candidateOrder.Add(sid);
                }
            }

            foreach (KeyValuePair<string, Dictionary<string, object>> kv in resolvedMemRecords)
            {
                string recKey = kv.Key;
                Dictionary<string, object> rec = kv.Value;
                string sid = JsonUtil.GetStr(rec, "id", "");
                if (string.IsNullOrEmpty(sid))
                    sid = recKey;

                Dictionary<string, object> existing;
                if (candidatesById.TryGetValue(sid, out existing))
                {
                    string recName = JsonUtil.GetStr(rec, "name", "");
                    if (!string.IsNullOrEmpty(recName))
                        existing["name"] = MemoryScanner.PickBetterTitle(JsonUtil.GetStr(existing, "name", null), recName);
                    string recDom = JsonUtil.GetStr(rec, "domain", "");
                    if (!string.IsNullOrEmpty(recDom) && string.IsNullOrEmpty(JsonUtil.GetStr(existing, "domain", "")))
                        existing["domain"] = recDom;
                    existing["in_memory"] = true;
                }
                else
                {
                    HashSet<string> recNames = rec.ContainsKey("server_names") ? (rec["server_names"] as HashSet<string>) : null;
                    string recName = JsonUtil.GetStr(rec, "name", "");
                    string recDom = JsonUtil.GetStr(rec, "domain", "");
                    Dictionary<string, object> item = new Dictionary<string, object>();
                    item["id"] = sid;
                    item["count"] = recNames != null ? recNames.Count : 0;
                    item["name"] = !string.IsNullOrEmpty(recName) ? recName : (!string.IsNullOrEmpty(recDom) ? recDom : sid);
                    item["domain"] = !string.IsNullOrEmpty(recDom) ? recDom : null;
                    item["last_updated"] = null;
                    item["last_line_idx"] = -1;
                    item["is_recent"] = true;
                    item["in_memory"] = true;
                    candidatesById[sid] = item;
                    candidateOrder.Add(sid);
                }
            }

            List<Dictionary<string, object>> candidates = new List<Dictionary<string, object>>(candidateOrder.Count);
            bool hasAnyMemSubs = false;
            for (int i = 0; i < candidateOrder.Count; i++)
            {
                Dictionary<string, object> c = candidatesById[candidateOrder[i]];
                candidates.Add(c);
                if (JsonUtil.GetBool(c, "in_memory", false))
                    hasAnyMemSubs = true;
            }

            List<string> clusterKeyOrder;
            Dictionary<string, List<Dictionary<string, object>>> clusters = ClusterServers(servers, out clusterKeyOrder);

            // Stable sort clusters by size descending
            List<KeyValuePair<string, List<Dictionary<string, object>>>> clusterItems = new List<KeyValuePair<string, List<Dictionary<string, object>>>>();
            for (int i = 0; i < clusterKeyOrder.Count; i++)
                clusterItems.Add(new KeyValuePair<string, List<Dictionary<string, object>>>(clusterKeyOrder[i], clusters[clusterKeyOrder[i]]));

            // Insertion sort preserves order for equal cluster sizes (like Python Timsort)
            for (int i = 1; i < clusterItems.Count; i++)
            {
                KeyValuePair<string, List<Dictionary<string, object>>> cur = clusterItems[i];
                int j = i - 1;
                while (j >= 0 && clusterItems[j].Value.Count < cur.Value.Count)
                {
                    clusterItems[j + 1] = clusterItems[j];
                    j--;
                }
                clusterItems[j + 1] = cur;
            }

            List<double[]> scoreMatrix = new List<double[]>(clusterItems.Count);
            List<string[]> reasonMatrix = new List<string[]>(clusterItems.Count);
            for (int ci = 0; ci < clusterItems.Count; ci++)
            {
                double[] sRow = new double[candidates.Count];
                string[] rRow = new string[candidates.Count];
                for (int si = 0; si < candidates.Count; si++)
                {
                    double sc;
                    string rsn;
                    ScorePair(clusterItems[ci].Value, candidates[si], resolvedMemRecords, hasAnyMemSubs, out sc, out rsn);
                    sRow[si] = sc;
                    rRow[si] = rsn;
                }
                scoreMatrix.Add(sRow);
                reasonMatrix.Add(rRow);
            }

            Dictionary<int, int> assignment = SolveOptimalAssignment(scoreMatrix);
            Dictionary<string, Dictionary<string, object>> classifiedSummary = new Dictionary<string, Dictionary<string, object>>();

            for (int ci = 0; ci < clusterItems.Count; ci++)
            {
                string pref = clusterItems[ci].Key;
                List<Dictionary<string, object>> group = clusterItems[ci].Value;

                string subId;
                string subTitle;
                double matchScore;
                string matchReason;
                bool inMemory;
                string domain;

                int si;
                if (assignment.TryGetValue(ci, out si))
                {
                    Dictionary<string, object> matchedSub = candidates[si];
                    subId = JsonUtil.GetStr(matchedSub, "id", "");
                    string mName = JsonUtil.GetStr(matchedSub, "name", "");
                    domain = JsonUtil.GetStr(matchedSub, "domain", "") ?? "";
                    if (!string.IsNullOrEmpty(mName))
                        subTitle = mName;
                    else if (!string.IsNullOrEmpty(domain))
                        subTitle = "Подписка (" + domain + ")";
                    else
                        subTitle = "Подписка (" + subId + ")";

                    matchScore = Math.Round(scoreMatrix[ci][si], 1);
                    matchReason = reasonMatrix[ci][si];
                    inMemory = JsonUtil.GetBool(matchedSub, "in_memory", false);
                }
                else
                {
                    string firstAddr = group.Count > 0 ? (JsonUtil.GetStr(group[0], "address", "") ?? "") : "";
                    string[] parts = firstAddr.Split('.');
                    if (parts.Length >= 2)
                        subTitle = "Подписка (" + parts[parts.Length - 2] + "." + parts[parts.Length - 1] + ")";
                    else
                        subTitle = "Подписка-" + pref;
                    subId = pref;
                    matchScore = 0.0;
                    matchReason = "unmatched";
                    inMemory = false;
                    domain = "";
                }

                // Guarantee unique key in classifiedSummary
                string uniqueTitle = subTitle;
                if (classifiedSummary.ContainsKey(uniqueTitle))
                    uniqueTitle = subTitle + " (" + subId + ")";
                int suffixNum = 2;
                while (classifiedSummary.ContainsKey(uniqueTitle))
                {
                    uniqueTitle = subTitle + " (" + subId + " #" + suffixNum + ")";
                    suffixNum++;
                }

                for (int gi = 0; gi < group.Count; gi++)
                {
                    group[gi]["subscription"] = uniqueTitle;
                    group[gi]["sub_id"] = subId;
                }

                Dictionary<string, object> info = new Dictionary<string, object>();
                info["id"] = subId;
                info["name"] = uniqueTitle;
                info["server_count"] = group.Count;
                info["servers"] = group;
                info["domain"] = domain;
                info["in_memory"] = inMemory;
                info["match_score"] = matchScore;
                info["match_reason"] = matchReason;
                classifiedSummary[uniqueTitle] = info;
            }

            AppLogger.Info("Subscription", "Классифицировано подписок: " + classifiedSummary.Count);
            foreach (KeyValuePair<string, Dictionary<string, object>> kv in classifiedSummary)
            {
                AppLogger.Info(
                    "Subscription",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "  • {0}: {1} серверов (ID: {2}, score: {3}, reason: {4})",
                        kv.Key,
                        JsonUtil.GetInt(kv.Value, "server_count", 0),
                        JsonUtil.GetStr(kv.Value, "id", ""),
                        JsonUtil.GetDouble(kv.Value, "match_score", 0.0),
                        JsonUtil.GetStr(kv.Value, "match_reason", "")));
            }

            return classifiedSummary;
        }
    }
}
