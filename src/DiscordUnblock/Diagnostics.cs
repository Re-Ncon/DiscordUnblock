using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace DiscordUnblock;

/// <summary>
/// «Выгрузить логи»: один zip со всем, что нужно для отладки на расстоянии.
/// Приватные ключи AmneziaWG вырезаются.
/// </summary>
public static class Diagnostics
{
    public static string DefaultFileName => $"DiscordUnblock-logs-{DateTime.Now:yyyyMMdd-HHmm}.zip";

    public static async Task ExportAsync(string zipPath, Profile p)
    {
        Log.Write("Сбор диагностики…");
        var tmp = Path.Combine(Path.GetTempPath(), "DiscordUnblock-diag-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            void Put(string name, string text) => File.WriteAllText(Path.Combine(tmp, name), text, Encoding.UTF8);
            void Copy(string src, string name) { try { if (File.Exists(src)) File.Copy(src, Path.Combine(tmp, name), true); } catch { } }

            Put("system.txt", SystemInfo(p));
            Copy(Paths.StateFile, "state.json");
            Copy(Paths.DomainsFile, "list-discord.txt");
            Copy(Paths.IpsetFile, "ipset-discord.txt");
            Put("profile-effective.json", p.ToJson());
            if (File.Exists(Paths.AwgSourceConf)) Put("awg-source.conf", RedactKeys(File.ReadAllText(Paths.AwgSourceConf)));
            if (File.Exists(Paths.AwgTunnelConf)) Put("awg-tunnel.conf", RedactKeys(File.ReadAllText(Paths.AwgTunnelConf)));

            if (AwgEngine.IsInstalled) Put("awg-show.txt", AwgEngine.Show());
            Put("winws-dryrun.txt", await Task.Run(() => DryRunAll(p)));
            Put("dns.txt", await DnsInfo(p));

            var check = await Checker.RunAsync(p);
            Put("check-now.txt", $"Проверка сейчас: {check.Summary}{Environment.NewLine}{check}");

            Put("ipconfig.txt", Run("ipconfig.exe", "/all"));
            Put("route.txt", Run("route.exe", "print -4"));
            Put("netsh-proxy.txt", Run("netsh.exe", "winhttp show proxy"));
            Put("services.txt", Run("sc.exe", $"qc {ZapretEngine.ServiceName}") + Environment.NewLine +
                                Run("sc.exe", "query WinDivert") + Environment.NewLine +
                                Run("sc.exe", $"query \"{AwgEngine.ServiceName}\""));
            Put("processes.txt", string.Join(Environment.NewLine,
                Process.GetProcesses().Select(x => x.ProcessName).Distinct().OrderBy(x => x)));

            // лог копируем последним, чтобы в нём был и сам сбор
            Log.Write("Диагностика собрана");
            Copy(Paths.LogFile, "log.txt");

            if (File.Exists(zipPath)) File.Delete(zipPath);
            ZipFile.CreateFromDirectory(tmp, zipPath, CompressionLevel.Optimal, false);
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    private static string SystemInfo(Profile p)
    {
        var sb = new StringBuilder();
        var st = State.Load();
        sb.AppendLine($"Время:        {DateTime.Now:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine($"Программа:    {Application.ProductVersion}");
        sb.AppendLine($"Windows:      {Environment.OSVersion.VersionString} ({(Environment.Is64BitOperatingSystem ? "x64" : "x86")})");
        sb.AppendLine($"Папка:        {Paths.AppDir}");
        sb.AppendLine($"Режим:        {st.Mode}, стратегия: {st.StrategyId}");
        sb.AppendLine($"Профиль:      {p.Name} v{p.Version} ({(File.Exists(Paths.ProfileFile) ? "импортирован" : "встроенный")}){(p.FallbackActive ? ", ЗАПАСНОЙ фильтр" : "")}");
        sb.AppendLine();
        sb.AppendLine($"Служба zapret:     {StateName(ServiceManager.QueryState(ZapretEngine.ServiceName))}");
        sb.AppendLine($"Драйвер WinDivert: {StateName(ServiceManager.QueryState("WinDivert"))}");
        sb.AppendLine($"Туннель AWG:       {StateName(ServiceManager.QueryState(AwgEngine.ServiceName))}");
        sb.AppendLine($"AmneziaWG exe:     {AwgEngine.FindExe() ?? "не установлен"}");
        sb.AppendLine();
        sb.AppendLine("Файлы движка:");
        if (Directory.Exists(Paths.EngineDir))
            foreach (var f in Directory.GetFiles(Paths.EngineDir))
                sb.AppendLine($"   {Path.GetFileName(f),-20} {new FileInfo(f).Length}");
        else sb.AppendLine("   ПАПКИ engine НЕТ");
        sb.AppendLine($"   fake-файлов: {(Directory.Exists(Paths.FakeDir) ? Directory.GetFiles(Paths.FakeDir).Length : 0)}");
        sb.AppendLine();
        var conflicts = ZapretEngine.FindConflicts();
        sb.AppendLine("Конфликты: " + (conflicts.Count == 0 ? "нет" : string.Join("; ", conflicts)));
        var vpns = OtherVpn.Active();
        sb.AppendLine("Другие VPN: " + (vpns.Count == 0 ? "нет" : string.Join("; ", vpns)));
        foreach (var name in new[] { "GoodbyeDPI", "zapret", "winws1", "winws2", "AmneziaWGManager", "WireGuardManager" })
        {
            var s = ServiceManager.QueryState(name);
            if (s != null) sb.AppendLine($"   служба {name}: {StateName(s)}");
        }
        sb.AppendLine();
        var cur = p.FindStrategy(st.StrategyId);
        if (cur != null) { sb.AppendLine("Аргументы winws:"); sb.AppendLine(p.BuildArgs(cur)); }
        return sb.ToString();
    }

    private static string DryRunAll(Profile p)
    {
        if (!ZapretEngine.EngineAvailable) return "winws.exe отсутствует";
        // при работающей службе winws отказывается стартовать второй копией («already running») — это не ошибка
        if (ZapretEngine.IsRunning) return "пропущено: служба winws работает (значит, параметры текущей стратегии корректны)";
        var sb = new StringBuilder();
        foreach (var s in p.Strategies!)
        {
            try
            {
                var (ok, output) = ZapretEngine.DryRun(p, s);
                sb.AppendLine($"[{(ok ? "OK" : "ОШИБКА")}] {s.Id}");
                if (!ok) sb.AppendLine(output);
            }
            catch (Exception ex) { sb.AppendLine($"[ИСКЛЮЧЕНИЕ] {s.Id}: {ex.Message}"); }
        }
        return sb.ToString();
    }

    private static async Task<string> DnsInfo(Profile p)
    {
        var hosts = new[] { "discord.com", "gateway.discord.gg", "cdn.discordapp.com", "www.youtube.com", "redirector.googlevideo.com", "i.ytimg.com" }
            .Concat(p.ResolveHosts!).Distinct();
        var lines = await Task.WhenAll(hosts.Select(async h =>
        {
            try
            {
                var a = await Dns.GetHostAddressesAsync(h).WaitAsync(TimeSpan.FromSeconds(5));
                return $"{h,-40} {string.Join(", ", a.Where(x => x.AddressFamily == AddressFamily.InterNetwork))}";
            }
            catch (Exception ex) { return $"{h,-40} ОШИБКА {ex.Message}"; }
        }));
        return string.Join(Environment.NewLine, lines);
    }

    private static string RedactKeys(string conf) =>
        Regex.Replace(conf, @"^(\s*(PrivateKey|PresharedKey)\s*=\s*).*$", "$1<скрыто>",
            RegexOptions.Multiline | RegexOptions.IgnoreCase);

    private static string StateName(uint? s) => s switch
    {
        null => "нет",
        ServiceManager.Running => "работает",
        ServiceManager.Stopped => "остановлена",
        ServiceManager.StartPending => "запускается",
        ServiceManager.StopPending => "останавливается",
        _ => s.ToString()!,
    };

    private static Encoding Oem
    {
        get
        {
            try { return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
            catch { return Encoding.UTF8; }
        }
    }

    private static string Run(string exe, string args)
    {
        try
        {
            using var pr = Process.Start(new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Oem,
                StandardErrorEncoding = Oem,
            })!;
            var o = pr.StandardOutput.ReadToEndAsync();
            var e = pr.StandardError.ReadToEndAsync();
            pr.WaitForExit(15000);
            return $"> {exe} {args}{Environment.NewLine}{o.Result}{e.Result}";
        }
        catch (Exception ex) { return $"> {exe} {args}: {ex.Message}"; }
    }
}
