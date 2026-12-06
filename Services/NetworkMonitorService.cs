using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using Pebble.Models;

namespace Pebble.Services
{
    public interface INetworkMonitor
    {
        Task<NetworkSnapshot> SampleAsync(bool includePublicIp, bool forceProbe);
    }

    public class NetworkMonitorService : INetworkMonitor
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

        public Task<NetworkSnapshot> SampleAsync(bool includePublicIp)
        {
            return SampleAsync(includePublicIp, false);
        }

        public Task<NetworkSnapshot> SampleAsync(bool includePublicIp, bool forceProbe)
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
    }
}
