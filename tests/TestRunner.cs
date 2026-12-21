using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using HappServerExtractorCore;
using HappServerExtractorUI;

namespace HappServerExtractorTests
{
    public static class TestRunner
    {
        private static int _passed = 0;
        private static int _failed = 0;

        private static void AssertTrue(bool cond, string msg)
        {
            if (!cond)
                throw new Exception("Assertion failed (expected true): " + msg);
        }

        private static void AssertFalse(bool cond, string msg)
        {
            if (cond)
                throw new Exception("Assertion failed (expected false): " + msg);
        }

        private static void AssertEqual<T>(T actual, T expected, string msg)
        {
            if (!EqualityComparer<T>.Default.Equals(actual, expected))
                throw new Exception(string.Format("Assertion failed ({0}): expected <{1}>, actual <{2}>", msg, expected, actual));
        }

        private static void AssertContains(string haystack, string needle, string msg)
        {
            if (haystack == null || !haystack.Contains(needle))
                throw new Exception(string.Format("Assertion failed ({0}): expected '{1}' to contain '{2}'", msg, haystack, needle));
        }

        private static void AssertNotContains(string haystack, string needle, string msg)
        {
            if (haystack != null && haystack.Contains(needle))
                throw new Exception(string.Format("Assertion failed ({0}): expected '{1}' NOT to contain '{2}'", msg, haystack, needle));
        }

