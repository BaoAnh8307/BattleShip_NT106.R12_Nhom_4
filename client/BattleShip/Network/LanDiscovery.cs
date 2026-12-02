using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace BattleShip.Network;

public sealed record LanServer(Guid Instance, string Name, IPEndPoint Endpoint)
{
    public override string ToString() => $"{Name} ({Endpoint})";
}

public static class LanDiscovery
{
    private const int Port = 5001;

    public static async Task<LanServer[]> FindAsync(CancellationToken token)
    {
        var probes = new List<Task<List<LanServer>>>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;
            foreach (var addr in nic.GetIPProperties().UnicastAddresses)
            {
                if (addr.Address.AddressFamily != AddressFamily.InterNetwork || addr.PrefixLength >= 31) continue;
                var broadcast = addr.Address.GetAddressBytes();
                var mask = addr.IPv4Mask.GetAddressBytes();
                for (int i = 0; i < broadcast.Length; i++)
                    broadcast[i] = (byte)(broadcast[i] | ~mask[i]);
                probes.Add(ProbeAsync(addr.Address, new IPAddress(broadcast), token));
            }
        }
        var replies = (await Task.WhenAll(probes)).SelectMany(group => group).DistinctBy(s => s.Instance).ToArray();
        if (replies.Length > 0) return replies;
        return (await ProbeAsync(IPAddress.Loopback, IPAddress.Loopback, token)).DistinctBy(s => s.Instance).ToArray();
    }

    private static async Task<List<LanServer>> ProbeAsync(IPAddress local, IPAddress target, CancellationToken token)
    {
        var servers = new List<LanServer>();
        string nonce = Guid.NewGuid().ToString("N");
        var query = Encoding.ASCII.GetBytes($"BATTLESHIP_DISCOVER/1 {nonce}");
        try
        {
            using var udp = new UdpClient(new IPEndPoint(local, 0)) { EnableBroadcast = true };
            for (int attempt = 0; attempt < 2; attempt++)
            {
                await udp.SendAsync(query, new IPEndPoint(target, Port), token);
                using var window = CancellationTokenSource.CreateLinkedTokenSource(token);
                window.CancelAfter(700);
                try
                {
                    while (true)
                    {
                        var reply = await udp.ReceiveAsync(window.Token);
                        if (reply.Buffer.Length > 256) continue;
                        var fields = Encoding.UTF8.GetString(reply.Buffer).Split(' ', 5);
                        if (fields.Length == 5 && fields[0] == "BATTLESHIP_SERVER/1" && fields[1] == nonce
                            && Guid.TryParseExact(fields[3], "N", out var instance)
                            && ushort.TryParse(fields[2], out var port) && port > 0)
                            servers.Add(new LanServer(instance, fields[4], new IPEndPoint(reply.RemoteEndPoint.Address, port)));
                    }
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                if (servers.Count > 0) break;
            }
        }
        catch (SocketException) { /* Các card mạng khác vẫn có thể nhận phản hồi. */ }
        return servers;
    }
}
