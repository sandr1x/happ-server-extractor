using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace HappServerExtractorCore
{
    public class MemoryScanResult
    {
        public List<Dictionary<string, object>> RawConfigs = new List<Dictionary<string, object>>();
        public Dictionary<string, string> MemSubTitles = new Dictionary<string, string>();
        public Dictionary<string, Dictionary<string, object>> MemSubRecords = new Dictionary<string, Dictionary<string, object>>();
        public int RegionsScanned = 0;
        public long BytesScanned = 0;
        public double ElapsedSec = 0.0;
    }

    public static class MemoryScanner
    {
        private static readonly Regex OutboundsKeyRe = new Regex(@"""outbounds""\s*:\s*\[", RegexOptions.Compiled);
        private static readonly Regex SubNegSidRe = new Regex(@"^/(-\d{7,12})(?:\D|$)", RegexOptions.Compiled);
        private static readonly Regex DomainSuffixRe = new Regex(@"\.[a-z]{2,6}$", RegexOptions.Compiled);
        private static readonly Regex ServerMapRe = new Regex(@"""serverMap""\s*:\s*\{", RegexOptions.Compiled);
        private static readonly Regex HttpPrefixRe = new Regex(@"^https?://", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly string[] SubNameBadPrefixes = new string[] { "http", "qrc", "file", "/", "\\", "Actalis" };
        private static readonly byte[] MarkerServerMap = Encoding.ASCII.GetBytes("\"serverMap\"");
        private static readonly byte[] MarkerServerOrder = Encoding.ASCII.GetBytes("\"serverOrder\"");
        private static readonly byte[] QueryOutboundsU16 = Encoding.Unicode.GetBytes("\"outbounds\"");
        private static readonly byte[] QueryOutboundsU8 = Encoding.ASCII.GetBytes("\"outbounds\"");
        private static readonly byte[] TargetNegU16 = Encoding.Unicode.GetBytes("/-");

        private static readonly Encoding Utf16Ignore = Encoding.GetEncoding(
            "utf-16le",
            new EncoderReplacementFallback(""),
            new DecoderReplacementFallback(""));

        private static readonly Encoding Utf16Replace = Encoding.GetEncoding(
            "utf-16le",
            new EncoderReplacementFallback("?"),
            new DecoderReplacementFallback("\uFFFD"));

        private static readonly Encoding Utf8Ignore = Encoding.GetEncoding(
            "utf-8",
            new EncoderReplacementFallback(""),
            new DecoderReplacementFallback(""));

        public static bool IsDomainName(string s)
        {
            if (string.IsNullOrEmpty(s))
                return false;
            return DomainSuffixRe.IsMatch(s.Trim().ToLowerInvariant());
        }

        public static bool IsAllowedMemTitleCodePoint(int cp)
        {
            if (cp >= 0x20 && cp <= 0x7E)
            {
                char ch = (char)cp;
                return ch != '/' && ch != '\\' && ch != '"' && ch != '{' && ch != '}' && ch != '<' && ch != '>';
            }
            if (cp == 0x00A0)
                return true;
            if (cp >= 0x00C0 && cp <= 0x024F) // Latin-1 / Extended
                return true;
            if (cp >= 0x0370 && cp <= 0x03FF) // Greek (e.g. Ξ)
                return true;
            if (cp >= 0x0400 && cp <= 0x052F) // Cyrillic
                return true;
            if (cp == 0x200D || cp == 0xFE0F) // ZWJ / Variation Selector-16
                return true;
            if (cp >= 0x2010 && cp <= 0x2027) // Typographic punctuation
                return true;
            if ((cp >= 0x2190 && cp <= 0x27BF) || (cp >= 0x2B00 && cp <= 0x2BFF)) // Arrows, symbols, dingbats
                return true;
            if (cp >= 0x1F000 && cp <= 0x1FAFF) // Emoji
                return true;
            return false;
        }

        public static bool HasSuspiciousMojibake(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;

            bool hasCjk = false;
            bool hasHangul = false;

            for (int i = 0; i < text.Length; i++)
            {
                int cp;
                UnicodeCategory cat;
                char c = text[i];

                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    {
                        cp = char.ConvertToUtf32(c, text[i + 1]);
                        cat = CharUnicodeInfo.GetUnicodeCategory(text, i);
                        i++;
                    }
                    else
                    {
                        return true; // Lone surrogate (Cs)
                    }
                }
                else if (char.IsLowSurrogate(c))
                {
                    return true; // Lone surrogate (Cs)
                }
                else
                {
                    cp = (int)c;
                    cat = CharUnicodeInfo.GetUnicodeCategory(c);
                }

                if (cp < 0x20 || (cp >= 0x7F && cp <= 0x9F) || cp == 0xFFFD)
                    return true;
                // Modern Unicode 9.0-15.x emoji blocks (e.g. U+1F7E2) are reported as OtherNotAssigned by .NET 4.x CharUnicodeInfo
                if (cp >= 0x1F000 && cp <= 0x1FAFF)
                    continue;
                if (cat == UnicodeCategory.Control ||
                    cat == UnicodeCategory.Surrogate ||
                    cat == UnicodeCategory.PrivateUse ||
                    cat == UnicodeCategory.OtherNotAssigned)
                    return true;
                if (cp >= 0x3400 && cp <= 0x4DBF) // CJK Extension A
                    return true;
                if (cp >= 0xD7B0 && cp <= 0xD7FF) // Hangul Jamo Extended-B
                    return true;
                if (cp >= 0x4E00 && cp <= 0x9FFF) // CJK Unified Ideographs
                    hasCjk = true;
                else if (cp >= 0xAC00 && cp <= 0xD7A3) // Hangul Syllables
                    hasHangul = true;
            }

            return hasCjk && hasHangul;
        }

        public static string ExtractCleanTitleBeforeSlash(byte[] chunk, int slashByteIdx, int maxChars)
        {
            int startPos = Math.Max(0, slashByteIdx - maxChars * 2);
            if ((slashByteIdx - startPos) % 2 != 0)
                startPos += 1;
            int byteLen = slashByteIdx - startPos;
            if (byteLen <= 0)
                return "";

            string text = Utf16Replace.GetString(chunk, startPos, byteLen);
            int cut = text.Length;

            for (int i = text.Length - 1; i >= 0; i--)
            {
                char ch = text[i];
                if (char.IsLowSurrogate(ch) && i > 0 && char.IsHighSurrogate(text[i - 1]))
                {
                    int cp = char.ConvertToUtf32(text[i - 1], ch);
                    if (!IsAllowedMemTitleCodePoint(cp))
                        break;
                    cut = i - 1;
                    i--;
                }
                else if (char.IsSurrogate(ch))
                {
                    break;
                }
                else
                {
                    if (!IsAllowedMemTitleCodePoint((int)ch))
                        break;
                    cut = i;
                }
            }

            return text.Substring(cut).Trim().TrimStart('|', ':', ';', ',', '.').Trim();
        }

        public static string PickBetterTitle(string current, string candidate)
        {
            string c = (current ?? "").Trim();
            string cand = (candidate ?? "").Trim();
            if (string.IsNullOrEmpty(c))
                return cand;
            if (string.IsNullOrEmpty(cand))
                return c;

            bool cBad = HasSuspiciousMojibake(c);
            bool candBad = HasSuspiciousMojibake(cand);
            if (cBad && !candBad)
                return cand;
            if (candBad && !cBad)
                return c;

            bool cIsDom = IsDomainName(c);
            bool candIsDom = IsDomainName(cand);
            if (cIsDom && !candIsDom)
                return cand;
            if (candIsDom && !cIsDom)
                return c;

            return cand.Length > c.Length ? cand : c;
        }

        public static bool IsValidSubTitle(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length < 2 || name.Length > 60)
                return false;
            for (int i = 0; i < SubNameBadPrefixes.Length; i++)
            {
                if (name.StartsWith(SubNameBadPrefixes[i], StringComparison.Ordinal))
                    return false;
            }
            if (name.EndsWith(".qml", StringComparison.Ordinal))
                return false;
            if (HasSuspiciousMojibake(name))
                return false;

            bool hasAlphaNum = false;
            for (int i = 0; i < name.Length; i++)
            {
                if (char.IsLetterOrDigit(name, i))
                {
                    hasAlphaNum = true;
                    break;
                }
                if (char.IsHighSurrogate(name[i]) && i + 1 < name.Length)
                    i++;
            }
            return hasAlphaNum;
        }

        public static bool ExtractJsonObject(string text, int startBrace, int maxLen, out int endPos, out string jsonStr)
        {
            endPos = -1;
            jsonStr = null;
            int endLimit = Math.Min(text.Length, startBrace + maxLen);
            int depth = 0;
            bool inString = false;
            bool escape = false;

            for (int p = startBrace; p < endLimit; p++)
            {
                char ch = text[p];
                if (inString)
                {
                    if (escape)
                        escape = false;
                    else if (ch == '\\')
                        escape = true;
                    else if (ch == '"')
                        inString = false;
                    continue;
                }

                if (ch == '"')
                {
                    inString = true;
                }
                else if (ch == '{')
                {
                    depth++;
                }
                else if (ch == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        endPos = p + 1;
                        jsonStr = text.Substring(startBrace, endPos - startBrace);
                        return true;
                    }
                }
            }
            return false;
        }

        public static void ExtractOutboundsConfigs(string text, List<Dictionary<string, object>> results)
        {
            MatchCollection matches = OutboundsKeyRe.Matches(text);
            for (int mi = 0; mi < matches.Count; mi++)
            {
                int obPos = matches[mi].Index;
                int searchStart = Math.Max(0, obPos - 30000);

                List<int> braceCandidates = new List<int>();
                for (int i = searchStart; i < obPos; i++)
                {
                    if (text[i] == '{')
                        braceCandidates.Add(i);
                }

                for (int bi = braceCandidates.Count - 1; bi >= 0; bi--)
                {
                    int sb = braceCandidates[bi];
                    int endPos;
                    string jStr;
                    if (!ExtractJsonObject(text, sb, 120000, out endPos, out jStr))
                        continue;
                    if (endPos <= obPos)
                        continue;
                    try
                    {
                        object parsedObj = JsonUtil.Parse(jStr);
                        Dictionary<string, object> parsed = parsedObj as Dictionary<string, object>;
                        if (parsed != null && parsed.ContainsKey("outbounds") && parsed["outbounds"] is IList)
                        {
                            results.Add(parsed);
                            break;
                        }
                    }
                    catch { }
                }
            }
        }

        public static void ExtractSubTitlesFromChunk(
            byte[] chunk,
            int chunkLen,
            List<KeyValuePair<byte[], string>> knownTargets,
            Dictionary<string, string> found)
        {
            // 1. Negative subscription IDs (/-XXXXXXX)
            int idx = 0;
            while (true)
            {
                idx = ByteIndexOf(chunk, chunkLen, TargetNegU16, idx);
                if (idx == -1)
                    break;
                int tailLen = Math.Min(chunkLen - idx, 36);
                if (tailLen % 2 != 0)
                    tailLen--;
                if (tailLen >= 4)
                {
                    string tailText = Utf16Replace.GetString(chunk, idx, tailLen);
                    Match m = SubNegSidRe.Match(tailText);
                    if (m.Success)
                    {
                        string sid = m.Groups[1].Value.Trim();
                        string n = ExtractCleanTitleBeforeSlash(chunk, idx, 50);
                        if (IsValidSubTitle(n))
                        {
                            string existing;
                            found.TryGetValue(sid, out existing);
                            found[sid] = PickBetterTitle(existing, n);
                        }
                    }
                }
                idx += TargetNegU16.Length;
            }

            // 2. Targeted search for positive IDs known from subscription_log.txt
            if (knownTargets != null)
            {
                for (int ti = 0; ti < knownTargets.Count; ti++)
                {
                    byte[] tBytes = knownTargets[ti].Key;
                    string sid = knownTargets[ti].Value;
                    Regex sidRe = new Regex("^/" + Regex.Escape(sid) + @"(?:\D|$)");
                    int pIdx = 0;
                    while (true)
                    {
                        pIdx = ByteIndexOf(chunk, chunkLen, tBytes, pIdx);
                        if (pIdx == -1)
                            break;
                        int tailLen = Math.Min(chunkLen - pIdx, tBytes.Length + 4);
                        if (tailLen % 2 != 0)
                            tailLen--;
                        if (tailLen >= tBytes.Length)
                        {
                            string tailText = Utf16Replace.GetString(chunk, pIdx, tailLen);
                            if (sidRe.IsMatch(tailText))
                            {
                                string n = ExtractCleanTitleBeforeSlash(chunk, pIdx, 50);
                                if (IsValidSubTitle(n))
                                {
                                    string existing;
                                    found.TryGetValue(sid, out existing);
                                    found[sid] = PickBetterTitle(existing, n);
                                }
                            }
                        }
                        pIdx += tBytes.Length;
                    }
                }
            }
        }

        private static void CollectServerHints(object obj, HashSet<string> names, HashSet<string> hosts, HashSet<string> creds)
        {
            Dictionary<string, object> dict = obj as Dictionary<string, object>;
            if (dict != null)
            {
                foreach (KeyValuePair<string, object> kv in dict)
                {
                    string kl = kv.Key.ToLowerInvariant();
                    string vs = kv.Value as string;
                    if (vs != null)
                    {
                        string trimmed = vs.Trim();
                        if ((kl == "name" || kl == "remarks") && trimmed.Length >= 2 && trimmed.Length <= 120)
                            names.Add(trimmed);
                        else if ((kl == "address" || kl == "server" || kl == "host") && trimmed.IndexOf('.') >= 0)
                            hosts.Add(trimmed.ToLowerInvariant());
                        else if ((kl == "id" || kl == "uuid" || kl == "password" || kl == "auth") && trimmed.Length >= 8)
                            creds.Add(trimmed.Substring(0, 8).ToLowerInvariant());
                    }
                    else if (kv.Value is Dictionary<string, object> || kv.Value is IList)
                    {
                        CollectServerHints(kv.Value, names, hosts, creds);
                    }
                }
                return;
            }

            IList list = obj as IList;
            if (list != null)
            {
                int limit = Math.Min(list.Count, 200);
                for (int i = 0; i < limit; i++)
                    CollectServerHints(list[i], names, hosts, creds);
            }
        }

        public static void ExtractSubRecordsFromChunk(byte[] chunk, int chunkLen, Dictionary<string, Dictionary<string, object>> records)
        {
            if (ByteIndexOf(chunk, chunkLen, MarkerServerMap, 0) == -1 &&
                ByteIndexOf(chunk, chunkLen, MarkerServerOrder, 0) == -1)
            {
                return;
            }

            string text = Utf8Ignore.GetString(chunk, 0, chunkLen);
            MatchCollection matches = ServerMapRe.Matches(text);
            for (int mi = 0; mi < matches.Count; mi++)
            {
                int pos = matches[mi].Index;
                int searchStart = Math.Max(0, pos - 16000);
                List<int> braceCandidates = new List<int>();
                for (int i = searchStart; i < pos; i++)
                {
                    if (text[i] == '{')
                        braceCandidates.Add(i);
                }

                for (int bi = braceCandidates.Count - 1; bi >= 0; bi--)
                {
                    int sb = braceCandidates[bi];
                    int endPos;
                    string jStr;
                    if (!ExtractJsonObject(text, sb, 250000, out endPos, out jStr))
                        continue;
                    if (endPos <= pos)
                        continue;
                    if (jStr.IndexOf("\"updateUrl\"", StringComparison.Ordinal) == -1 &&
                        jStr.IndexOf("\"inputUrl\"", StringComparison.Ordinal) == -1 &&
                        jStr.IndexOf("\"serverOrder\"", StringComparison.Ordinal) == -1)
                    {
                        continue;
                    }

                    Dictionary<string, object> parsed = null;
                    try
                    {
                        parsed = JsonUtil.Parse(jStr) as Dictionary<string, object>;
                    }
                    catch
                    {
                        continue;
                    }
                    if (parsed == null || !parsed.ContainsKey("serverMap"))
                        continue;

                    string subId = (JsonUtil.GetStr(parsed, "id", "") ?? "").Trim();
                    if (string.IsNullOrEmpty(subId))
                        subId = (JsonUtil.GetStr(parsed, "subscriptionId", "") ?? "").Trim();

                    string updateUrl = (JsonUtil.GetStr(parsed, "updateUrl", "") ?? "").Trim();
                    if (string.IsNullOrEmpty(updateUrl))
                        updateUrl = (JsonUtil.GetStr(parsed, "inputUrl", "") ?? "").Trim();

                    string name = (JsonUtil.GetStr(parsed, "name", "") ?? "").Trim();
                    if (string.IsNullOrEmpty(name))
                        name = (JsonUtil.GetStr(parsed, "title", "") ?? "").Trim();

                    string domain = "";
                    if (!string.IsNullOrEmpty(updateUrl))
                    {
                        string stripped = HttpPrefixRe.Replace(updateUrl, "");
                        int slashIdx = stripped.IndexOf('/');
                        domain = (slashIdx >= 0 ? stripped.Substring(0, slashIdx) : stripped).ToLowerInvariant();
                    }

                    HashSet<string> names = new HashSet<string>();
                    HashSet<string> hosts = new HashSet<string>();
                    HashSet<string> creds = new HashSet<string>();
                    CollectServerHints(parsed["serverMap"], names, hosts, creds);

                    string recKey = !string.IsNullOrEmpty(subId) ? subId : (!string.IsNullOrEmpty(domain) ? domain : name);
                    if (string.IsNullOrEmpty(recKey) || (names.Count == 0 && hosts.Count == 0 && creds.Count == 0))
                        break;

                    Dictionary<string, object> existing;
                    bool replace = true;
                    if (records.TryGetValue(recKey, out existing))
                    {
                        HashSet<string> exNames = existing["server_names"] as HashSet<string>;
                        HashSet<string> exHosts = existing["server_hosts"] as HashSet<string>;
                        int exCount = (exNames != null ? exNames.Count : 0) + (exHosts != null ? exHosts.Count : 0);
                        replace = (names.Count + hosts.Count) > exCount;
                    }

                    if (replace)
                    {
                        Dictionary<string, object> rec = new Dictionary<string, object>();
                        rec["id"] = subId;
                        rec["name"] = name;
                        rec["domain"] = domain;
                        rec["server_names"] = names;
                        rec["server_hosts"] = hosts;
                        rec["cred_prefixes"] = creds;
                        records[recKey] = rec;
                    }
                    break;
                }
            }
        }

        public static int ByteIndexOf(byte[] haystack, int haystackLen, byte[] needle, int startIndex)
        {
            int needleLen = needle.Length;
            if (needleLen == 0)
                return startIndex;
            int limit = haystackLen - needleLen;
            if (startIndex < 0 || startIndex > limit)
                return -1;

            byte first = needle[0];
            int idx = startIndex;
            while (idx <= limit)
            {
                idx = Array.IndexOf(haystack, first, idx, limit - idx + 1);
                if (idx == -1)
                    return -1;
                bool match = true;
                for (int j = 1; j < needleLen; j++)
                {
                    if (haystack[idx + j] != needle[j])
                    {
                        match = false;
                        break;
                    }
                }
                if (match)
                    return idx;
                idx++;
            }
            return -1;
        }

        public static MemoryScanResult ScanHappMemoryFull(int pid, List<string> candidateSids)
        {
            Stopwatch sw = Stopwatch.StartNew();
            IntPtr handle = Win32Api.OpenProcess(Win32Api.PROCESS_QUERY_INFORMATION | Win32Api.PROCESS_VM_READ, false, (uint)pid);
            if (!Win32Api.IsValidHandle(handle))
            {
                int err = Marshal.GetLastWin32Error();
                string errRu = string.Format(
                    CultureInfo.InvariantCulture,
                    "Не удалось открыть процесс Happ.exe (PID: {0}). Код ошибки Win32: {1}. Попробуйте запустить утилиту от имени Администратора.",
                    pid, err);
                string errEn = string.Format(
                    CultureInfo.InvariantCulture,
                    "Failed to open Happ.exe process (PID: {0}). Win32 error code: {1}. Try running the utility as Administrator.",
                    pid, err);
                throw CoreError.Attach(new UnauthorizedAccessException(errRu), errRu, errEn);
            }

            MemoryScanResult result = new MemoryScanResult();
            List<KeyValuePair<byte[], string>> knownTargets = new List<KeyValuePair<byte[], string>>();
            if (candidateSids != null)
            {
                for (int i = 0; i < candidateSids.Count; i++)
                {
                    string sidS = (candidateSids[i] ?? "").Trim();
                    if (!string.IsNullOrEmpty(sidS) && !sidS.StartsWith("-", StringComparison.Ordinal))
                    {
                        knownTargets.Add(new KeyValuePair<byte[], string>(Encoding.Unicode.GetBytes("/" + sidS), sidS));
                    }
                }
            }

            ulong addr = 0;
            UIntPtr mbiSize = new UIntPtr((ulong)Marshal.SizeOf(typeof(Win32Api.MEMORY_BASIC_INFORMATION)));
            byte[] reusableBuf = new byte[1024 * 1024];

            try
            {
                AppLogger.Info("Scanner", "Starting single-pass memory scan for PID: " + pid);
                while (addr < Win32Api.MAX_USER_ADDRESS_X64)
                {
                    Win32Api.MEMORY_BASIC_INFORMATION mbi;
                    IntPtr addrPtr = unchecked((IntPtr)(long)addr);
                    UIntPtr qRes = Win32Api.VirtualQueryEx(handle, addrPtr, out mbi, mbiSize);
                    if (qRes == UIntPtr.Zero)
                        break;

                    ulong regionSize = mbi.RegionSize.ToUInt64();
                    if (regionSize == 0)
                        break;

                    if (Win32Api.IsRegionReadable(mbi))
                    {
                        int rSizeInt = (int)regionSize;
                        if (reusableBuf.Length < rSizeInt)
                            reusableBuf = new byte[rSizeInt];

                        UIntPtr nread;
                        if (Win32Api.ReadProcessMemory(handle, addrPtr, reusableBuf, new UIntPtr(regionSize), out nread))
                        {
                            int readLen = (int)nread.ToUInt64();
                            if (readLen > 0)
                            {
                                result.RegionsScanned++;
                                result.BytesScanned += readLen;

                                // 1. Xray JSON outbounds (UTF-16LE primary, UTF-8 fallback)
                                if (ByteIndexOf(reusableBuf, readLen, QueryOutboundsU16, 0) != -1)
                                {
                                    string textU16 = Utf16Ignore.GetString(reusableBuf, 0, readLen);
                                    ExtractOutboundsConfigs(textU16, result.RawConfigs);
                                }
                                else if (ByteIndexOf(reusableBuf, readLen, QueryOutboundsU8, 0) != -1)
                                {
                                    string textU8 = Utf8Ignore.GetString(reusableBuf, 0, readLen);
                                    ExtractOutboundsConfigs(textU8, result.RawConfigs);
                                }

                                // 2. Subscription titles UTF-16LE (<Title>/<sub_id>)
                                bool hasTitleHint = (ByteIndexOf(reusableBuf, readLen, TargetNegU16, 0) != -1);
                                if (!hasTitleHint && knownTargets.Count > 0)
                                {
                                    for (int ti = 0; ti < knownTargets.Count; ti++)
                                    {
                                        if (ByteIndexOf(reusableBuf, readLen, knownTargets[ti].Key, 0) != -1)
                                        {
                                            hasTitleHint = true;
                                            break;
                                        }
                                    }
                                }
                                if (hasTitleHint)
                                {
                                    ExtractSubTitlesFromChunk(reusableBuf, readLen, knownTargets, result.MemSubTitles);
                                }

                                // 3. Tier 0: decrypted subscription objects (serverMap/serverOrder)
                                ExtractSubRecordsFromChunk(reusableBuf, readLen, result.MemSubRecords);
                            }
                        }
                    }

                    ulong nextAddr = addr + regionSize;
                    if (nextAddr <= addr)
                        break;
                    addr = nextAddr;
                }
            }
            finally
            {
                Win32Api.CloseHandle(handle);
            }

            sw.Stop();
            result.ElapsedSec = sw.Elapsed.TotalSeconds;
            AppLogger.Info(
                "Scanner",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Memory scan completed in {0:0.00}s: regions={1}, bytes={2}, configs={3}, sub_titles={4}, sub_records={5}",
                    result.ElapsedSec, result.RegionsScanned, result.BytesScanned,
                    result.RawConfigs.Count, result.MemSubTitles.Count, result.MemSubRecords.Count));
            return result;
        }

        public static List<Dictionary<string, object>> ScanHappMemory(int pid)
        {
            return ScanHappMemoryFull(pid, null).RawConfigs;
        }
    }
}
