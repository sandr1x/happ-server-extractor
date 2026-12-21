using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace HappServerExtractorCore
{
    public static class Pinger
    {
        private static Dictionary<string, object> MakeResult(bool alive, int? rttMs, string status, string method)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["alive"] = alive;
            d["rtt_ms"] = rttMs.HasValue ? (object)rttMs.Value : null;
            d["status"] = status;
            d["method"] = method;
            return d;
        }

        public static byte[] BuildQuicVersionProbe()
        {
            byte[] packet = new byte[1200];
            packet[0] = 0xC0; // Long Header form + Fixed bit
            // Reserved version (GREASE) 0x1a2a3a4a -> forces QUIC Version Negotiation
            packet[1] = 0x1A;
            packet[2] = 0x2A;
            packet[3] = 0x3A;
            packet[4] = 0x4A;

            byte[] randIds = new byte[16];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(randIds);
            }

            packet[5] = 8; // DCID len
            Buffer.BlockCopy(randIds, 0, packet, 6, 8);
            packet[14] = 8; // SCID len
            Buffer.BlockCopy(randIds, 8, packet, 15, 8);
            // Remaining bytes are zero-padded to 1200 bytes (RFC 9000 minimum Initial datagram)
            return packet;
        }

        private static IPAddress[] ResolveAddresses(string addr, out bool dnsFailed)
        {
            dnsFailed = false;
            IPAddress parsed;
            if (IPAddress.TryParse(addr, out parsed))
                return new IPAddress[] { parsed };

            try
            {
                IPAddress[] list = Dns.GetHostAddresses(addr);
                if (list == null || list.Length == 0)
                {
                    dnsFailed = true;
                    return null;
                }
                return list;
            }
            catch (SocketException)
            {
                dnsFailed = true;
                return null;
            }
            catch
            {
                dnsFailed = true;
                return null;
            }
        }

        public static Dictionary<string, object> PingTcp(string address, int port, double timeoutSec)
        {
            string addr = (address ?? "").Trim();
            if (string.IsNullOrEmpty(addr) || port < 1 || port > 65535)
                return MakeResult(false, null, "error", "tcp");

            bool dnsFailed;
            IPAddress[] ips = ResolveAddresses(addr, out dnsFailed);
            if (dnsFailed || ips == null || ips.Length == 0)
                return MakeResult(false, null, "dns_error", "tcp");

            int timeoutMs = Math.Max(100, (int)Math.Round(timeoutSec * 1000.0));
            string lastStatus = "error";

            for (int i = 0; i < ips.Length; i++)
            {
                IPAddress ip = ips[i];
                Socket sock = null;
                try
                {
                    sock = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                    Stopwatch sw = Stopwatch.StartNew();
                    IAsyncResult ar = sock.BeginConnect(ip, port, null, null);
                    bool signaled = ar.AsyncWaitHandle.WaitOne(timeoutMs);
                    if (!signaled)
                    {
                        try { sock.Close(); } catch { }
                        lastStatus = "timeout";
                        continue;
                    }
                    sock.EndConnect(ar);
                    sw.Stop();
                    int rttMs = Math.Max(1, (int)Math.Round(sw.Elapsed.TotalMilliseconds));
                    return MakeResult(true, rttMs, "ok", "tcp");
                }
                catch (SocketException se)
                {
                    if (se.SocketErrorCode == SocketError.TimedOut)
                        lastStatus = "timeout";
                    else if (se.SocketErrorCode == SocketError.ConnectionRefused)
                        lastStatus = "refused";
                    else if (se.SocketErrorCode == SocketError.HostNotFound || se.SocketErrorCode == SocketError.NoData)
                        lastStatus = "dns_error";
                    else
                        lastStatus = "error";
                }
                catch
                {
                    lastStatus = "error";
                }
                finally
                {
                    if (sock != null)
                    {
                        try { sock.Close(); } catch { }
                    }
                }
            }

            return MakeResult(false, null, lastStatus, "tcp");
        }

        public static Dictionary<string, object> PingQuicUdp(string address, int port, double timeoutSec)
        {
            string addr = (address ?? "").Trim();
            if (string.IsNullOrEmpty(addr) || port < 1 || port > 65535)
                return MakeResult(false, null, "error", "quic");

            bool dnsFailed;
            IPAddress[] ips = ResolveAddresses(addr, out dnsFailed);
            if (dnsFailed || ips == null || ips.Length == 0)
                return MakeResult(false, null, "dns_error", "quic");

            IPAddress targetIp = ips[0];
            int timeoutMs = Math.Max(100, (int)Math.Round(timeoutSec * 1000.0));
            byte[] probe = BuildQuicVersionProbe();
            byte[] recvBuf = new byte[2048];
            Socket sock = null;

            try
            {
                sock = new Socket(targetIp.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
                sock.ReceiveTimeout = timeoutMs;
                sock.SendTimeout = timeoutMs;

                IPEndPoint targetEp = new IPEndPoint(targetIp, port);
                EndPoint remoteEp = new IPEndPoint(
                    targetIp.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any,
                    0);

                Stopwatch sw = Stopwatch.StartNew();
                sock.SendTo(probe, targetEp);
                int received = sock.ReceiveFrom(recvBuf, ref remoteEp);
                sw.Stop();
                if (received > 0)
                {
                    int rttMs = Math.Max(1, (int)Math.Round(sw.Elapsed.TotalMilliseconds));
                    return MakeResult(true, rttMs, "ok", "quic");
                }
                return MakeResult(false, null, "error", "quic");
            }
            catch (SocketException se)
            {
                if (se.SocketErrorCode == SocketError.TimedOut)
                    return MakeResult(false, null, "timeout", "quic");
                if (se.SocketErrorCode == SocketError.ConnectionRefused || se.SocketErrorCode == SocketError.ConnectionReset)
                    return MakeResult(false, null, "refused", "quic");
                return MakeResult(false, null, "error", "quic");
            }
            catch
            {
                return MakeResult(false, null, "error", "quic");
            }
            finally
            {
                if (sock != null)
                {
                    try { sock.Close(); } catch { }
                }
            }
        }

        public static Dictionary<string, object> PingServer(Dictionary<string, object> server, double timeoutSec)
        {
            string proto = (JsonUtil.GetStr(server, "protocol", "") ?? "").ToLowerInvariant();
            string address = (JsonUtil.GetStr(server, "address", "") ?? "").Trim();
            int port = JsonUtil.GetInt(server, "port", 0);

            if (proto == "hysteria" || proto == "hysteria2")
                return PingQuicUdp(address, port, Math.Min(timeoutSec, 2.5));
            return PingTcp(address, port, timeoutSec);
        }

        public static Dictionary<int, Dictionary<string, object>> PingServersBatch(
            List<KeyValuePair<int, Dictionary<string, object>>> indexedServers,
            double timeoutSec,
            int maxWorkers)
        {
            Dictionary<int, Dictionary<string, object>> results = new Dictionary<int, Dictionary<string, object>>();
            if (indexedServers == null || indexedServers.Count == 0)
                return results;

            int workers = Math.Max(1, Math.Min(maxWorkers, indexedServers.Count));
            ConcurrentDictionary<int, Dictionary<string, object>> bag = new ConcurrentDictionary<int, Dictionary<string, object>>();
            SemaphoreSlim sem = new SemaphoreSlim(workers, workers);
            List<Task> tasks = new List<Task>(indexedServers.Count);

            for (int i = 0; i < indexedServers.Count; i++)
            {
                int idx = indexedServers[i].Key;
                Dictionary<string, object> srv = indexedServers[i].Value;

                Task t = Task.Run(delegate
                {
                    sem.Wait();
                    try
                    {
                        bag[idx] = PingServer(srv, timeoutSec);
                    }
                    catch
                    {
                        bag[idx] = MakeResult(false, null, "error", "tcp");
                    }
                    finally
                    {
                        sem.Release();
                    }
                });
                tasks.Add(t);
            }

            Task.WaitAll(tasks.ToArray());
            sem.Dispose();

            foreach (KeyValuePair<int, Dictionary<string, object>> kv in bag)
                results[kv.Key] = kv.Value;

            return results;
        }
    }
}
