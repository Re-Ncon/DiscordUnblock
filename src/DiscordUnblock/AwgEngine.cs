using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DiscordUnblock;

/// <summary>
/// VPN через AmneziaWG, но только для Discord: AllowedIPs заменяются на подсети/адреса Discord,
/// строка DNS убирается — остальной интернет и DNS идут как обычно.
/// </summary>
public static class AwgEngine
{
    public const string TunnelName = "discord-unblock";
    public static string ServiceName => "AmneziaWGTunnel$" + TunnelName;

    public static string? FindExe()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        foreach (var p in new[]
                 {
                     Path.Combine(pf, "AmneziaWG", "amneziawg.exe"),
                     Path.Combine(Paths.AppDir, "awg", "amneziawg.exe"),
                 })
            if (File.Exists(p)) return p;
        return null;
    }

    public static bool HasConf => File.Exists(Paths.AwgSourceConf);
    public static bool IsRunning => ServiceManager.QueryState(ServiceName) == ServiceManager.Running;
    public static bool IsInstalled => ServiceManager.Exists(ServiceName);

    public static void Import(string path)
    {
        var text = File.ReadAllText(path);
        if (!text.Contains("[Interface]", StringComparison.OrdinalIgnoreCase) ||
            !text.Contains("[Peer]", StringComparison.OrdinalIgnoreCase) ||
            !text.Contains("PrivateKey", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Это не конфиг WireGuard/AmneziaWG (нет [Interface]/[Peer]/PrivateKey).");
        Directory.CreateDirectory(Paths.AwgDir);
        File.WriteAllText(Paths.AwgSourceConf, text);
        Log.Write($"AmneziaWG: загружен конфиг {Path.GetFileName(path)}");
    }

    /// <summary>Собрать конфиг туннеля только для IP Discord.</summary>
    public static int BuildTunnelConf(Profile p)
    {
        if (!HasConf) throw new FileNotFoundException("Сначала загрузите .conf от AmneziaWG.");

        var allowed = new SortedSet<string>(p.IpRanges!.Select(x => x.Trim()).Where(x => x.Contains('/')),
            StringComparer.Ordinal);

        // Текущие IP доменов Discord (они на Cloudflare/Google и могут меняться)
        var hosts = p.Domains!.Concat(p.ResolveHosts!).Distinct().ToList();
        var tasks = hosts.Select(h => Task.Run(async () =>
        {
            try { return await Dns.GetHostAddressesAsync(h).WaitAsync(TimeSpan.FromSeconds(5)); }
            catch { return Array.Empty<IPAddress>(); }
        })).ToArray();
        Task.WaitAll(tasks, TimeSpan.FromSeconds(8));
        foreach (var t in tasks.Where(t => t.IsCompletedSuccessfully))
            foreach (var ip in t.Result.Where(a => a.AddressFamily == AddressFamily.InterNetwork))
                allowed.Add(ip + "/32");

        var src = File.ReadAllLines(Paths.AwgSourceConf);

        // Свой список адресов из конфига (если это не «весь интернет») — добавляем к нашему:
        // готовые конфиги часто уже содержат нужные сети (например, Google Cloud для голоса Discord).
        var own = src.Select(l => l.Trim())
            .Where(l => l.Split('=', 2)[0].Trim().Equals("AllowedIPs", StringComparison.OrdinalIgnoreCase) && l.Contains('='))
            .SelectMany(l => l.Split('=', 2)[1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(x => x.Contains('/'))
            .ToList();
        var fullTunnel = own.Any(x => x is "0.0.0.0/0" or "::/0" or "0.0.0.0/1" or "128.0.0.0/1");
        if (own.Count > 0 && !fullTunnel)
        {
            foreach (var x in own) allowed.Add(x);
            Log.Write($"AmneziaWG: из конфига взято {own.Count} своих сетей");
        }

        // Адрес сервера VPN не должен попасть в туннель, иначе туннель зациклится
        var endpoint = src.Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith("Endpoint", StringComparison.OrdinalIgnoreCase) && l.Contains('='))
            ?.Split('=', 2)[1].Trim();
        var epHost = endpoint is null ? null : endpoint[..Math.Max(0, endpoint.LastIndexOf(':'))].Trim('[', ']');
        if (!string.IsNullOrEmpty(epHost) && IPAddress.TryParse(epHost, out var epIp) && epIp.AddressFamily == AddressFamily.InterNetwork)
        {
            allowed.Remove(epIp + "/32");
            var hit = allowed.FirstOrDefault(cidr => InCidr(epIp, cidr));
            if (hit != null) Log.Write($"ВНИМАНИЕ: адрес сервера VPN {epIp} попадает в сеть {hit} — туннель может не работать");
        }

        var sb = new StringBuilder();
        var section = "";
        foreach (var raw in src)
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                section = line.ToLowerInvariant();
                sb.AppendLine(raw);
                if (section == "[peer]") sb.AppendLine("AllowedIPs = " + string.Join(", ", allowed));
                continue;
            }
            var key = line.Split('=', 2)[0].Trim().ToLowerInvariant();
            if (section == "[interface]" && key == "dns") continue;          // не трогаем системный DNS
            if (section == "[peer]" && key == "allowedips") continue;        // заменено выше
            sb.AppendLine(raw);
        }

        Directory.CreateDirectory(Paths.AwgDir);
        File.WriteAllText(Paths.AwgTunnelConf, sb.ToString());
        return allowed.Count;
    }

    private static bool InCidr(IPAddress ip, string cidr)
    {
        var parts = cidr.Split('/');
        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var net) || net.AddressFamily != AddressFamily.InterNetwork
            || !int.TryParse(parts[1], out var bits)) return false;
        uint U(IPAddress a) { var b = a.GetAddressBytes(); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
        var mask = bits == 0 ? 0u : uint.MaxValue << (32 - bits);
        return (U(ip) & mask) == (U(net) & mask);
    }

    /// <summary>awg.exe (аналог wg.exe) рядом с amneziawg.exe — для проверки рукопожатия.</summary>
    public static string? FindCli()
    {
        var exe = FindExe();
        if (exe == null) return null;
        var dir = Path.GetDirectoryName(exe)!;
        foreach (var n in new[] { "awg.exe", "wg.exe" })
            if (File.Exists(Path.Combine(dir, n))) return Path.Combine(dir, n);
        return null;
    }

    /// <summary>Вывод «awg show» по нашему туннелю (без приватного ключа).</summary>
    public static string Show()
    {
        var cli = FindCli();
        if (cli == null) return "awg.exe не найден";
        return RunOut(cli, $"show {TunnelName}");
    }

    /// <summary>Есть ли рукопожатие с сервером: ждём до timeoutMs.</summary>
    public static bool? WaitHandshake(int timeoutMs)
    {
        var cli = FindCli();
        if (cli == null) return null;
        var until = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < until)
        {
            var o = RunOut(cli, $"show {TunnelName} latest-handshakes");
            foreach (var line in o.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Split('\t', ' ');
                if (parts.Length >= 2 && long.TryParse(parts[^1].Trim(), out var ts) && ts > 0) return true;
            }
            Thread.Sleep(1000);
        }
        return false;
    }

    private static string RunOut(string exe, string args)
    {
        try
        {
            using var pr = Process.Start(new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardError = true, RedirectStandardOutput = true,
            })!;
            var o = pr.StandardOutput.ReadToEndAsync();
            var e = pr.StandardError.ReadToEndAsync();
            pr.WaitForExit(10000);
            return (o.Result + e.Result).Trim();
        }
        catch (Exception ex) { return ex.Message; }
    }

    public static void Enable(Profile p)
    {
        var exe = FindExe() ?? throw new FileNotFoundException(
            "AmneziaWG не установлен. Переустановите программу с галочкой «Установить AmneziaWG» " +
            "или поставьте его с github.com/amnezia-vpn/amneziawg-windows-client/releases");
        var n = BuildTunnelConf(p);
        Log.Write($"AmneziaWG: в туннель идут только адреса Discord/YouTube ({n} сетей), DNS не меняется");
        Disable();
        Run(exe, $"/installtunnelservice \"{Paths.AwgTunnelConf}\"");
        if (!ServiceManager.WaitState(ServiceName, ServiceManager.Running, 15000))
            throw new Exception("Туннель AmneziaWG не поднялся. Проверьте конфиг (ключи, Endpoint) — " +
                                "он должен работать в самом AmneziaWG.");

        Log.Write("AmneziaWG: жду ответа сервера (рукопожатие)…");
        var hs = WaitHandshake(15000);
        if (hs == true) Log.Write("AmneziaWG: сервер ответил, туннель работает");
        else if (hs == null) Log.Write("AmneziaWG: awg.exe не найден — проверить ответ сервера нельзя");
        else
        {
            Log.Write("AmneziaWG: сервер НЕ ответил за 15 с. Вывод awg show:" + Environment.NewLine + Show());
            Disable();
            throw new Exception("Сервер VPN не отвечает — туннель выключен, чтобы Discord не остался без связи.\n\n" +
                                "• Выключите другие VPN (Happ, WARP, AmneziaVPN, Check Point) и попробуйте снова\n" +
                                "• Проверьте этот .conf в самом приложении AmneziaWG — если и там нет «рукопожатия», " +
                                "конфиг нерабочий или сервер заблокирован, нужен другой");
        }
    }

    public static void Disable()
    {
        if (!IsInstalled) return;
        var exe = FindExe();
        if (exe != null)
        {
            try { Run(exe, $"/uninstalltunnelservice {TunnelName}"); } catch (Exception ex) { Log.Write(ex.Message); }
            var until = Environment.TickCount64 + 10000;
            while (IsInstalled && Environment.TickCount64 < until) Thread.Sleep(200);
        }
        if (IsInstalled) ServiceManager.Remove(ServiceName);
        Log.Write("AmneziaWG: туннель выключен");
    }

    private static void Run(string exe, string args)
    {
        using var pr = Process.Start(new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true,
        })!;
        var err = pr.StandardError.ReadToEndAsync();
        if (!pr.WaitForExit(30000)) { pr.Kill(); throw new TimeoutException("amneziawg.exe не ответил"); }
        if (pr.ExitCode != 0) throw new Exception($"amneziawg.exe {args.Split(' ')[0]}: код {pr.ExitCode} {err.Result}".Trim());
    }
}
