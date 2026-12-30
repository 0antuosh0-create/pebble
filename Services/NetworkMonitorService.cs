using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Pebble.Interop;
using Pebble.Models;

namespace Pebble.Services
{
    public interface INetworkMonitor
    {
        Task<NetworkSnapshot> SampleAsync(bool includePublicIp, bool forceProbe);
        Task<NetworkSnapshot> SampleAsync(bool includePublicIp, bool includeConnections, bool enableReverseDns, bool forceProbe);
    }

    public class NetworkMonitorService : INetworkMonitor, IDisposable
    {
        private const int HistoryCapacity = 20;
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

        private long _prevBytesSent;
        private long _prevBytesReceived;
        private DateTime _prevTrafficUtc = DateTime.MinValue;

        private readonly Queue<double> _downHistoryKb = new Queue<double>(HistoryCapacity);

        private DateTime _lastPingUtc = DateTime.MinValue;
        private long? _cachedPingMs;
        private bool _cachedInternetReachable;
        private string _cachedProbeMethod = string.Empty;

        private DateTime _lastPublicIpUtc = DateTime.MinValue;
        private string _cachedPublicIp = string.Empty;

        private DateTime _lastConnPollUtc = DateTime.MinValue;
        private List<NetworkAppUsage> _cachedActiveApps = new List<NetworkAppUsage>();
        private int _cachedTotalSockets;

        private class ExeIdentity
        {
            public string Description;
            public string CompanyName;
        }

        private class DnsCacheEntry
        {
            public string Hostname;
            public DateTime ExpiresUtc;
        }

        private class RawSocketEntry
        {
            public int Pid;
            public string Protocol;
            public string RemoteAddress;
            public int RemotePort;
            public int LocalPort;
            public string TcpState;
            public bool IsEstablished;
        }

        private readonly Dictionary<string, ExeIdentity> _exeCache = new Dictionary<string, ExeIdentity>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DnsCacheEntry> _dnsCache = new Dictionary<string, DnsCacheEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _dnsInFlight = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _dnsLock = new object();
        private readonly SemaphoreSlim _dnsGate = new SemaphoreSlim(4, 4);
        private readonly Dictionary<string, string> _prevAppSignatures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public event Action ReverseDnsUpdated;

        public Task<NetworkSnapshot> SampleAsync(bool includePublicIp)
        {
            return SampleAsync(includePublicIp, false, false, false);
        }

        public Task<NetworkSnapshot> SampleAsync(bool includePublicIp, bool forceProbe)
        {
            return SampleAsync(includePublicIp, false, false, forceProbe);
        }

        public Task<NetworkSnapshot> SampleAsync(bool includePublicIp, bool includeConnections, bool enableReverseDns, bool forceProbe)
        {
            return Task.Run(async delegate
            {
                NetworkSnapshot snap = new NetworkSnapshot();
                SampleTraffic(snap);
                PushDownHistory(snap.DownloadBytesPerSec / 1024.0);
                snap.DownHistoryKb = _downHistoryKb.ToArray();

                bool ifaceAvailable = NetworkInterface.GetIsNetworkAvailable();
                DateTime now = DateTime.UtcNow;
                if (!ifaceAvailable)
                {
                    _cachedInternetReachable = false;
                    _cachedPingMs = null;
                    _cachedProbeMethod = "No link";
                }
                else if (forceProbe || (now - _lastPingUtc).TotalSeconds >= 10.0)
                {
                    _lastPingUtc = now;
                    await ProbeConnectivityAsync();
                }

                snap.IsConnected = ifaceAvailable && _cachedInternetReachable;
                snap.PingMs = snap.IsConnected ? _cachedPingMs : null;
                snap.ProbeMethod = snap.IsConnected ? _cachedProbeMethod : "Offline";

                if (includePublicIp && snap.IsConnected)
                {
                    if (forceProbe || (now - _lastPublicIpUtc).TotalMinutes >= 10.0 || string.IsNullOrEmpty(_cachedPublicIp))
                    {
                        _lastPublicIpUtc = now;
                        _cachedPublicIp = await FetchPublicIpAsync();
                    }
                    snap.PublicIp = _cachedPublicIp;
                }
                else
                {
                    snap.PublicIp = string.Empty;
                }

                if (includeConnections)
                {
                    if (forceProbe || (now - _lastConnPollUtc).TotalSeconds >= 2.3 || _cachedActiveApps.Count == 0)
                    {
                        _lastConnPollUtc = now;
                        int totalSockets;
                        _cachedActiveApps = SampleActiveApps(enableReverseDns, out totalSockets);
                        _cachedTotalSockets = totalSockets;
                    }
                    else if (enableReverseDns)
                    {
                        RefreshHostnamesFromCache(_cachedActiveApps, true);
                    }
                    snap.ActiveApps = _cachedActiveApps;
                    snap.TotalActiveSockets = _cachedTotalSockets;
                }

                return snap;
            });
        }

