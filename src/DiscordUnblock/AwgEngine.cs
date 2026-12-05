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

    public static void Enable(Profile p)
    {
        var exe = FindExe() ?? throw new FileNotFoundException(
            "AmneziaWG не установлен. Переустановите программу с галочкой «Установить AmneziaWG» " +
            "или поставьте его с github.com/amnezia-vpn/amneziawg-windows-client/releases");
        var n = BuildTunnelConf(p);
        Log.Write($"AmneziaWG: в туннель идут только Discord-адреса ({n} маршрутов), DNS не меняется");
        Disable();
        Run(exe, $"/installtunnelservice \"{Paths.AwgTunnelConf}\"");
        if (!ServiceManager.WaitState(ServiceName, ServiceManager.Running, 15000))
            throw new Exception("Туннель AmneziaWG не поднялся. Проверьте конфиг (ключи, Endpoint) — " +
                                "он должен работать в самом AmneziaWG.");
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