        private static string CreateTempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "HappPortableTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void SafeDeleteDir(string dir)
        {
            try
            {
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
            catch { }
        }

        private static void RunTest(string name, Action testAction)
        {
            try
            {
                testAction();
                _passed++;
                Console.WriteLine("  [PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("  [FAIL] " + name + " -> " + ex.Message);
            }
        }

        // 1. Parallel log update without last_sid race
        private static void TestParallelLogUpdateNoLastSidRace()
        {
            string[] lines = new string[]
            {
                "[01.10.2026 10:00:00] Subscription #-100000099 starting update from: https://svortex.example/sublink/OLDTOKEN",
                "[01.10.2026 10:00:00] [UPDATE][INFO] Vortex | TG: @vortx fetching subscription from svortex.example",
                "[01.10.2026 10:00:01] Subscription #-100000099 updated successfully: 74 servers imported/updated",
                "[19.12.2026 06:57:50] Subscription #-100000002 starting update from: https://svortex.example/sublink/SYNTH1",
                "[19.12.2026 06:57:50] Subscription #-100000001 starting update from: https://nordic-vpn.example/sub?id=SYNTH2",
                "[19.12.2026 06:57:50] [UPDATE][INFO] Vortex | TG: @vortx fetching subscription from svortex.example",
                "[19.12.2026 06:57:50] [UPDATE][INFO] Nordic VPN fetching subscription from nordic-vpn.example",
                "[19.12.2026 06:57:51] Subscription #-100000001 updated successfully: 48 servers imported/updated",
                "[19.12.2026 06:57:51] Subscription #-100000002 updated successfully: 47 servers imported/updated",
                "[19.12.2026 06:57:52] Subscription #999999 starting update from: vless://00000000-0000-0000-0000-000000000000@example.com:443",
                "[19.12.2026 06:57:52] Subscription #999999 updated successfully: 1 servers imported/updated",
                "[10.10.2026 12:00:00] Subscription #200000001 starting update",
                "[10.10.2026 12:00:00] [UPDATE][INFO] CloudHub fetching subscription from <hidden>",
                "[10.10.2026 12:00:01] Subscription #200000001 updated successfully: 34 servers imported/updated"
            };
            string tmp = Path.GetTempFileName();
            try
            {
                File.WriteAllLines(tmp, lines, new UTF8Encoding(false));
                List<Dictionary<string, object>> list = SubscriptionMatcher.ParseSubscriptionsFromLog(tmp);
                Dictionary<string, Dictionary<string, object>> subs = new Dictionary<string, Dictionary<string, object>>();
                for (int i = 0; i < list.Count; i++)
                    subs[JsonUtil.GetStr(list[i], "id", "")] = list[i];

                AssertEqual(JsonUtil.GetStr(subs["-100000002"], "name", ""), "Vortex | TG: @vortx", "vortex name");
                AssertEqual(JsonUtil.GetStr(subs["-100000002"], "domain", ""), "svortex.example", "vortex domain");
                AssertEqual(JsonUtil.GetInt(subs["-100000002"], "count", 0), 47, "vortex count");
                AssertEqual(JsonUtil.GetStr(subs["-100000001"], "name", ""), "Nordic VPN", "nordic name");
                AssertEqual(JsonUtil.GetStr(subs["-100000001"], "domain", ""), "nordic-vpn.example", "nordic domain");
                AssertEqual(JsonUtil.GetInt(subs["-100000001"], "count", 0), 48, "nordic count");
                AssertEqual(JsonUtil.GetStr(subs["200000001"], "name", ""), "CloudHub", "hidden sub name");
                AssertFalse(subs.ContainsKey("999999"), "single vless:// must be ignored");
                AssertTrue(JsonUtil.GetBool(subs["-100000002"], "is_recent", false), "recent sub");
                AssertFalse(JsonUtil.GetBool(subs["-100000099"], "is_recent", true), "stale sub");
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }

        // 2. Brand tokens extraction
        private static void TestBrandTokensExtraction()
        {
            HashSet<string> vortex = SubscriptionMatcher.ExtractBrandTokens("Vortex | TG: @vortx", "svortex.example");
            AssertTrue(vortex.Contains("vortex"), "vortex token");
            AssertTrue(vortex.Contains("vortx"), "vortx token");

            HashSet<string> nordic = SubscriptionMatcher.ExtractBrandTokens("Nordic VPN", "nordic-vpn.example");
            AssertTrue(nordic.Contains("nordic"), "nordic token");

            HashSet<string> aur = SubscriptionMatcher.ExtractBrandTokens("🌺 AURΞMIDA VPN", "xskx.auremida.example");
            AssertFalse(aur.Contains("mida"), "no broken mida token");
            AssertTrue(aur.Contains("auremida"), "auremida token");

            HashSet<string> lab = SubscriptionMatcher.ExtractBrandTokens("Lab VPN", "regx.lab-studio.example");
            AssertFalse(lab.Contains("tudio"), "no broken tudio token");
            AssertTrue(lab.Contains("studio"), "studio token");
        }

        private static Dictionary<string, object> MakeSynthServer(string name, string addr, string sni, string uuid)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["name"] = name;
            d["address"] = addr;
            d["sni"] = sni;
            d["uuid"] = uuid;
            return d;
        }

        // 3. Pure count matching (no brand tokens, 48 vs 47)
        private static void TestPureCountMatchingNoBrandTokens()
        {
            string[] lines = new string[]
            {
                "[19.12.2026 06:57:50] Subscription #-100000002 starting update from: https://sub-a.example.org/x",
                "[19.12.2026 06:57:50] Subscription #-100000001 starting update from: https://sub-b.example.org/y",
                "[19.12.2026 06:57:50] [UPDATE][INFO] Sub Alpha fetching subscription from sub-a.example.org",
                "[19.12.2026 06:57:50] [UPDATE][INFO] Sub Beta fetching subscription from sub-b.example.org",
                "[19.12.2026 06:57:51] Subscription #-100000001 updated successfully: 48 servers imported/updated",
                "[19.12.2026 06:57:51] Subscription #-100000002 updated successfully: 47 servers imported/updated"
            };
            string tmp = Path.GetTempFileName();
            try
            {
                File.WriteAllLines(tmp, lines, new UTF8Encoding(false));
                List<Dictionary<string, object>> all = new List<Dictionary<string, object>>();
                for (int i = 0; i < 48; i++)
                    all.Add(MakeSynthServer("A" + i, "n" + i + ".neutral1.test", "", "1111aaaa-0000-0000-0000-000000000001"));
                for (int i = 0; i < 47; i++)
                    all.Add(MakeSynthServer("B" + i, "n" + i + ".neutral2.test", "", "2222bbbb-0000-0000-0000-000000000002"));

                Dictionary<string, string> memTitles = new Dictionary<string, string>();
                memTitles["-100000001"] = "Sub Beta";
                memTitles["-100000002"] = "Sub Alpha";

                Dictionary<string, Dictionary<string, object>> summary = SubscriptionMatcher.ClassifyServersBySubscription(
                    all, null, memTitles, new Dictionary<string, Dictionary<string, object>>(), tmp);

                AssertEqual(JsonUtil.GetStr(summary["Sub Beta"], "id", ""), "-100000001", "Sub Beta id");
                AssertEqual(JsonUtil.GetInt(summary["Sub Beta"], "server_count", 0), 48, "Sub Beta count");
                AssertEqual(JsonUtil.GetStr(summary["Sub Alpha"], "id", ""), "-100000002", "Sub Alpha id");
                AssertEqual(JsonUtil.GetInt(summary["Sub Alpha"], "server_count", 0), 47, "Sub Alpha count");
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }

        // 4. DP 1-to-1 assignment with stale subs (no swap)
        private static void TestDpAssignmentNoSwapWithStaleSubs()
        {
            string[] lines = new string[]
            {
                "[01.10.2026 01:00:00] Subscription #-100000099 starting update from: https://svortex.example/sublink/OLD",
                "[01.10.2026 01:00:00] [UPDATE][INFO] Vortex | TG: @vortx fetching subscription from svortex.example",
                "[01.10.2026 01:00:01] Subscription #-100000099 updated successfully: 48 servers imported/updated",
                "[05.10.2026 01:00:00] Subscription #100000004 starting update from: https://regx.lab-studio.example/OLD",
                "[05.10.2026 01:00:00] [UPDATE][INFO] Lab VPN fetching subscription from regx.lab-studio.example",
                "[05.10.2026 01:00:01] Subscription #100000004 updated successfully: 47 servers imported/updated",
                "[19.12.2026 06:57:50] Subscription #-100000001 starting update from: https://nordic-vpn.example/sub?id=SYNTH2",
                "[19.12.2026 06:57:50] Subscription #-100000002 starting update from: https://svortex.example/sublink/SYNTH1",
                "[19.12.2026 06:57:50] [UPDATE][INFO] Nordic VPN fetching subscription from nordic-vpn.example",
                "[19.12.2026 06:57:50] [UPDATE][INFO] Vortex | TG: @vortx fetching subscription from svortex.example",
                "[19.12.2026 06:57:51] Subscription #-100000001 updated successfully: 48 servers imported/updated",
                "[19.12.2026 06:57:51] Subscription #-100000002 updated successfully: 47 servers imported/updated"
            };
            string tmp = Path.GetTempFileName();
            try
            {
                File.WriteAllLines(tmp, lines, new UTF8Encoding(false));
                List<Dictionary<string, object>> all = new List<Dictionary<string, object>>();
                for (int i = 0; i < 48; i++)
                    all.Add(MakeSynthServer("Node N" + i, "n" + i + ".example-node.test", "cdn.example-node.test", "11111111-aaaa-bbbb-cccc-000000000001"));
                for (int i = 0; i < 47; i++)
                    all.Add(MakeSynthServer("Node V" + i, "de" + i + ".api-vortex.test", "de" + i + ".wvortex.test", "22222222-aaaa-bbbb-cccc-000000000002"));

                Dictionary<string, string> memTitles = new Dictionary<string, string>();
                memTitles["-100000001"] = "Nordic VPN";
                memTitles["-100000002"] = "Vortex | TG: @vortx";

                Dictionary<string, Dictionary<string, object>> summary = SubscriptionMatcher.ClassifyServersBySubscription(
                    all, null, memTitles, new Dictionary<string, Dictionary<string, object>>(), tmp);

                AssertEqual(JsonUtil.GetStr(summary["Nordic VPN"], "id", ""), "-100000001", "Nordic id");
                AssertEqual(JsonUtil.GetInt(summary["Nordic VPN"], "server_count", 0), 48, "Nordic count");
                AssertEqual(JsonUtil.GetStr(summary["Vortex | TG: @vortx"], "id", ""), "-100000002", "Vortex id");
                AssertEqual(JsonUtil.GetInt(summary["Vortex | TG: @vortx"], "server_count", 0), 47, "Vortex count");

                List<Dictionary<string, object>> nordicList = summary["Nordic VPN"]["servers"] as List<Dictionary<string, object>>;
                for (int i = 0; i < nordicList.Count; i++)
                    AssertTrue(JsonUtil.GetStr(nordicList[i], "address", "").EndsWith("example-node.test"), "Nordic domain intact");

                List<Dictionary<string, object>> vortexList = summary["Vortex | TG: @vortx"]["servers"] as List<Dictionary<string, object>>;
                for (int i = 0; i < vortexList.Count; i++)
                    AssertTrue(JsonUtil.GetStr(vortexList[i], "address", "").EndsWith("api-vortex.test"), "Vortex domain intact");
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }

        // 5. No loss on duplicate display titles
        private static void TestNoLossOnDuplicateDisplayTitles()
        {
            List<Dictionary<string, object>> servers = new List<Dictionary<string, object>>();
            for (int i = 0; i < 5; i++)
                servers.Add(MakeSynthServer("A" + i, "edge.shared-host.example", "", "aaaaaaaa-0000-0000-0000-000000000001"));
            for (int i = 0; i < 4; i++)
                servers.Add(MakeSynthServer("B" + i, "edge.shared-host.example", "", "bbbbbbbb-0000-0000-0000-000000000002"));

            Dictionary<string, Dictionary<string, object>> summary = SubscriptionMatcher.ClassifyServersBySubscription(
                servers,
                null,
                new Dictionary<string, string>(),
                new Dictionary<string, Dictionary<string, object>>(),
                Path.Combine(Path.GetTempPath(), "__missing_happ_log_" + Guid.NewGuid().ToString("N") + ".txt"));

            int total = 0;
            foreach (Dictionary<string, object> info in summary.Values)
                total += JsonUtil.GetInt(info, "server_count", 0);
            AssertEqual(total, 9, "total servers preserved");
            AssertEqual(summary.Count, 2, "two distinct keys");
        }

        // 6. Tier 0 serverMap priority (and binary chunk extraction)
        private static void TestTier0ServerMapPriority()
        {
            string[] lines = new string[]
            {
                "[19.12.2026 06:57:50] Subscription #-11111111 starting update from: https://alpha.example.org/sub",
                "[19.12.2026 06:57:50] [UPDATE][INFO] AlphaVPN fetching subscription from alpha.example.org",
                "[19.12.2026 06:57:51] Subscription #-11111111 updated successfully: 10 servers imported/updated",
                "[19.12.2026 06:57:50] Subscription #-22222222 starting update from: https://beta.example.org/sub",
                "[19.12.2026 06:57:50] [UPDATE][INFO] BetaVPN fetching subscription from beta.example.org",
                "[19.12.2026 06:57:51] Subscription #-22222222 updated successfully: 10 servers imported/updated"
            };
            string tmp = Path.GetTempFileName();
            try
            {
                File.WriteAllLines(tmp, lines, new UTF8Encoding(false));
                List<Dictionary<string, object>> srvs = new List<Dictionary<string, object>>();
                for (int i = 0; i < 3; i++)
                    srvs.Add(MakeSynthServer("Alpha Special Node", "h1.unrelated.net", "", "cccc1111-0000-0000-0000-000000000001"));

                // Verify binary extraction of serverMap record from chunk too
                string memJson = "GARBAGE{\"id\":\"-11111111\",\"name\":\"AlphaVPN\",\"updateUrl\":\"https://alpha.example.org/sub\",\"serverMap\":{\"s1\":{\"name\":\"Alpha Special Node\",\"address\":\"h1.unrelated.net\",\"uuid\":\"cccc1111-0000-0000-0000-000000000001\"}}}TAIL";
                byte[] chunk = Encoding.UTF8.GetBytes(memJson);
                Dictionary<string, Dictionary<string, object>> memRecords = new Dictionary<string, Dictionary<string, object>>();
                MemoryScanner.ExtractSubRecordsFromChunk(chunk, chunk.Length, memRecords);
                AssertTrue(memRecords.ContainsKey("-11111111"), "serverMap extracted from chunk");

                Dictionary<string, Dictionary<string, object>> summary = SubscriptionMatcher.ClassifyServersBySubscription(
                    srvs, null, new Dictionary<string, string>(), memRecords, tmp);
                AssertTrue(summary.ContainsKey("AlphaVPN"), "AlphaVPN matched");
                AssertContains(JsonUtil.GetStr(summary["AlphaVPN"], "match_reason", ""), "serverMap", "serverMap reason");
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }

        // 7. Log title not overwritten by corrupted mem title
        private static void TestLogTitleNotOverwrittenByCorruptedMemTitle()
        {
            string[] lines = new string[]
            {
                "[20.12.2026 20:00:00] Subscription #-100000002 starting update from: https://svortex.example/sublink/SYNTH1",
                "[20.12.2026 20:00:00] [UPDATE][INFO] Vortex | TG: @vortx fetching subscription from svortex.example",
                "[20.12.2026 20:00:01] Subscription #-100000002 updated successfully: 47 servers imported/updated"
            };
            string tmp = Path.GetTempFileName();
            try
            {
                File.WriteAllLines(tmp, lines, new UTF8Encoding(false));
                List<Dictionary<string, object>> srvs = new List<Dictionary<string, object>>();
                for (int i = 0; i < 47; i++)
                    srvs.Add(MakeSynthServer("Node " + i, "n" + i + ".api-vortex.test", "", "2222bbbb-0000-0000-0000-000000000002"));

                string corruptedTitle = "\u35E5\u3F14\u86BC\u3F12\uD794\u3F10| TG: @vortx";
                Dictionary<string, string> memTitles = new Dictionary<string, string>();
                memTitles["-100000002"] = corruptedTitle;

                Dictionary<string, Dictionary<string, object>> summary = SubscriptionMatcher.ClassifyServersBySubscription(
                    srvs, null, memTitles, new Dictionary<string, Dictionary<string, object>>(), tmp);

                AssertTrue(summary.ContainsKey("Vortex | TG: @vortx"), "clean log title preserved");
                AssertFalse(summary.ContainsKey(corruptedTitle), "corrupted title rejected");
                AssertTrue(JsonUtil.GetBool(summary["Vortex | TG: @vortx"], "in_memory", false), "in_memory flag kept");
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }

        // 8. String-aware JSON extractor with braces in remarks
        private static void TestExtractJsonWithBracesInRemarks()
        {
            Dictionary<string, object> outbound = new Dictionary<string, object>();
            outbound["tag"] = "proxy";
            outbound["protocol"] = "vless";
            Dictionary<string, object> st = new Dictionary<string, object>();
            st["vnext"] = new List<object>();
            outbound["settings"] = st;

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["remarks"] = "Node {DE} \"fast\" [v2]";
            payload["outbounds"] = new List<object> { outbound };

            string raw = "GARBAGE" + JsonUtil.Stringify(payload, false) + "TRAILING";
            int sb = raw.IndexOf('{');
            int endPos;
            string jStr;
            AssertTrue(MemoryScanner.ExtractJsonObject(raw, sb, 120000, out endPos, out jStr), "ExtractJsonObject succeeds");
            Dictionary<string, object> parsed = JsonUtil.ParseDict(jStr);
            AssertEqual(JsonUtil.GetStr(parsed, "remarks", ""), "Node {DE} \"fast\" [v2]", "remarks preserved");

            List<Dictionary<string, object>> found = new List<Dictionary<string, object>>();
            MemoryScanner.ExtractOutboundsConfigs(raw, found);
            AssertEqual(found.Count, 1, "one config found");
            AssertEqual(JsonUtil.GetStr(found[0], "remarks", ""), "Node {DE} \"fast\" [v2]", "outbounds remarks");
        }

        // 9. Float32/CJK mojibake protection
        private static void TestExtractSubTitlesIgnoresFloat32CjkMojibake()
        {
            uint[] words = new uint[] { 0x3F1435E5u, 0x3F1286BCu, 0x3F10D794u, 0x3F1435E5u, 0x3F1286BCu, 0x3F10D794u };
            byte[] floatGarbage = new byte[words.Length * 4];
            for (int i = 0; i < words.Length; i++)
            {
                byte[] wb = BitConverter.GetBytes(words[i]);
                Buffer.BlockCopy(wb, 0, floatGarbage, i * 4, 4);
            }

            // 1. Truncated title after float32 garbage -> cleans to "TG: @vortx"
            byte[] truncSuffix = Encoding.Unicode.GetBytes("| TG: @vortx/-100000002\0");
            byte[] chunkTrunc = new byte[floatGarbage.Length + truncSuffix.Length];
            Buffer.BlockCopy(floatGarbage, 0, chunkTrunc, 0, floatGarbage.Length);
            Buffer.BlockCopy(truncSuffix, 0, chunkTrunc, floatGarbage.Length, truncSuffix.Length);

            Dictionary<string, string> foundTrunc = new Dictionary<string, string>();
            MemoryScanner.ExtractSubTitlesFromChunk(chunkTrunc, chunkTrunc.Length, null, foundTrunc);
            AssertTrue(foundTrunc.ContainsKey("-100000002"), "sid found in trunc chunk");
            AssertEqual(foundTrunc["-100000002"], "TG: @vortx", "cleaned trunc title");
            AssertFalse(MemoryScanner.HasSuspiciousMojibake(foundTrunc["-100000002"]), "no mojibake");

            // 2. Full title + emoji titles in same chunk
            using (MemoryStream ms = new MemoryStream())
            {
                ms.Write(chunkTrunc, 0, chunkTrunc.Length);
                ms.Write(new byte[] { 0, 0 }, 0, 2);
                ms.Write(floatGarbage, 0, floatGarbage.Length);
                byte[] b1 = Encoding.Unicode.GetBytes("Vortex | TG: @vortx/-100000002\0");
                byte[] b2 = Encoding.Unicode.GetBytes("🟢 CloudHub/-100000006\0");
                byte[] b3 = Encoding.Unicode.GetBytes("🌺 AURΞMIDA VPN/-100000005\0");
                byte[] b4 = Encoding.Unicode.GetBytes("♾️SampleVPN/-100000007\0");
                ms.Write(b1, 0, b1.Length);
                ms.Write(b2, 0, b2.Length);
                ms.Write(b3, 0, b3.Length);
                ms.Write(b4, 0, b4.Length);
                byte[] chunkFull = ms.ToArray();

                Dictionary<string, string> foundFull = new Dictionary<string, string>();
                MemoryScanner.ExtractSubTitlesFromChunk(chunkFull, chunkFull.Length, null, foundFull);
                AssertEqual(foundFull["-100000002"], "Vortex | TG: @vortx", "Vortex full");
                AssertEqual(foundFull["-100000006"], "🟢 CloudHub", "CloudHub emoji");
                AssertEqual(foundFull["-100000005"], "🌺 AURΞMIDA VPN", "AUREMIDA emoji+greek");
                AssertEqual(foundFull["-100000007"], "♾️SampleVPN", "SampleVPN emoji");
            }

            // 3. PickBetterTitle prefers clean title over longer mojibake
            string corrupted = "\u35E5\u3F14\u35E5\u3F14\u86BC\u3F12\uD794\u3F10| TG: @vortx";
            AssertTrue(MemoryScanner.HasSuspiciousMojibake(corrupted), "mojibake detected");
            AssertEqual(MemoryScanner.PickBetterTitle(corrupted, "Vortex | TG: @vortx"), "Vortex | TG: @vortx", "pick clean over corrupted");
            AssertEqual(MemoryScanner.PickBetterTitle("Vortex | TG: @vortx", corrupted), "Vortex | TG: @vortx", "keep clean over corrupted");
        }

        // 10. Normalizer 6 protocols, filters, and URI builders
        private static void TestNormalizerProtocolsAndFilters()
        {
            string rawJson = @"
[
  { ""remarks"": ""Local SOCKS"", ""outbounds"": [{""tag"": ""proxy"", ""protocol"": ""socks"", ""settings"": {""address"": ""127.0.0.1"", ""port"": 10808}}] },
  { ""remarks"": ""Broken VLESS"", ""outbounds"": [{""tag"": ""proxy"", ""protocol"": ""vless"", ""settings"": {""vnext"": []}}] },
  {
    ""remarks"": ""DE gRPC"",
    ""outbounds"": [{
      ""tag"": ""proxy"",
      ""protocol"": ""vless"",
      ""settings"": {""vnext"": [{""address"": ""de.example.com"", ""port"": 8443, ""users"": [{""id"": ""00000000-0000-0000-0000-000000000001"", ""flow"": ""xtls-rprx-vision""}]}]},
      ""streamSettings"": {
        ""network"": ""grpc"",
        ""security"": ""reality"",
        ""realitySettings"": {""serverName"": ""sni.example.com"", ""publicKey"": ""TEST_PBK"", ""shortId"": ""abcd"", ""fingerprint"": ""chrome""},
        ""grpcSettings"": {""serviceName"": ""grpc-svc"", ""multiMode"": true}
      }
    }]
  },
  {
    ""remarks"": ""NL WS"",
    ""outbounds"": [{
      ""tag"": ""proxy"",
      ""protocol"": ""vless"",
      ""settings"": {""vnext"": [{""address"": ""2001:db8::1"", ""port"": 443, ""users"": [{""id"": ""00000000-0000-0000-0000-000000000002""}]}]},
      ""streamSettings"": {
        ""network"": ""ws"",
        ""security"": ""tls"",
        ""tlsSettings"": {""serverName"": ""ws.example.com"", ""allowInsecure"": true, ""alpn"": [""h2"", ""http/1.1""]},
        ""wsSettings"": {""path"": ""/ws"", ""headers"": {""Host"": ""ws.example.com""}}
      }
    }]
  },
  {
    ""remarks"": ""FI Trojan"",
    ""outbounds"": [{
      ""tag"": ""proxy"",
      ""protocol"": ""trojan"",
      ""settings"": {""servers"": [{""address"": ""fi.example.com"", ""port"": 443, ""password"": ""SYNTH_PASSWORD""}]},
      ""streamSettings"": {""network"": ""tcp"", ""security"": ""tls"", ""tlsSettings"": {""serverName"": ""fi.example.com""}}
    }]
  },
  {
    ""remarks"": ""SE SS"",
    ""outbounds"": [{
      ""tag"": ""proxy"",
      ""protocol"": ""shadowsocks"",
      ""settings"": {""servers"": [{""address"": ""se.example.com"", ""port"": 8388, ""method"": ""aes-256-gcm"", ""password"": ""SYNTH_SS_PASS""}]}
    }]
  },
  {
    ""remarks"": ""LV Hy2"",
    ""outbounds"": [{
      ""tag"": ""proxy"",
      ""protocol"": ""hysteria2"",
      ""settings"": {""address"": ""lv.example.com"", ""port"": 6443, ""password"": ""SYNTH_HY_PASS""},
      ""streamSettings"": {
        ""network"": ""udp"",
        ""security"": ""tls"",
        ""tlsSettings"": {""serverName"": ""lv.example.com"", ""allowInsecure"": false},
        ""hysteria2Settings"": {""obfs"": {""type"": ""salamander"", ""password"": ""OBFS_PASS""}}
      }
    }]
  }
]";
            IList parsedList = (IList)JsonUtil.Parse(rawJson);
            List<Dictionary<string, object>> rawConfigs = new List<Dictionary<string, object>>();
            for (int i = 0; i < parsedList.Count; i++)
                rawConfigs.Add((Dictionary<string, object>)parsedList[i]);

            List<Dictionary<string, object>> srvs = Normalizer.NormalizeAndDeduplicate(rawConfigs);
            AssertEqual(srvs.Count, 5, "5 valid servers");

            Dictionary<string, Dictionary<string, object>> byName = new Dictionary<string, Dictionary<string, object>>();
            for (int i = 0; i < srvs.Count; i++)
                byName[JsonUtil.GetStr(srvs[i], "name", "")] = srvs[i];

            AssertEqual(JsonUtil.GetStr(byName["DE gRPC"], "flow", "x"), "", "flow cleared on gRPC");
            AssertTrue(JsonUtil.GetBool(byName["DE gRPC"], "grpc_multi_mode", false), "grpc multiMode");
            AssertEqual(JsonUtil.GetStr(byName["NL WS"], "ws_path", ""), "/ws", "ws path");
            AssertEqual(JsonUtil.GetStr(byName["NL WS"], "ws_host", ""), "ws.example.com", "ws host");
            AssertTrue(JsonUtil.GetBool(byName["NL WS"], "allow_insecure", false), "allowInsecure");
            AssertEqual(JsonUtil.GetStr(byName["FI Trojan"], "password", ""), "SYNTH_PASSWORD", "trojan password");
            AssertEqual(JsonUtil.GetStr(byName["SE SS"], "method", ""), "aes-256-gcm", "ss method");
            AssertEqual(JsonUtil.GetStr(byName["LV Hy2"], "obfs", ""), "salamander", "hy2 obfs");

            string vGrpc = Exporter.BuildVlessUri(byName["DE gRPC"]);
            AssertContains(vGrpc, "encryption=none", "vless encryption");
            AssertNotContains(vGrpc, "flow=", "no flow on gRPC");
            AssertContains(vGrpc, "mode=multi", "grpc mode=multi");

            string vWs = Exporter.BuildVlessUri(byName["NL WS"]);
            AssertContains(vWs, "@[2001:db8::1]:443?", "IPv6 brackets");
            AssertContains(vWs, "host=ws.example.com", "ws host");
            AssertContains(vWs, "allowInsecure=1", "allowInsecure=1");

            string tUri = Exporter.BuildTrojanUri(byName["FI Trojan"]);
            AssertTrue(tUri.StartsWith("trojan://SYNTH_PASSWORD@fi.example.com:443?"), "trojan uri");

            string ssUri = Exporter.BuildShadowsocksUri(byName["SE SS"]);
            AssertTrue(ssUri.StartsWith("ss://"), "ss uri");
            string encPart = ssUri.Substring(5).Split('@')[0].Replace('-', '+').Replace('_', '/');
            int pad = (4 - (encPart.Length % 4)) % 4;
            string decSs = Encoding.UTF8.GetString(Convert.FromBase64String(encPart + new string('=', pad)));
            AssertEqual(decSs, "aes-256-gcm:SYNTH_SS_PASS", "SIP002 decoded");

            string hyUri = Exporter.BuildHysteriaUri(byName["LV Hy2"]);
            AssertContains(hyUri, "insecure=0", "hy2 insecure=0");
            AssertContains(hyUri, "obfs=salamander", "hy2 obfs");

            Dictionary<string, object> vmessSrv = new Dictionary<string, object>();
            vmessSrv["name"] = "Test VMess";
            vmessSrv["protocol"] = "vmess";
            vmessSrv["address"] = "vm.example.com";
            vmessSrv["port"] = 443;
            vmessSrv["uuid"] = "00000000-0000-0000-0000-000000000003";
            vmessSrv["network"] = "ws";
            vmessSrv["security"] = "tls";
            vmessSrv["ws_path"] = "/v";
            vmessSrv["ws_host"] = "vm.example.com";
            vmessSrv["sni"] = "vm.example.com";
            vmessSrv["fingerprint"] = "chrome";

            string stat;
            string vmessUri = Exporter.BuildServerUri(vmessSrv, out stat);
            AssertEqual(stat, "VMess WS", "vmess stat");
            string vmJsonStr = Encoding.UTF8.GetString(Convert.FromBase64String(vmessUri.Substring("vmess://".Length)));
            Dictionary<string, object> vmJson = JsonUtil.ParseDict(vmJsonStr);
            AssertEqual(JsonUtil.GetStr(vmJson, "ps", ""), "Test VMess", "vmess ps");
            AssertEqual(JsonUtil.GetStr(vmJson, "path", ""), "/v", "vmess path");
        }

        // 11. Export quick vs full and All filename
        private static void TestExportQuickVsFullAndAllFilename()
        {
            Dictionary<string, object> s = new Dictionary<string, object>();
            s["id"] = "k1";
            s["name"] = "Node 1";
            s["subscription"] = "Nordic VPN";
            s["protocol"] = "vless";
            s["address"] = "node1.example.com";
            s["port"] = 443;
            s["uuid"] = "00000000-0000-0000-0000-000000000009";
            s["flow"] = "";
            s["network"] = "tcp";
            s["security"] = "none";
            s["is_reality"] = false;
            s["sni"] = "";
            s["publicKey"] = "";
            s["shortId"] = "";
            s["fingerprint"] = "chrome";

            List<Dictionary<string, object>> srvs = new List<Dictionary<string, object>> { s };
            Dictionary<string, object> settings = Storage.CreateDefaultSettings();
            string tmp = CreateTempDir();
            try
            {
                ExportResult q = Exporter.ExportServers(srvs, tmp, settings, "Все подписки (All)", false);
                AssertEqual(q.Links.Count, 1, "quick links count");
                AssertNotContains(q.Links[0], "flow=", "no flow on security=none");
                AssertTrue(q.SavedFiles.ContainsKey("txt"), "txt saved");
                AssertFalse(q.SavedFiles.ContainsKey("json"), "no json in quick");
                AssertFalse(q.SavedFiles.ContainsKey("csv"), "no csv in quick");
                AssertFalse(q.SavedFiles.ContainsKey("sub_txt"), "no sub_txt for All");
                AssertEqual(Directory.GetFiles(tmp).Length, 1, "only happ_servers.txt");

                ExportResult f = Exporter.ExportServers(srvs, tmp, settings, "Все подписки (All)", true);
                AssertTrue(f.SavedFiles.ContainsKey("txt"), "full txt");
                AssertTrue(f.SavedFiles.ContainsKey("json"), "full json");
                AssertTrue(f.SavedFiles.ContainsKey("csv"), "full csv");
                AssertFalse(f.SavedFiles.ContainsKey("sub_txt"), "no sub_txt for All in full");
                Dictionary<string, object> jData = JsonUtil.ParseDict(File.ReadAllText(f.SavedFiles["json"], Encoding.UTF8));
                AssertContains(JsonUtil.GetStr(JsonUtil.GetDict(jData, "metadata"), "extractor", ""), AppInfo.Version, "version in json metadata");

                ExportResult sub = Exporter.ExportServers(srvs, tmp, settings, "Nordic VPN", false);
                AssertTrue(sub.SavedFiles.ContainsKey("sub_txt"), "sub_txt created for named sub");
                AssertTrue(File.Exists(sub.SavedFiles["sub_txt"]), "sub_txt exists on disk");
            }
            finally
            {
                SafeDeleteDir(tmp);
            }
        }

        // 12. Native x64 Win32 clipboard copy & clear
        private static void TestNativeWin32ClipboardWorksWithoutFallback()
        {
            string previous = Win32Api.ReadClipboardText();
            string sentinel = "HappServerExtractor_Portable_Win32_Clipboard_Test_✓";
            try
            {
                bool ok = Win32Api.CopyViaWin32(sentinel);
                AssertTrue(ok, "Win32 clipboard copy returns true on x64");
                string actual = Win32Api.ReadClipboardText();
                AssertEqual(actual, sentinel, "clipboard text roundtrip");

                bool cleared = Win32Api.ClearClipboard();
                AssertTrue(cleared, "Win32 ClearClipboard returns true");
                AssertEqual(Win32Api.ReadClipboardText(), (string)null, "clipboard empty after clear");
            }
            finally
            {
                if (previous != null)
                    Win32Api.CopyViaWin32(previous);
            }
        }

        // 13. TCP & QUIC UDP loopback ping + batch
        private static void TestTcpAndQuicUdpLoopbackPing()
        {
            TcpListener tcpSrv = new TcpListener(IPAddress.Loopback, 0);
            tcpSrv.Start();
            int tcpPort = ((IPEndPoint)tcpSrv.LocalEndpoint).Port;
            ManualResetEvent stopEv = new ManualResetEvent(false);

            Thread tTcp = new Thread(new ThreadStart(delegate
            {
                while (!stopEv.WaitOne(0))
                {
                    try
                    {
                        if (tcpSrv.Pending())
                        {
                            using (TcpClient c = tcpSrv.AcceptTcpClient()) { }
                        }
                        else
                        {
                            Thread.Sleep(10);
                        }
                    }
                    catch { break; }
                }
            }));
            tTcp.IsBackground = true;
            tTcp.Start();

            Socket udpSrv = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            udpSrv.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            udpSrv.ReceiveTimeout = 200;
            int udpPort = ((IPEndPoint)udpSrv.LocalEndPoint).Port;

            Thread tUdp = new Thread(new ThreadStart(delegate
            {
                byte[] buf = new byte[2048];
                byte[] resp = new byte[] { 0x80, 0x00, 0x00, 0x00, 0x00, 0x00 };
                while (!stopEv.WaitOne(0))
                {
                    try
                    {
                        EndPoint peer = new IPEndPoint(IPAddress.Any, 0);
                        int n = udpSrv.ReceiveFrom(buf, ref peer);
                        if (n > 0)
                            udpSrv.SendTo(resp, peer);
                    }
                    catch (SocketException se)
                    {
                        if (se.SocketErrorCode == SocketError.TimedOut) continue;
                        break;
                    }
                    catch { break; }
                }
            }));
            tUdp.IsBackground = true;
            tUdp.Start();

            Socket closedSock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            closedSock.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            int closedPort = ((IPEndPoint)closedSock.LocalEndPoint).Port;
            closedSock.Close();

            try
            {
                Dictionary<string, object> rTcp = Pinger.PingTcp("127.0.0.1", tcpPort, 1.0);
                AssertTrue(JsonUtil.GetBool(rTcp, "alive", false), "tcp alive");
                AssertEqual(JsonUtil.GetStr(rTcp, "status", ""), "ok", "tcp status ok");
                AssertEqual(JsonUtil.GetStr(rTcp, "method", ""), "tcp", "tcp method");
                AssertTrue(JsonUtil.GetInt(rTcp, "rtt_ms", 0) >= 1, "tcp rtt >= 1");

                Dictionary<string, object> rUdp = Pinger.PingQuicUdp("127.0.0.1", udpPort, 1.0);
                AssertTrue(JsonUtil.GetBool(rUdp, "alive", false), "quic alive");
                AssertEqual(JsonUtil.GetStr(rUdp, "status", ""), "ok", "quic status ok");
                AssertEqual(JsonUtil.GetStr(rUdp, "method", ""), "quic", "quic method");
                AssertTrue(JsonUtil.GetInt(rUdp, "rtt_ms", 0) >= 1, "quic rtt >= 1");

                Dictionary<string, object> rDead = Pinger.PingTcp("127.0.0.1", closedPort, 0.5);
                AssertFalse(JsonUtil.GetBool(rDead, "alive", true), "closed port dead");

                Dictionary<string, object> s0 = new Dictionary<string, object>();
                s0["protocol"] = "vless"; s0["address"] = "127.0.0.1"; s0["port"] = tcpPort;
                Dictionary<string, object> s1 = new Dictionary<string, object>();
                s1["protocol"] = "hysteria2"; s1["address"] = "127.0.0.1"; s1["port"] = udpPort;
                Dictionary<string, object> s2 = new Dictionary<string, object>();
                s2["protocol"] = "vless"; s2["address"] = "127.0.0.1"; s2["port"] = closedPort;

                List<KeyValuePair<int, Dictionary<string, object>>> batchInput = new List<KeyValuePair<int, Dictionary<string, object>>>();
                batchInput.Add(new KeyValuePair<int, Dictionary<string, object>>(0, s0));
                batchInput.Add(new KeyValuePair<int, Dictionary<string, object>>(1, s1));
                batchInput.Add(new KeyValuePair<int, Dictionary<string, object>>(2, s2));

                Dictionary<int, Dictionary<string, object>> batch = Pinger.PingServersBatch(batchInput, 0.6, 4);
                AssertTrue(JsonUtil.GetBool(batch[0], "alive", false), "batch[0] alive");
                AssertTrue(JsonUtil.GetBool(batch[1], "alive", false), "batch[1] alive");
                AssertFalse(JsonUtil.GetBool(batch[2], "alive", true), "batch[2] dead");
            }
            finally
            {
                stopEv.Set();
                try { tcpSrv.Stop(); } catch { }
                try { udpSrv.Close(); } catch { }
                tTcp.Join(1000);
                tUdp.Join(1000);
                stopEv.Dispose();
            }
        }

        private static Dictionary<string, object> Cmd(string cmdName, params object[] kvPairs)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["cmd"] = cmdName;
            for (int i = 0; i + 1 < kvPairs.Length; i += 2)
                d[(string)kvPairs[i]] = kvPairs[i + 1];
            return d;
        }

        // 14. CoreSession commands & Zero-Secrets
        private static void TestCoreSessionCommandsAndZeroSecrets()
        {
            string tmp = CreateTempDir();
            string prevCb = Win32Api.ReadClipboardText();
            try
            {
                Dictionary<string, object> settings = Storage.CreateDefaultSettings();
                settings["auto_copy_clipboard"] = false;
                CoreSession session = new CoreSession(tmp, settings);

                Dictionary<string, object> rStatus = session.HandleCommand(Cmd("status"));
                AssertTrue(JsonUtil.GetBool(rStatus, "ok", false), "status ok");
                AssertEqual(JsonUtil.GetStr(JsonUtil.GetDict(rStatus, "data"), "version", ""), AppInfo.Version, "status version");

                Dictionary<string, object> newSet = new Dictionary<string, object>();
                newSet["export_csv"] = false;
                Dictionary<string, object> rSave = session.HandleCommand(Cmd("save_settings", "settings", newSet));
                AssertTrue(JsonUtil.GetBool(rSave, "ok", false), "save_settings ok");
                AssertFalse(JsonUtil.GetBool(JsonUtil.GetDict(JsonUtil.GetDict(rSave, "data"), "settings"), "export_csv", true), "export_csv updated");
                AssertTrue(File.Exists(Path.Combine(tmp, "config", "settings.json")), "settings.json created");

                Dictionary<string, object> fc1 = new Dictionary<string, object>();
                fc1["secret"] = "must_not_leak";
                Dictionary<string, object> s1 = new Dictionary<string, object>();
                s1["id"] = "s1"; s1["name"] = "🇩🇪 Germany #1"; s1["subscription"] = "Nordic VPN"; s1["sub_id"] = "-100000001";
                s1["protocol"] = "vless"; s1["network"] = "tcp"; s1["security"] = "reality"; s1["is_reality"] = true;
                s1["address"] = "de.example.com"; s1["port"] = 443; s1["sni"] = "de.example.com";
                s1["uuid"] = "00000000-0000-0000-0000-000000000099"; s1["publicKey"] = "SYNTH_PBK";
                s1["shortId"] = "abcd"; s1["flow"] = "xtls-rprx-vision"; s1["full_config"] = fc1;

                Dictionary<string, object> s2 = new Dictionary<string, object>();
                s2["id"] = "s2"; s2["name"] = "🇫🇮 Finland Hy2"; s2["subscription"] = "Vortex | TG: @vortx"; s2["sub_id"] = "-100000002";
                s2["protocol"] = "hysteria2"; s2["network"] = "udp"; s2["security"] = "tls"; s2["is_reality"] = false;
                s2["address"] = "fi.example.com"; s2["port"] = 6443; s2["sni"] = "fi.example.com";
                s2["auth"] = "SYNTH_AUTH"; s2["password"] = "SYNTH_PASSWORD"; s2["full_config"] = fc1;

                session.Servers = new List<Dictionary<string, object>> { s1, s2 };
                Dictionary<string, object> sub1 = new Dictionary<string, object>();
                sub1["id"] = "-100000001"; sub1["servers"] = new List<Dictionary<string, object>> { s1 };
                sub1["in_memory"] = true; sub1["match_reason"] = "domain/brand"; sub1["match_score"] = 500.0; sub1["domain"] = "nordic-vpn.example";
                Dictionary<string, object> sub2 = new Dictionary<string, object>();
                sub2["id"] = "-100000002"; sub2["servers"] = new List<Dictionary<string, object>> { s2 };
                sub2["in_memory"] = true; sub2["match_reason"] = "domain/brand"; sub2["match_score"] = 500.0; sub2["domain"] = "svortex.example";
                session.SubsSummary["Nordic VPN"] = sub1;
                session.SubsSummary["Vortex | TG: @vortx"] = sub2;

                Dictionary<string, object> san = CoreSession.SanitizeServer(0, s1);
                string[] forbidden = new string[] { "uuid", "auth", "password", "publicKey", "shortId", "full_config" };
                for (int i = 0; i < forbidden.Length; i++)
                    AssertFalse(san.ContainsKey(forbidden[i]), "Zero-Secrets: no " + forbidden[i]);

                Dictionary<string, object> st = CoreSession.ComputeStats(session.Servers);
                AssertEqual(JsonUtil.GetInt(st, "total", 0), 2, "stats total");
                AssertEqual(JsonUtil.GetInt(st, "vless_reality", 0), 1, "stats vless_reality");
                AssertEqual(JsonUtil.GetInt(st, "hy2", 0), 1, "stats hy2");
                AssertEqual(JsonUtil.GetList(st, "country_bars").Count, 2, "stats country_bars");

                Dictionary<string, object> rV = session.HandleCommand(Cmd("export", "mode", "v2rayn", "sub_key", "Nordic VPN"));
                AssertTrue(JsonUtil.GetBool(rV, "ok", false), "export v2rayn ok");
                AssertEqual(JsonUtil.GetInt(JsonUtil.GetDict(rV, "data"), "count", 0), 1, "v2rayn count");
                AssertTrue(JsonUtil.GetDict(JsonUtil.GetDict(rV, "data"), "saved_files").ContainsKey("txt"), "v2rayn txt");
                AssertFalse(JsonUtil.GetDict(JsonUtil.GetDict(rV, "data"), "saved_files").ContainsKey("json"), "v2rayn no json");

                Dictionary<string, object> rJ = session.HandleCommand(Cmd("export", "mode", "json_only", "sub_key", "__ALL__"));
                AssertTrue(JsonUtil.GetBool(rJ, "ok", false), "export json_only ok");
                AssertEqual(JsonUtil.GetInt(JsonUtil.GetDict(rJ, "data"), "count", 0), 2, "json_only count");
                AssertTrue(JsonUtil.GetDict(JsonUtil.GetDict(rJ, "data"), "saved_files").ContainsKey("json"), "json_only file");

                Dictionary<string, object> rF = session.HandleCommand(Cmd("export", "mode", "full", "sub_key", "__ALL__"));
                AssertTrue(JsonUtil.GetBool(rF, "ok", false), "export full ok");
                AssertTrue(JsonUtil.GetDict(JsonUtil.GetDict(rF, "data"), "saved_files").ContainsKey("txt"), "full txt");
                AssertTrue(JsonUtil.GetDict(JsonUtil.GetDict(rF, "data"), "saved_files").ContainsKey("json"), "full json");

                Dictionary<string, object> rC = session.HandleCommand(Cmd("copy", "server_indices", new List<object> { 0 }));
                AssertTrue(JsonUtil.GetBool(rC, "ok", false), "copy ok");
                AssertEqual(JsonUtil.GetInt(JsonUtil.GetDict(rC, "data"), "count", 0), 1, "copy count");
                AssertTrue(JsonUtil.GetBool(JsonUtil.GetDict(rC, "data"), "copied", false), "copied true");

                Dictionary<string, object> rCb = session.HandleCommand(Cmd("export", "mode", "clipboard_only", "sub_key", "Nordic VPN"));
                AssertTrue(JsonUtil.GetBool(rCb, "ok", false), "clipboard_only ok");
                AssertTrue(JsonUtil.GetBool(JsonUtil.GetDict(rCb, "data"), "copied", false), "clipboard_only copied");

                Dictionary<string, object> p0 = new Dictionary<string, object>();
                p0["alive"] = true; p0["rtt_ms"] = 42; p0["status"] = "ok"; p0["method"] = "tcp";
                Dictionary<string, object> p1 = new Dictionary<string, object>();
                p1["alive"] = false; p1["rtt_ms"] = null; p1["status"] = "timeout"; p1["method"] = "quic";
                session.PingResults[0] = p0;
                session.PingResults[1] = p1;

                Dictionary<string, object> rAlive = session.HandleCommand(Cmd("export", "mode", "v2rayn", "sub_key", "__ALL__", "only_alive", true));
                AssertTrue(JsonUtil.GetBool(rAlive, "ok", false), "only_alive export ok");
                AssertEqual(JsonUtil.GetInt(JsonUtil.GetDict(rAlive, "data"), "count", 0), 1, "only_alive count=1");

                // Live loopback ping command
                TcpListener tmpSrv = new TcpListener(IPAddress.Loopback, 0);
                tmpSrv.Start();
                int lp = ((IPEndPoint)tmpSrv.LocalEndpoint).Port;
                try
                {
                    s1["address"] = "127.0.0.1";
                    s1["port"] = lp;
                    Dictionary<string, object> rPing = session.HandleCommand(Cmd("ping", "sub_key", "Nordic VPN", "timeout", 1.0));
                    AssertTrue(JsonUtil.GetBool(rPing, "ok", false), "ping ok");
                    AssertEqual(JsonUtil.GetInt(JsonUtil.GetDict(rPing, "data"), "alive_count", 0), 1, "ping alive=1");
                    AssertTrue(JsonUtil.GetDict(JsonUtil.GetDict(rPing, "data"), "results").ContainsKey("0"), "ping result key 0");
                }
                finally
                {
                    s1["address"] = "de.example.com";
                    s1["port"] = 443;
                    tmpSrv.Stop();
                }

                // get_server_config
                Dictionary<string, object> rCfg = session.HandleCommand(Cmd("get_server_config", "idx", 0));
                AssertTrue(JsonUtil.GetBool(rCfg, "ok", false), "get_server_config ok");
                Dictionary<string, object> cfgData = JsonUtil.GetDict(rCfg, "data");
                AssertTrue(JsonUtil.GetStr(cfgData, "uri", "").StartsWith("vless://"), "config uri");
                IList fields = JsonUtil.GetList(cfgData, "fields");
                AssertTrue(fields.Count >= 7, "config fields >= 7");
                bool hasUuid = false, hasPbk = false;
                for (int i = 0; i < fields.Count; i++)
                {
                    string lbl = JsonUtil.GetStr((Dictionary<string, object>)fields[i], "label", "");
                    if (lbl == "UUID") hasUuid = true;
                    if (lbl == "PublicKey (pbk)") hasPbk = true;
                }
                AssertTrue(hasUuid && hasPbk, "UUID and PublicKey fields present");
                AssertContains(JsonUtil.GetStr(cfgData, "raw_json", ""), "must_not_leak", "raw_json present");

                Dictionary<string, object> rCfgBad = session.HandleCommand(Cmd("get_server_config", "idx", 999));
                AssertFalse(JsonUtil.GetBool(rCfgBad, "ok", true), "invalid idx fails");

                // clear
                Dictionary<string, object> rClr = session.HandleCommand(Cmd("clear", "clear_clipboard", false));
                AssertTrue(JsonUtil.GetBool(rClr, "ok", false), "clear ok");
                AssertTrue(JsonUtil.GetInt(JsonUtil.GetDict(rClr, "data"), "cleared", 0) >= 1, "cleared >= 1");
                AssertTrue(JsonUtil.GetBool(JsonUtil.GetDict(rClr, "data"), "db_cleared", false), "db_cleared");
                AssertEqual(session.Servers.Count, 0, "servers empty");

                // diagnose & clean_logs
                Dictionary<string, object> rD = session.HandleCommand(Cmd("diagnose"));
                AssertTrue(JsonUtil.GetBool(rD, "ok", false), "diagnose ok");
                AssertTrue(File.Exists(JsonUtil.GetStr(JsonUtil.GetDict(rD, "data"), "file", "")), "diag file exists");

                Dictionary<string, object> rCl = session.HandleCommand(Cmd("clean_logs"));
                AssertTrue(JsonUtil.GetBool(rCl, "ok", false), "clean_logs ok");
                AssertTrue(JsonUtil.GetInt(JsonUtil.GetDict(rCl, "data"), "removed", 0) >= 1, "logs removed >= 1");
            }
            finally
            {
                if (prevCb != null) Win32Api.CopyViaWin32(prevCb);
                AppLogger.Configure(null, false);
                SafeDeleteDir(tmp);
            }
        }

        // 15. Session DB persistence, output/ fallback, full reset, and import_output
        private static void TestSessionDbPersistenceFallbackAndFullReset()
        {
            string tmp = CreateTempDir();
            string prevCb = Win32Api.ReadClipboardText();
            try
            {
                Dictionary<string, object> defSettings = Storage.CreateDefaultSettings();
                CoreSession s1 = new CoreSession(tmp, defSettings);

                Dictionary<string, object> srv1 = new Dictionary<string, object>();
                srv1["id"] = "p1"; srv1["name"] = "Finland #1"; srv1["subscription"] = "Nordic VPN"; srv1["sub_id"] = "-100000001";
                srv1["protocol"] = "vless"; srv1["network"] = "tcp"; srv1["security"] = "reality"; srv1["is_reality"] = true;
                srv1["address"] = "fi1.example-node.test"; srv1["port"] = 443; srv1["sni"] = "sni.example.com";
                srv1["uuid"] = "00000000-0000-0000-0000-000000000011"; srv1["publicKey"] = "SYNTH_PBK_PERSIST";
                srv1["shortId"] = "1234abcd"; srv1["flow"] = "xtls-rprx-vision";

                Dictionary<string, object> srv2 = new Dictionary<string, object>();
                srv2["id"] = "p2"; srv2["name"] = "Canada Hy2"; srv2["subscription"] = "Vortex"; srv2["sub_id"] = "-100000002";
                srv2["protocol"] = "hysteria2"; srv2["network"] = "udp"; srv2["security"] = "tls"; srv2["is_reality"] = false;
                srv2["address"] = "ca1.example-edge.test"; srv2["port"] = 6443; srv2["sni"] = "ca1.example-edge.test";
                srv2["auth"] = "SYNTH_AUTH_PERSIST"; srv2["password"] = "SYNTH_AUTH_PERSIST";

                s1.Servers = new List<Dictionary<string, object>> { srv1, srv2 };
                Dictionary<string, object> subA = new Dictionary<string, object>();
                subA["id"] = "-100000001"; subA["servers"] = new List<Dictionary<string, object>> { srv1 };
                subA["in_memory"] = true; subA["match_reason"] = "domain"; subA["match_score"] = 500.0; subA["domain"] = "nordic.test";
                Dictionary<string, object> subB = new Dictionary<string, object>();
                subB["id"] = "-100000002"; subB["servers"] = new List<Dictionary<string, object>> { srv2 };
                subB["in_memory"] = true; subB["match_reason"] = "domain"; subB["match_score"] = 500.0; subB["domain"] = "vortex.test";
                s1.SubsSummary["Nordic VPN"] = subA;
                s1.SubsSummary["Vortex"] = subB;

                Dictionary<string, object> pr0 = new Dictionary<string, object>();
                pr0["alive"] = true; pr0["rtt_ms"] = 38; pr0["status"] = "ok"; pr0["method"] = "tcp";
                Dictionary<string, object> pr1 = new Dictionary<string, object>();
                pr1["alive"] = false; pr1["rtt_ms"] = null; pr1["status"] = "timeout"; pr1["method"] = "quic";
                s1.PingResults[0] = pr0;
                s1.PingResults[1] = pr1;

                Dictionary<string, object> rExp = s1.HandleCommand(Cmd("export", "mode", "full", "sub_key", "__ALL__"));
                AssertTrue(JsonUtil.GetBool(rExp, "ok", false), "export ok");
                AssertTrue(File.Exists(Storage.GetDbPath(tmp)), "servers_db.json created");

                // Simulate restart
                CoreSession s2 = new CoreSession(tmp, defSettings);
                Dictionary<string, object> rSt = s2.HandleCommand(Cmd("status"));
                Dictionary<string, object> cached = JsonUtil.GetDict(JsonUtil.GetDict(rSt, "data"), "cached_session");
                AssertTrue(JsonUtil.GetBool(cached, "has_data", false), "cached has_data");
                AssertEqual(JsonUtil.GetStr(cached, "source", ""), "db", "source db");
                AssertEqual(JsonUtil.GetInt(cached, "total_servers", 0), 2, "total_servers 2");
                AssertEqual(JsonUtil.GetList(cached, "subscriptions").Count, 2, "2 subs restored");
                AssertEqual(JsonUtil.GetInt(JsonUtil.GetDict(JsonUtil.GetDict(cached, "ping_results"), "0"), "rtt_ms", 0), 38, "ping rtt restored");

                Dictionary<string, object> firstCached = (Dictionary<string, object>)JsonUtil.GetList(cached, "servers")[0];
                string[] forbidden = new string[] { "uuid", "auth", "password", "publicKey", "shortId" };
                for (int i = 0; i < forbidden.Length; i++)
                    AssertFalse(firstCached.ContainsKey(forbidden[i]), "Zero-Secrets in cached_session: " + forbidden[i]);

                Dictionary<string, object> rCfg = s2.HandleCommand(Cmd("get_server_config", "idx", 0));
                AssertTrue(JsonUtil.GetBool(rCfg, "ok", false), "get_server_config after restart");
                AssertTrue(JsonUtil.GetStr(JsonUtil.GetDict(rCfg, "data"), "uri", "").StartsWith("vless://"), "vless uri after restart");

                // 2. Fallback from output/happ_servers.txt when DB and JSON are removed
                File.Delete(Storage.GetDbPath(tmp));
                string jsonExp = Path.Combine(tmp, "output", "happ_servers_export.json");
                if (File.Exists(jsonExp)) File.Delete(jsonExp);
                CoreSession s3 = new CoreSession(tmp, defSettings);
                AssertEqual(s3.Servers.Count, 2, "fallback loaded 2 servers from TXT");
                AssertEqual(s3.LoadedSource, "output_txt", "loaded source output_txt");

                // 3. Full reset (clear) -> cleared: true & clipboard cleared
                Dictionary<string, object> rClr = s3.HandleCommand(Cmd("clear"));
                AssertTrue(JsonUtil.GetBool(rClr, "ok", false), "clear ok");
                AssertTrue(JsonUtil.GetBool(JsonUtil.GetDict(rClr, "data"), "db_cleared", false), "db_cleared");
                AssertTrue(JsonUtil.GetBool(JsonUtil.GetDict(rClr, "data"), "clipboard_cleared", false), "clipboard_cleared");

                CoreSession s4 = new CoreSession(tmp, defSettings);
                Dictionary<string, object> rSt4 = s4.HandleCommand(Cmd("status"));
                AssertFalse(JsonUtil.GetBool(JsonUtil.GetDict(JsonUtil.GetDict(rSt4, "data"), "cached_session"), "has_data", true), "empty after reset");
                AssertTrue(JsonUtil.GetBool(JsonUtil.GetDict(rSt4, "data"), "output_has_files", false), "output_has_files true");
                AssertEqual(s4.Servers.Count, 0, "servers empty after restart");

                // 4. Import from output folder after reset
                Dictionary<string, object> rImp = s4.HandleCommand(Cmd("import_output"));
                AssertTrue(JsonUtil.GetBool(rImp, "ok", false), "import_output ok");
                AssertEqual(JsonUtil.GetInt(JsonUtil.GetDict(rImp, "data"), "total_servers", 0), 2, "imported 2 servers");

                CoreSession s5 = new CoreSession(tmp, defSettings);
                Dictionary<string, object> rSt5 = s5.HandleCommand(Cmd("status"));
                AssertTrue(JsonUtil.GetBool(JsonUtil.GetDict(JsonUtil.GetDict(rSt5, "data"), "cached_session"), "has_data", false), "persisted after import");

                // 5. Import specific file path
                string txtPath = Path.Combine(tmp, "output", "happ_servers.txt");
                Dictionary<string, object> rImpFile = s5.HandleCommand(Cmd("import_output", "file_path", txtPath));
                AssertTrue(JsonUtil.GetBool(rImpFile, "ok", false), "import specific file ok");
                AssertEqual(JsonUtil.GetInt(JsonUtil.GetDict(rImpFile, "data"), "total_servers", 0), 2, "imported 2 from file_path");
            }
            finally
            {
                if (prevCb != null) Win32Api.CopyViaWin32(prevCb);
                AppLogger.Configure(null, false);
                SafeDeleteDir(tmp);
            }
        }

        // 16. WPF UI smoke test & CLI flag detection
        private static void TestWpfUiSmokeAndCliFlags()
        {
            AssertTrue(CliRunner.HasCliFlags(new string[] { "--status" }), "CLI --status");
            AssertTrue(CliRunner.HasCliFlags(new string[] { "--quick", "--sub", "1" }), "CLI --quick");
            AssertTrue(CliRunner.HasCliFlags(new string[] { "--full", "--sub", "all" }), "CLI --full");
            AssertTrue(CliRunner.HasCliFlags(new string[] { "--diagnose" }), "CLI --diagnose");
            AssertTrue(CliRunner.HasCliFlags(new string[] { "--clean" }), "CLI --clean");
            AssertFalse(CliRunner.HasCliFlags(new string[] { "--render-preview", "out.png" }), "preview is not CLI");
            AssertFalse(CliRunner.HasCliFlags(new string[0]), "empty args launches GUI");

            string tmp = CreateTempDir();
            try
            {
                string darkPng = Path.Combine(tmp, "smoke_dark.png");
                string cfgPng = Path.Combine(tmp, "smoke_cfg.png");
                MainWindow win = new MainWindow(tmp, true);
                win.RenderPreviewToPng(darkPng, false, "ru");
                MainWindow.RenderConfigPreviewToPng(cfgPng, false);
                AssertTrue(File.Exists(darkPng) && new FileInfo(darkPng).Length > 10000, "dark preview rendered");
                AssertTrue(File.Exists(cfgPng) && new FileInfo(cfgPng).Length > 5000, "config preview rendered");
            }
            finally
            {
                SafeDeleteDir(tmp);
            }
        }

        // 17. English file logs, bilingual core errors, live RU/EN GUI event log & persistence
        private static void TestEnglishFileLogsBilingualErrorsAndGuiLogPersistence()
        {
            string tmp = CreateTempDir();
            string tmpUi = CreateTempDir();
            Regex cyrillicRe = new Regex(@"[\u0400-\u04FF]");
            try
            {
                Dictionary<string, object> settings = Storage.CreateDefaultSettings();
                settings["auto_copy_clipboard"] = false;
                CoreSession session = new CoreSession(tmp, settings);

                // Bilingual error checks on clean session (empty output/ & server list)
                Dictionary<string, object>[] errReqs = new Dictionary<string, object>[]
                {
                    Cmd("ping"),
                    Cmd("export", "mode", "v2rayn", "sub_key", "__ALL__"),
                    Cmd("get_server_config", "idx", 999),
                    Cmd("import_output"),
                    Cmd("nonexistent_cmd")
                };
                for (int i = 0; i < errReqs.Length; i++)
                {
                    Dictionary<string, object> resp = session.HandleCommand(errReqs[i]);
                    string cmdName = JsonUtil.GetStr(errReqs[i], "cmd", "");
                    AssertFalse(JsonUtil.GetBool(resp, "ok", true), cmdName + " must fail");
                    string errRu = JsonUtil.GetStr(resp, "error_ru", "");
                    string errEn = JsonUtil.GetStr(resp, "error_en", "");
                    AssertTrue(cyrillicRe.IsMatch(errRu), cmdName + " error_ru must be Russian");
                    AssertTrue(!string.IsNullOrEmpty(errEn) && !cyrillicRe.IsMatch(errEn), cmdName + " error_en must be English");
                    AssertEqual(JsonUtil.GetStr(resp, "error", ""), errRu, cmdName + " default error preserved");
                }

                Dictionary<string, object> s1 = new Dictionary<string, object>();
                s1["id"] = "l1"; s1["name"] = "Node #1"; s1["subscription"] = "Nordic VPN"; s1["sub_id"] = "-100000001";
                s1["protocol"] = "vless"; s1["network"] = "tcp"; s1["security"] = "reality"; s1["is_reality"] = true;
                s1["address"] = "node1.example.com"; s1["port"] = 443; s1["sni"] = "sni.example.com";
                s1["uuid"] = "00000000-0000-0000-0000-000000000055"; s1["publicKey"] = "SYNTH_PBK_LOG";
                s1["shortId"] = "abcd"; s1["flow"] = "xtls-rprx-vision";

                Dictionary<string, object> sub1 = new Dictionary<string, object>();
                sub1["id"] = "-100000001"; sub1["servers"] = new List<Dictionary<string, object>> { s1 };
                sub1["in_memory"] = true; sub1["match_reason"] = "domain"; sub1["match_score"] = 500.0; sub1["domain"] = "nordic.test";
                session.Servers = new List<Dictionary<string, object>> { s1 };
                session.SubsSummary["Nordic VPN"] = sub1;

                AssertTrue(JsonUtil.GetBool(session.HandleCommand(Cmd("export", "mode", "v2rayn", "sub_key", "__ALL__")), "ok", false), "export ok for file log");
                AssertTrue(JsonUtil.GetBool(session.HandleCommand(Cmd("clear", "clear_clipboard", false)), "ok", false), "clear ok for file log");
                AssertTrue(JsonUtil.GetBool(session.HandleCommand(Cmd("diagnose")), "ok", false), "diagnose ok for file log");

                // Empty file import error check
                string emptyTxt = Path.Combine(tmp, "empty_nodes.txt");
                File.WriteAllText(emptyTxt, "", new UTF8Encoding(false));
                Dictionary<string, object> emptyFileResp = session.HandleCommand(Cmd("import_output", "file_path", emptyTxt));
                AssertFalse(JsonUtil.GetBool(emptyFileResp, "ok", true), "empty file import must fail");
                AssertTrue(cyrillicRe.IsMatch(JsonUtil.GetStr(emptyFileResp, "error_ru", "")), "empty file error_ru Russian");
                AssertFalse(cyrillicRe.IsMatch(JsonUtil.GetStr(emptyFileResp, "error_en", "")), "empty file error_en English");

                // Verify extractor.log is strictly English
                string logPath = Path.Combine(tmp, "logs", "extractor.log");
                AssertTrue(File.Exists(logPath), "extractor.log exists");
                string logContent = File.ReadAllText(logPath, Encoding.UTF8);
                AssertContains(logContent, "Server database saved:", "English save log");
                AssertContains(logContent, "Local server database cleared:", "English clear log");
                AssertContains(logContent, "Command 'ping' failed: No servers available to ping.", "English ping error log");
                AssertFalse(cyrillicRe.IsMatch(logContent), "extractor.log must not contain Cyrillic");

                // Verify Call() throws CoreCallException (subclass of InvalidOperationException)
                bool caughtCoreCall = false;
                try
                {
                    session.Call("ping", null);
                }
                catch (CoreCallException ex)
                {
                    caughtCoreCall = true;
                    AssertTrue(ex is InvalidOperationException, "CoreCallException inherits InvalidOperationException");
                    AssertTrue(cyrillicRe.IsMatch(ex.MessageRu), "CoreCallException MessageRu is Russian");
                    AssertFalse(cyrillicRe.IsMatch(ex.MessageEn), "CoreCallException MessageEn is English");
                    AssertContains(ex.MessageEn, "No servers available to ping.", "CoreCallException MessageEn content");
                }
                AssertTrue(caughtCoreCall, "Call() threw CoreCallException");

                // Verify FileNotFoundException type is preserved with bilingual metadata
                bool caughtFnf = false;
                try
                {
                    Storage.ImportFromOutput(Path.Combine(tmp, "output"), settings, Path.Combine(tmp, "missing_file.json"));
                }
                catch (FileNotFoundException fnfEx)
                {
                    caughtFnf = true;
                    AssertContains(CoreError.GetRu(fnfEx), "Файл не найден:", "FNFE RU metadata");
                    AssertContains(CoreError.GetEn(fnfEx), "File not found:", "FNFE EN metadata");
                }
                AssertTrue(caughtFnf, "ImportFromOutput preserved FileNotFoundException");

                // Verify MainWindow live RU <-> EN event log translation & persistence across restarts
                MainWindow win1 = new MainWindow(tmpUi, false);
                AssertEqual(win1.CurrentLanguage, "ru", "default language ru");
                AssertContains(win1.GetEventLogText(), "готов", "startup log in Russian");

                win1.SetLanguage("en");
                win1.FlushPendingSettingsSave();
                AssertEqual(win1.CurrentLanguage, "en", "switched to en");
                string logAfterSwitch = win1.GetEventLogText();
                AssertEqual(logAfterSwitch.Split(new string[] { "\r\n" }, StringSplitOptions.None).Length, 1, "no duplicate startup log entry on switch");
                AssertContains(logAfterSwitch, "ready", "existing startup log translated to English");
                AssertFalse(cyrillicRe.IsMatch(logAfterSwitch), "no Cyrillic left after switching to EN");

                string cfgPath = Path.Combine(tmpUi, "config", "settings.json");
                AssertTrue(File.Exists(cfgPath), "settings.json saved on language switch");
                Dictionary<string, object> savedCfg = JsonUtil.ParseDict(File.ReadAllText(cfgPath, Encoding.UTF8));
                AssertEqual(JsonUtil.GetStr(savedCfg, "language", ""), "en", "persisted language is en");

                // Restart 1: must launch directly in EN with zero Russian log entries
                MainWindow win2 = new MainWindow(tmpUi, false);
                AssertEqual(win2.CurrentLanguage, "en", "restarted in en");
                string logWin2 = win2.GetEventLogText();
                AssertContains(logWin2, "ready", "restarted startup log in English");
                AssertFalse(cyrillicRe.IsMatch(logWin2), "no Cyrillic in restarted EN log");

                // Switch back to RU and restart again
                win2.SetLanguage("ru");
                win2.FlushPendingSettingsSave();
                MainWindow win3 = new MainWindow(tmpUi, false);
                AssertEqual(win3.CurrentLanguage, "ru", "restarted in ru");
                AssertContains(win3.GetEventLogText(), "готов", "restarted startup log in Russian");
            }
            finally
            {
                AppLogger.Configure(null, false);
                SafeDeleteDir(tmp);
                SafeDeleteDir(tmpUi);
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.WriteLine("=== Happ Server Extractor Portable (Pure C# 5.0) — Unit Test Suite ===");
            Console.WriteLine("Runtime: .NET Framework " + Environment.Version + " (" + (Environment.Is64BitProcess ? "x64" : "x86") + ")");
            Console.WriteLine();

            RunTest("01. Parallel log update (no last_sid race, <hidden>, single vless:// filter)", TestParallelLogUpdateNoLastSidRace);
            RunTest("02. Smart brand tokens (s-prefix, stylized unicode no fragments, studio intact)", TestBrandTokensExtraction);
            RunTest("03. Pure count matching (no brand tokens, 48 vs 47)", TestPureCountMatchingNoBrandTokens);
            RunTest("04. Optimal DP 1-to-1 assignment with stale subs (no swap)", TestDpAssignmentNoSwapWithStaleSubs);
            RunTest("05. Unique keys on duplicate display titles (no server loss)", TestNoLossOnDuplicateDisplayTitles);
            RunTest("06. Tier 0 serverMap binary extraction & priority", TestTier0ServerMapPriority);
            RunTest("07. Clean log title not overwritten by corrupted memory title", TestLogTitleNotOverwrittenByCorruptedMemTitle);
            RunTest("08. String-aware JSON parser with braces & quotes in remarks", TestExtractJsonWithBracesInRemarks);
            RunTest("09. Float32/CJK mojibake filter & emoji preservation", TestExtractSubTitlesIgnoresFloat32CjkMojibake);
            RunTest("10. Normalizer 6 protocols, filters, flow cleanup & URI builders", TestNormalizerProtocolsAndFilters);
            RunTest("11. Export quick vs full, IPv6, no All duplicate, named sub_txt", TestExportQuickVsFullAndAllFilename);
            RunTest("12. Native x64 Win32 Clipboard copy & clear (with restore)", TestNativeWin32ClipboardWorksWithoutFallback);
            RunTest("13. Parallel TCP & RFC 9000 QUIC UDP loopback ping", TestTcpAndQuicUdpLoopbackPing);
            RunTest("14. CoreSession commands, Zero-Secrets sanitizer & stats", TestCoreSessionCommandsAndZeroSecrets);
            RunTest("15. Session DB persistence, output/ fallback, full reset & import_output", TestSessionDbPersistenceFallbackAndFullReset);
            RunTest("16. WPF UI smoke render & CLI flag detection", TestWpfUiSmokeAndCliFlags);
            RunTest("17. English file logs, bilingual errors & live RU/EN GUI log persistence", TestEnglishFileLogsBilingualErrorsAndGuiLogPersistence);

            Console.WriteLine();
            Console.WriteLine(string.Format("Results: {0} passed, {1} failed (total {2})", _passed, _failed, _passed + _failed));
            return _failed == 0 ? 0 : 1;
        }
    }
}