        private void PushDownHistory(double kbPerSec)
        {
            if (_downHistoryKb.Count >= HistoryCapacity)
            {
                _downHistoryKb.Dequeue();
            }
            _downHistoryKb.Enqueue(Math.Max(0.0, kbPerSec));
        }

        private void SampleTraffic(NetworkSnapshot snap)
        {
            long sent = 0;
            long received = 0;
            string activeName = string.Empty;

            try
            {
                NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
                foreach (NetworkInterface ni in interfaces)
                {
                    if (ni.OperationalStatus != OperationalStatus.Up)
                    {
                        continue;
                    }
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    {
                        continue;
                    }
                    if (ni.Description != null &&
                        (ni.Description.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         ni.Description.IndexOf("Hyper-V", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        continue;
                    }

                    // GetIPStatistics includes IPv4 + IPv6 traffic accurately
                    IPInterfaceStatistics stats = ni.GetIPStatistics();
                    sent += stats.BytesSent;
                    received += stats.BytesReceived;

                    if (string.IsNullOrEmpty(activeName))
                    {
                        activeName = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "Ethernet";
                    }
                }
            }
            catch
            {
            }

            snap.ConnectionName = string.IsNullOrEmpty(activeName) ? "Network" : activeName;
            DateTime now = DateTime.UtcNow;

            if (_prevTrafficUtc != DateTime.MinValue)
            {
                double secs = (now - _prevTrafficUtc).TotalSeconds;
                if (secs > 0.2)
                {
                    long deltaSent = sent - _prevBytesSent;
                    long deltaRecv = received - _prevBytesReceived;
                    if (deltaSent >= 0)
                    {
                        snap.UploadBytesPerSec = deltaSent / secs;
                    }
                    if (deltaRecv >= 0)
                    {
                        snap.DownloadBytesPerSec = deltaRecv / secs;
                    }
                }
            }

            _prevBytesSent = sent;
            _prevBytesReceived = received;
            _prevTrafficUtc = now;
        }

        private async Task ProbeConnectivityAsync()
        {
            if (!NetworkInterface.GetIsNetworkAvailable())
            {
                _cachedInternetReachable = false;
                _cachedPingMs = null;
                _cachedProbeMethod = "No link";
                return;
            }

            string[] targets = new[] { "1.1.1.1", "8.8.8.8" };
            foreach (string host in targets)
            {
                try
                {
                    using (Ping ping = new Ping())
                    {
                        PingReply reply = await ping.SendPingAsync(host, 1200);
                        if (reply != null && reply.Status == IPStatus.Success)
                        {
                            _cachedInternetReachable = true;
                            _cachedPingMs = reply.RoundtripTime;
                            _cachedProbeMethod = "ICMP";
                            return;
                        }
                    }
                }
                catch
                {
                }
            }

            // Fallback TCP port 443 check (prevents false "Offline" behind VPNs/firewalls that drop ICMP)
            foreach (string host in targets)
            {
                try
                {
                    Stopwatch sw = Stopwatch.StartNew();
                    using (TcpClient tcp = new TcpClient())
                    {
                        Task connectTask = tcp.ConnectAsync(host, 443);
                        Task timeoutTask = Task.Delay(1500);
                        Task finished = await Task.WhenAny(connectTask, timeoutTask);
                        sw.Stop();
                        if (finished == connectTask && tcp.Connected)
                        {
                            _cachedInternetReachable = true;
                            _cachedPingMs = sw.ElapsedMilliseconds;
                            _cachedProbeMethod = "TCP";
                            return;
                        }
                    }
                }
                catch
                {
                }
            }

            _cachedInternetReachable = false;
            _cachedPingMs = null;
            _cachedProbeMethod = "Offline";
        }

        private static async Task<string> FetchPublicIpAsync()
        {
            try
            {
                string ip = await Http.GetStringAsync("https://api.ipify.org");
                if (!string.IsNullOrWhiteSpace(ip) && ip.Length <= 48)
                {
                    return ip.Trim();
                }
            }
            catch
            {
            }
            return string.Empty;
        }

        public List<NetworkAppUsage> InspectActiveConnectionsForTest(bool enableReverseDns, out int totalSockets)
        {
            return SampleActiveApps(enableReverseDns, out totalSockets);
        }

        public string LookupCachedHostname(string ipAddress, bool queueIfMissing)
        {
            return GetOrQueueReverseDns(ipAddress, queueIfMissing);
        }

        private List<NetworkAppUsage> SampleActiveApps(bool enableReverseDns, out int totalSockets)
        {
            List<RawSocketEntry> rawSockets = new List<RawSocketEntry>();
            CollectTcpV4(rawSockets);
            CollectTcpV6(rawSockets);
            CollectUdpV4(rawSockets);
            CollectUdpV6(rawSockets);

            totalSockets = rawSockets.Count;

            // Resolve process identity cleanly once per unique PID
            Dictionary<int, ProcessIdentityInfo> pidMap = new Dictionary<int, ProcessIdentityInfo>();
            for (int i = 0; i < rawSockets.Count; i++)
            {
                int pid = rawSockets[i].Pid;
                if (!pidMap.ContainsKey(pid))
                {
                    pidMap[pid] = ResolveProcessIdentity(pid);
                }
            }

            Dictionary<string, NetworkAppUsage> apps = new Dictionary<string, NetworkAppUsage>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, HashSet<int>> appPids = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, Dictionary<string, NetworkEndpointEntry>> appEndpoints =
                new Dictionary<string, Dictionary<string, NetworkEndpointEntry>>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < rawSockets.Count; i++)
            {
                RawSocketEntry sock = rawSockets[i];
                ProcessIdentityInfo id = pidMap[sock.Pid];

                NetworkAppUsage app;
                if (!apps.TryGetValue(id.GroupKey, out app))
                {
                    app = new NetworkAppUsage
                    {
                        ProcessKey = id.GroupKey,
                        DisplayName = id.DisplayName,
                        Description = id.Description,
                        CompanyName = id.CompanyName,
                        ExecutablePath = id.ExecutablePath,
                        PathAccessDenied = id.PathAccessDenied,
                        PrimaryPid = sock.Pid
                    };
                    apps[id.GroupKey] = app;
                    appPids[id.GroupKey] = new HashSet<int>();
                    appEndpoints[id.GroupKey] = new Dictionary<string, NetworkEndpointEntry>(StringComparer.OrdinalIgnoreCase);
                }
                else if (string.IsNullOrEmpty(app.ExecutablePath) && !string.IsNullOrEmpty(id.ExecutablePath))
                {
                    app.ExecutablePath = id.ExecutablePath;
                    app.PathAccessDenied = id.PathAccessDenied;
                    app.Description = id.Description;
                    app.CompanyName = id.CompanyName;
                    app.PrimaryPid = sock.Pid;
                }

                appPids[id.GroupKey].Add(sock.Pid);
                app.TotalConnectionCount++;
                if (sock.IsEstablished)
                {
                    app.EstablishedCount++;
                }

                string epKey = sock.Protocol + "|" + sock.RemoteAddress + "|" + sock.RemotePort;
                Dictionary<string, NetworkEndpointEntry> eps = appEndpoints[id.GroupKey];
                NetworkEndpointEntry existingEp;
                if (!eps.TryGetValue(epKey, out existingEp))
                {
                    eps[epKey] = new NetworkEndpointEntry
                    {
                        Protocol = sock.Protocol,
                        RemoteAddress = sock.RemoteAddress,
                        RemotePort = sock.RemotePort,
                        LocalPort = sock.LocalPort,
                        ResolvedHostname = GetOrQueueReverseDns(sock.RemoteAddress, enableReverseDns),
                        PortServiceLabel = ResolvePortLabel(sock.RemotePort > 0 ? sock.RemotePort : sock.LocalPort),
                        TcpState = sock.TcpState
                    };
                }
                else if (sock.IsEstablished && !string.Equals(existingEp.TcpState, "Established", StringComparison.Ordinal))
                {
                    existingEp.TcpState = sock.TcpState;
                }
            }

            Dictionary<string, string> nextSignatures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<NetworkAppUsage> result = new List<NetworkAppUsage>();
            foreach (KeyValuePair<string, NetworkAppUsage> kv in apps)
            {
                NetworkAppUsage app = kv.Value;
                HashSet<int> pids = appPids[kv.Key];
                app.Pids = pids.OrderBy(delegate(int p) { return p; }).ToArray();
                if (app.Pids.Length > 0 && app.PrimaryPid == 0)
                {
                    app.PrimaryPid = app.Pids[0];
                }

                List<NetworkEndpointEntry> sortedEps = appEndpoints[kv.Key].Values
                    .OrderByDescending(delegate(NetworkEndpointEntry e)
                    {
                        int score = 0;
                        if (string.Equals(e.TcpState, "Established", StringComparison.Ordinal)) score += 100;
                        if (!string.Equals(e.RemoteAddress, "*", StringComparison.Ordinal) &&
                            !string.Equals(e.RemoteAddress, "127.0.0.1", StringComparison.Ordinal) &&
                            !string.Equals(e.RemoteAddress, "::1", StringComparison.Ordinal))
                        {
                            score += 20;
                        }
                        return score;
                    })
                    .ThenBy(delegate(NetworkEndpointEntry e) { return e.RemotePort; })
                    .Take(6)
                    .ToList();
                app.Endpoints = sortedEps;

                string firstRemote = sortedEps.Count > 0 ? (sortedEps[0].RemoteAddress + ":" + sortedEps[0].RemotePort) : "";
                string sig = app.EstablishedCount + "|" + app.TotalConnectionCount + "|" + firstRemote;
                nextSignatures[app.ProcessKey] = sig;
                string prevSig;
                bool changed = !_prevAppSignatures.TryGetValue(app.ProcessKey, out prevSig) || !string.Equals(prevSig, sig, StringComparison.Ordinal);
                app.HasRecentActivity = changed || app.EstablishedCount > 0;

                result.Add(app);
            }

            _prevAppSignatures.Clear();
            foreach (KeyValuePair<string, string> kv in nextSignatures)
            {
                _prevAppSignatures[kv.Key] = kv.Value;
            }

            return result
                .OrderByDescending(delegate(NetworkAppUsage a) { return a.EstablishedCount; })
                .ThenByDescending(delegate(NetworkAppUsage a) { return a.TotalConnectionCount; })
                .ThenBy(delegate(NetworkAppUsage a) { return a.DisplayName; })
                .Take(8)
                .ToList();
        }

        private void RefreshHostnamesFromCache(List<NetworkAppUsage> apps, bool queueIfMissing)
        {
            if (apps == null) return;
            for (int i = 0; i < apps.Count; i++)
            {
                List<NetworkEndpointEntry> eps = apps[i].Endpoints;
                if (eps == null) continue;
                for (int j = 0; j < eps.Count; j++)
                {
                    if (string.IsNullOrEmpty(eps[j].ResolvedHostname))
                    {
                        eps[j].ResolvedHostname = GetOrQueueReverseDns(eps[j].RemoteAddress, queueIfMissing);
                    }
                }
            }
        }

        private static void CollectTcpV4(List<RawSocketEntry> target)
        {
            int size = 0;
            uint probe = NativeMethods.GetExtendedTcpTable(IntPtr.Zero, ref size, true, NativeMethods.AF_INET, NativeMethods.TCP_TABLE_OWNER_PID_ALL, 0);
            if (probe != NativeMethods.ERROR_INSUFFICIENT_BUFFER && probe != 0)
            {
                return;
            }
            if (size <= 4) return;

            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                uint res = NativeMethods.GetExtendedTcpTable(buffer, ref size, true, NativeMethods.AF_INET, NativeMethods.TCP_TABLE_OWNER_PID_ALL, 0);
                if (res != 0) return;

                int count = Marshal.ReadInt32(buffer);
                int rowSize = Marshal.SizeOf(typeof(NativeMethods.MIB_TCPROW_OWNER_PID));
                IntPtr rowPtr = IntPtr.Add(buffer, 4);

                for (int i = 0; i < count; i++)
                {
                    NativeMethods.MIB_TCPROW_OWNER_PID row = (NativeMethods.MIB_TCPROW_OWNER_PID)Marshal.PtrToStructure(rowPtr, typeof(NativeMethods.MIB_TCPROW_OWNER_PID));
                    rowPtr = IntPtr.Add(rowPtr, rowSize);

                    // Skip Closed (1) and passive Listen (2) sockets so active connections take priority
                    if (row.state == 1 || row.state == 2)
                    {
                        continue;
                    }

                    string remoteIp = new IPAddress(BitConverter.GetBytes(row.remoteAddr)).ToString();
                    int remotePort = DecodeNetworkPort(row.remotePort);
                    int localPort = DecodeNetworkPort(row.localPort);
                    target.Add(new RawSocketEntry
                    {
                        Pid = (int)row.owningPid,
                        Protocol = "TCP",
                        RemoteAddress = remoteIp,
                        RemotePort = remotePort,
                        LocalPort = localPort,
                        TcpState = MapTcpState(row.state),
                        IsEstablished = row.state == 5
                    });
                }
            }
            catch
            {
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static void CollectTcpV6(List<RawSocketEntry> target)
        {
            int size = 0;
            uint probe = NativeMethods.GetExtendedTcpTable(IntPtr.Zero, ref size, true, NativeMethods.AF_INET6, NativeMethods.TCP_TABLE_OWNER_PID_ALL, 0);
            if (probe != NativeMethods.ERROR_INSUFFICIENT_BUFFER && probe != 0)
            {
                return;
            }
            if (size <= 4) return;

            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                uint res = NativeMethods.GetExtendedTcpTable(buffer, ref size, true, NativeMethods.AF_INET6, NativeMethods.TCP_TABLE_OWNER_PID_ALL, 0);
                if (res != 0) return;

                int count = Marshal.ReadInt32(buffer);
                int rowSize = Marshal.SizeOf(typeof(NativeMethods.MIB_TCP6ROW_OWNER_PID));
                IntPtr rowPtr = IntPtr.Add(buffer, 4);

                for (int i = 0; i < count; i++)
                {
                    NativeMethods.MIB_TCP6ROW_OWNER_PID row = (NativeMethods.MIB_TCP6ROW_OWNER_PID)Marshal.PtrToStructure(rowPtr, typeof(NativeMethods.MIB_TCP6ROW_OWNER_PID));
                    rowPtr = IntPtr.Add(rowPtr, rowSize);

                    if (row.state == 1 || row.state == 2)
                    {
                        continue;
                    }

                    string remoteIp = row.remoteAddr != null ? new IPAddress(row.remoteAddr).ToString() : "::";
                    int remotePort = DecodeNetworkPort(row.remotePort);
                    int localPort = DecodeNetworkPort(row.localPort);
                    target.Add(new RawSocketEntry
                    {
                        Pid = (int)row.owningPid,
                        Protocol = "TCPv6",
                        RemoteAddress = remoteIp,
                        RemotePort = remotePort,
                        LocalPort = localPort,
                        TcpState = MapTcpState(row.state),
                        IsEstablished = row.state == 5
                    });
                }
            }
            catch
            {
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static void CollectUdpV4(List<RawSocketEntry> target)
        {
            int size = 0;
            uint probe = NativeMethods.GetExtendedUdpTable(IntPtr.Zero, ref size, true, NativeMethods.AF_INET, NativeMethods.UDP_TABLE_OWNER_PID, 0);
            if (probe != NativeMethods.ERROR_INSUFFICIENT_BUFFER && probe != 0)
            {
                return;
            }
            if (size <= 4) return;

            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                uint res = NativeMethods.GetExtendedUdpTable(buffer, ref size, true, NativeMethods.AF_INET, NativeMethods.UDP_TABLE_OWNER_PID, 0);
                if (res != 0) return;

                int count = Marshal.ReadInt32(buffer);
                int rowSize = Marshal.SizeOf(typeof(NativeMethods.MIB_UDPROW_OWNER_PID));
                IntPtr rowPtr = IntPtr.Add(buffer, 4);

                for (int i = 0; i < count; i++)
                {
                    NativeMethods.MIB_UDPROW_OWNER_PID row = (NativeMethods.MIB_UDPROW_OWNER_PID)Marshal.PtrToStructure(rowPtr, typeof(NativeMethods.MIB_UDPROW_OWNER_PID));
                    rowPtr = IntPtr.Add(rowPtr, rowSize);

                    int localPort = DecodeNetworkPort(row.localPort);
                    if (localPort == 0) continue;

                    target.Add(new RawSocketEntry
                    {
                        Pid = (int)row.owningPid,
                        Protocol = "UDP",
                        RemoteAddress = "*",
                        RemotePort = 0,
                        LocalPort = localPort,
                        TcpState = "Bound",
                        IsEstablished = false
                    });
                }
            }
            catch
            {
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static void CollectUdpV6(List<RawSocketEntry> target)
        {
            int size = 0;
            uint probe = NativeMethods.GetExtendedUdpTable(IntPtr.Zero, ref size, true, NativeMethods.AF_INET6, NativeMethods.UDP_TABLE_OWNER_PID, 0);
            if (probe != NativeMethods.ERROR_INSUFFICIENT_BUFFER && probe != 0)
            {
                return;
            }
            if (size <= 4) return;

            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                uint res = NativeMethods.GetExtendedUdpTable(buffer, ref size, true, NativeMethods.AF_INET6, NativeMethods.UDP_TABLE_OWNER_PID, 0);
                if (res != 0) return;

                int count = Marshal.ReadInt32(buffer);
                int rowSize = Marshal.SizeOf(typeof(NativeMethods.MIB_UDP6ROW_OWNER_PID));
                IntPtr rowPtr = IntPtr.Add(buffer, 4);

                for (int i = 0; i < count; i++)
                {
                    NativeMethods.MIB_UDP6ROW_OWNER_PID row = (NativeMethods.MIB_UDP6ROW_OWNER_PID)Marshal.PtrToStructure(rowPtr, typeof(NativeMethods.MIB_UDP6ROW_OWNER_PID));
                    rowPtr = IntPtr.Add(rowPtr, rowSize);

                    int localPort = DecodeNetworkPort(row.localPort);
                    if (localPort == 0) continue;

                    target.Add(new RawSocketEntry
                    {
                        Pid = (int)row.owningPid,
                        Protocol = "UDPv6",
                        RemoteAddress = "*",
                        RemotePort = 0,
                        LocalPort = localPort,
                        TcpState = "Bound",
                        IsEstablished = false
                    });
                }
            }
            catch
            {
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static int DecodeNetworkPort(uint rawPort)
        {
            return (int)(((rawPort & 0xFF) << 8) | ((rawPort >> 8) & 0xFF));
        }

        private static string MapTcpState(uint state)
        {
            switch (state)
            {
                case 3: return "SynSent";
                case 4: return "SynRcvd";
                case 5: return "Established";
                case 6: return "FinWait1";
                case 7: return "FinWait2";
                case 8: return "CloseWait";
                case 9: return "Closing";
                case 10: return "LastAck";
                case 11: return "TimeWait";
                case 12: return "DeleteTcb";
                default: return "Active";
            }
        }

        private static string ResolvePortLabel(int port)
        {
            switch (port)
            {
                case 20:
                case 21: return "FTP";
                case 22: return "SSH";
                case 25: return "SMTP";
                case 53: return "DNS";
                case 80: return "HTTP";
                case 123: return "NTP";
                case 143: return "IMAP";
                case 443: return "HTTPS";
                case 465:
                case 587: return "SMTPS";
                case 993: return "IMAPS";
                case 1883:
                case 8883: return "MQTT";
                case 1900: return "SSDP";
                case 3306: return "MySQL";
                case 3389: return "RDP";
                case 5353: return "mDNS";
                case 5432: return "Postgres";
                case 6379: return "Redis";
                case 8080:
                case 8443: return "HTTP-Alt";
                case 11434: return "Ollama";
                default: return string.Empty;
            }
        }

        private class ProcessIdentityInfo
        {
            public string GroupKey;
            public string DisplayName;
            public string Description;
            public string CompanyName;
            public string ExecutablePath;
            public bool PathAccessDenied;
        }

        public ProcessIdentitySummary ResolveProcessIdentityForTest(int pid)
        {
            ProcessIdentityInfo info = ResolveProcessIdentity(pid);
            return new ProcessIdentitySummary
            {
                DisplayName = info.DisplayName,
                Description = info.Description,
                CompanyName = info.CompanyName,
                ExecutablePath = info.ExecutablePath,
                PathAccessDenied = info.PathAccessDenied
            };
        }

        public class ProcessIdentitySummary
        {
            public string DisplayName;
            public string Description;
            public string CompanyName;
            public string ExecutablePath;
            public bool PathAccessDenied;
        }

        private ProcessIdentityInfo ResolveProcessIdentity(int pid)
        {
            if (pid == 0)
            {
                return new ProcessIdentityInfo
                {
                    GroupKey = "system-idle",
                    DisplayName = "System Idle",
                    Description = "Windows System Idle Process",
                    CompanyName = "Microsoft Corporation",
                    ExecutablePath = string.Empty,
                    PathAccessDenied = true
                };
            }
            if (pid == 4)
            {
                return new ProcessIdentityInfo
                {
                    GroupKey = "system",
                    DisplayName = "System (NT Kernel)",
                    Description = "Windows Kernel & System Networking",
                    CompanyName = "Microsoft Corporation",
                    ExecutablePath = string.Empty,
                    PathAccessDenied = true
                };
            }

            string rawName = "PID " + pid;
            string exePath = string.Empty;
            bool accessDenied = false;

            try
            {
                using (Process proc = Process.GetProcessById(pid))
                {
                    if (!string.IsNullOrEmpty(proc.ProcessName))
                    {
                        rawName = proc.ProcessName;
                    }
                    try
                    {
                        ProcessModule mod = proc.MainModule;
                        if (mod != null && !string.IsNullOrEmpty(mod.FileName))
                        {
                            exePath = mod.FileName;
                        }
                    }
                    catch
                    {
                        accessDenied = true;
                    }
                }
            }
            catch
            {
                accessDenied = true;
            }

            string friendlyName = ToFriendlyAppName(rawName);
            string desc = GetFallbackDescription(rawName);
            string company = string.Empty;

            if (!string.IsNullOrEmpty(exePath))
            {
                ExeIdentity cachedExe = GetOrReadExeIdentity(exePath);
                if (cachedExe != null)
                {
                    if (!string.IsNullOrEmpty(cachedExe.Description))
                    {
                        desc = cachedExe.Description;
                    }
                    company = cachedExe.CompanyName ?? string.Empty;
                }
            }

            if (string.IsNullOrEmpty(desc))
            {
                desc = friendlyName;
            }

            return new ProcessIdentityInfo
            {
                GroupKey = rawName.ToLowerInvariant(),
                DisplayName = friendlyName,
                Description = desc,
                CompanyName = company,
                ExecutablePath = exePath,
                PathAccessDenied = accessDenied || string.IsNullOrEmpty(exePath)
            };
        }

        private ExeIdentity GetOrReadExeIdentity(string exePath)
        {
            ExeIdentity cached;
            lock (_exeCache)
            {
                if (_exeCache.TryGetValue(exePath, out cached))
                {
                    return cached;
                }
            }

            ExeIdentity info = new ExeIdentity();
            try
            {
                if (File.Exists(exePath))
                {
                    FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(exePath);
                    info.Description = fvi.FileDescription != null ? fvi.FileDescription.Trim() : string.Empty;
                    info.CompanyName = fvi.CompanyName != null ? fvi.CompanyName.Trim() : string.Empty;
                }
            }
            catch
            {
            }

            lock (_exeCache)
            {
                if (_exeCache.Count >= 256)
                {
                    _exeCache.Clear();
                }
                if (_exeCache.Count >= 256)
                {
                    _exeCache.Clear();
                }
                _exeCache[exePath] = info;
            }
            return info;
        }

        private string GetOrQueueReverseDns(string ipStr, bool queueIfMissing)
        {
            if (string.IsNullOrWhiteSpace(ipStr) || string.Equals(ipStr, "*", StringComparison.Ordinal))
            {
                return string.Empty;
            }

            IPAddress addr;
            if (!IPAddress.TryParse(ipStr, out addr))
            {
                return string.Empty;
            }

            if (IPAddress.IsLoopback(addr) || addr.Equals(IPAddress.Any) || addr.Equals(IPAddress.IPv6Any))
            {
                return "localhost";
            }

            if (IsPrivateOrLinkLocal(addr))
            {
                return "Local Network";
            }

            DateTime now = DateTime.UtcNow;
            lock (_dnsLock)
            {
                DnsCacheEntry cached;
                if (_dnsCache.TryGetValue(ipStr, out cached) && cached.ExpiresUtc > now)
                {
                    return cached.Hostname ?? string.Empty;
                }

                if (!queueIfMissing || _dnsInFlight.Contains(ipStr))
                {
                    return string.Empty;
                }
                _dnsInFlight.Add(ipStr);
            }

            Task.Run(async delegate
            {
                string resolved = string.Empty;
                bool acquired = false;
                try
                {
                    acquired = await _dnsGate.WaitAsync(1500);
                    if (acquired)
                    {
                        Task<IPHostEntry> lookupTask = Dns.GetHostEntryAsync(addr);
                        Task delayTask = Task.Delay(1500);
                        Task finished = await Task.WhenAny(lookupTask, delayTask);
                        if (finished == lookupTask && !lookupTask.IsFaulted && lookupTask.Result != null)
                        {
                            string host = lookupTask.Result.HostName;
                            if (!string.IsNullOrWhiteSpace(host) && !string.Equals(host, ipStr, StringComparison.OrdinalIgnoreCase))
                            {
                                resolved = host;
                            }
                        }
                    }
                }
                catch
                {
                }
                finally
                {
                    if (acquired)
                    {
                        _dnsGate.Release();
                    }
                    lock (_dnsLock)
                    {
                        _dnsInFlight.Remove(ipStr);
                        if (_dnsCache.Count >= 512)
                        {
                            _dnsCache.Clear();
                        }
                        if (_dnsCache.Count >= 256)
                        {
                            DateTime cutoff = DateTime.UtcNow;
                            List<string> expired = new List<string>();
                            foreach (KeyValuePair<string, DnsCacheEntry> kv in _dnsCache)
                            {
                                if (kv.Value.ExpiresUtc <= cutoff) expired.Add(kv.Key);
                            }
                            for (int i = 0; i < expired.Count; i++) _dnsCache.Remove(expired[i]);
                            if (_dnsCache.Count >= 256) _dnsCache.Clear();
                        }
                        _dnsCache[ipStr] = new DnsCacheEntry
                        {
                            Hostname = resolved,
                            ExpiresUtc = DateTime.UtcNow.AddMinutes(string.IsNullOrEmpty(resolved) ? 3 : 15)
                        };
                    }
                    if (!string.IsNullOrEmpty(resolved) && ReverseDnsUpdated != null)
                    {
                        try { ReverseDnsUpdated(); } catch { }
                    }
                }
            });

            return string.Empty;
        }

        private static bool IsPrivateOrLinkLocal(IPAddress addr)
        {
            if (addr.AddressFamily == AddressFamily.InterNetwork)
            {
                byte[] b = addr.GetAddressBytes();
                if (b[0] == 10) return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                if (b[0] == 192 && b[1] == 168) return true;
                if (b[0] == 169 && b[1] == 254) return true;
                if (b[0] >= 224) return true; // Multicast / reserved
            }
            else if (addr.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (addr.IsIPv6LinkLocal || addr.IsIPv6SiteLocal || addr.IsIPv6Multicast) return true;
                byte[] b = addr.GetAddressBytes();
                if ((b[0] & 0xFE) == 0xFC) return true; // fc00::/7 Unique Local
            }
            return false;
        }

        private static string ToFriendlyAppName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "Unknown";
            switch (raw.ToLowerInvariant())
            {
                case "chrome": return "Chrome";
                case "msedge": return "Edge";
                case "msedgewebview2": return "WebView2";
                case "firefox": return "Firefox";
                case "brave": return "Brave";
                case "svchost": return "Windows Services";
                case "backgroundtaskhost": return "Background Task Host";
                case "searchhost":
                case "searchapp": return "Windows Search";
                case "windowsterminal": return "Terminal";
                case "powershell": return "PowerShell";
                case "pwsh": return "PowerShell 7";
                case "code": return "VS Code";
                case "spotify": return "Spotify";
                case "telegram": return "Telegram";
                case "discord": return "Discord";
                case "slack": return "Slack";
                case "ollama":
                case "ollama_app": return "Ollama";
                case "node": return "Node.js";
                case "python": return "Python";
                case "docker desktop":
                case "com.docker.backend": return "Docker";
                case "agy":
                case "antigravity": return "Antigravity";
                default:
                    if (raw.Length > 1)
                    {
                        return char.ToUpperInvariant(raw[0]) + raw.Substring(1);
                    }
                    return raw;
            }
        }

        private static string GetFallbackDescription(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            switch (raw.ToLowerInvariant())
            {
                case "svchost": return "Windows System Service Host";
                case "backgroundtaskhost": return "Windows Background Task Host";
                case "msedge": return "Microsoft Edge Browser";
                case "msedgewebview2": return "Microsoft Edge WebView2 Runtime";
                case "chrome": return "Google Chrome";
                case "firefox": return "Mozilla Firefox";
                case "spotify": return "Spotify Streaming Client";
                case "ollama":
                case "ollama_app": return "Ollama Local AI Service";
                case "vmmemwsl":
                case "vmmem": return "WSL2 Virtual Machine";
                case "node": return "Node.js JavaScript Runtime";
                case "python": return "Python Interpreter";
                case "code": return "Visual Studio Code";
                case "antigravity":
                case "agy": return "Antigravity Agent IDE";
                default: return string.Empty;
            }
        }

        public void Dispose()
        {
            try
            {
                _dnsGate.Dispose();
            }
            catch
            {
            }
        }
    }
}
