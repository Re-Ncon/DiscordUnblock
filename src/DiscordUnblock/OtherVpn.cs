using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DiscordUnblock;

/// <summary>
/// Чужие VPN/прокси-туннели, которые мешают обходу и путают проверки:
/// весь трафик может уходить в них, а zapret тогда обрабатывает уже не то.
/// </summary>
public static class OtherVpn
{
    private static readonly (string pattern, string name)[] Known =
    {
        ("happ", "Happ (xray)"),
        ("xray", "xray"),
        ("v2ray", "v2ray"),
        ("sing-box", "sing-box"),
        ("singbox", "sing-box"),
        ("hiddify", "Hiddify"),
        ("nekobox", "NekoBox"),
        ("clash", "Clash"),
        ("outline", "Outline"),
        ("cloudflare warp", "Cloudflare WARP"),
        ("cloudflarewarp", "Cloudflare WARP"),
        ("check point", "Check Point VPN"),
        ("amneziavpn", "AmneziaVPN"),
        ("tap-windows", "OpenVPN/TAP"),
        ("openvpn", "OpenVPN"),
        ("wireguard tunnel", "WireGuard"),
        ("forticlient", "FortiClient"),
        ("cisco anyconnect", "Cisco AnyConnect"),
    };

    /// <summary>Активные (Up, с IPv4-адресом) чужие туннели.</summary>
    public static List<string> Active()
    {
        var res = new List<string>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                var text = (ni.Name + " " + ni.Description).ToLowerInvariant();
                if (text.Contains(AwgEngine.TunnelName)) continue; // наш собственный туннель
                var hit = Known.FirstOrDefault(k => text.Contains(k.pattern));
                if (hit.name == null) continue;
                var props = ni.GetIPProperties();
                var v4 = props.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork);
                if (v4 == null) continue;
                var defRoute = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork);
                res.Add($"{hit.name} — адаптер «{ni.Name}» ({v4.Address}){(defRoute ? ", через него может идти весь интернет" : "")}");
            }
        }
        catch (Exception ex) { res.Add("не удалось проверить адаптеры: " + ex.Message); }
        return res;
    }
}
