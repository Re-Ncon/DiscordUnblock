using System.Collections.Concurrent;
using System.Diagnostics;

namespace DiscordUnblock;

/// <summary>
/// Обход DPI через winws (zapret). WinDivert перехватывает только порты из "wf",
/// а десинхронизация применяется только к доменам из hostlist и голосовому протоколу Discord.
/// </summary>
public static class ZapretEngine
{
    public const string ServiceName = "DiscordUnblock";

    public static bool EngineAvailable => File.Exists(Paths.Winws);
    public static bool IsRunning => ServiceManager.QueryState(ServiceName) == ServiceManager.Running;
    public static bool IsInstalled => ServiceManager.Exists(ServiceName);

    private static void EnsureEngine()
    {
        if (!EngineAvailable)
            throw new FileNotFoundException(
                $"Не найден {Paths.Winws}. Скорее всего его удалил антивирус — добавьте папку программы в исключения и переустановите.");
    }

    public static void Enable(Profile p, Strategy s)
    {
        try { EnableOnce(p, s); }
        catch (Exception ex) when (p.CanFallback)
        {
            Log.Write($"Основной фильтр не запустился ({ex.Message}). Пробую запасной фильтр (без расширенного голоса)…");
            p.FallbackActive = true;
            EnableOnce(p, s);
        }
    }

    private static void EnableOnce(Profile p, Strategy s)
    {
        EnsureEngine();
        p.WriteLists();
        var args = p.BuildArgs(s);
        Log.Write($"zapret: стратегия «{s.Name}»");
        ServiceManager.Remove(ServiceName);
        ServiceManager.Create(ServiceName, "Discord + YouTube Unblock (zapret)",
            "Обход блокировки Discord и YouTube. Затрагивает только их трафик.",
            $"\"{Paths.Winws}\" {args}", autoStart: true);
        ServiceManager.Start(ServiceName);
        if (!ServiceManager.WaitState(ServiceName, ServiceManager.Running, 5000))
        {
            LogDryRun(p, s);
            throw new Exception("Служба winws не запустилась. Возможные причины: антивирус удалил WinDivert, " +
                                "либо уже запущен другой zapret / GoodbyeDPI.");
        }
        Thread.Sleep(800);
        if (!IsRunning)
        {
            LogDryRun(p, s);
            throw new Exception("winws сразу завершился — вероятно, стратегия содержит неверные параметры. " +
                                "Нажмите «Проверить параметры» для подробностей.");
        }
    }

    private static void LogDryRun(Profile p, Strategy s)
    {
        try
        {
            var (ok, output) = DryRun(p, s);
            Log.Write($"winws --dry-run: {(ok ? "параметры в порядке" : "ОШИБКА")}{Environment.NewLine}{output}");
        }
        catch (Exception ex) { Log.Write("winws --dry-run не запустился: " + ex.Message); }
    }

    public static void Disable()
    {
        if (IsInstalled) Log.Write("zapret: служба остановлена");
        ServiceManager.Remove(ServiceName);
    }

    /// <summary>Тестовый запуск winws (для автоподбора). Возвращает процесс; вызывающий обязан его убить.</summary>
    public static TestRun StartTest(Profile p, Strategy s)
    {
        EnsureEngine();
        p.WriteLists();
        return new TestRun(Paths.Winws, p.BuildArgs(s));
    }

    /// <summary>winws --dry-run: проверка синтаксиса параметров без запуска.</summary>
    public static (bool ok, string output) DryRun(Profile p, Strategy s)
    {
        EnsureEngine();
        p.WriteLists();
        using var run = new TestRun(Paths.Winws, "--dry-run " + p.BuildArgs(s));
        var exited = run.Process.WaitForExit(10000);
        Thread.Sleep(100);
        return (exited && run.Process.ExitCode == 0, run.Output);
    }

    /// <summary>Другие программы на WinDivert мешают друг другу — предупреждаем.</summary>
    public static List<string> FindConflicts()
    {
        var res = new List<string>();
        foreach (var name in new[] { "winws", "goodbyedpi", "zapret", "byedpi", "ciadpi" })
        {
            foreach (var pr in Process.GetProcessesByName(name))
            {
                string? path = null;
                try { path = pr.MainModule?.FileName; } catch { }
                if (path != null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(Paths.Winws),
                        StringComparison.OrdinalIgnoreCase)) continue;
                res.Add($"процесс {pr.ProcessName}.exe (PID {pr.Id}){(path != null ? " — " + path : "")}");
            }
        }
        foreach (var svc in new[] { "GoodbyeDPI", "zapret", "winws1", "winws2" })
            if (ServiceManager.QueryState(svc) == ServiceManager.Running)
                res.Add($"служба {svc}");
        return res;
    }

    public sealed class TestRun : IDisposable
    {
        public Process Process { get; }
        private readonly ConcurrentQueue<string> _lines = new();

        public TestRun(string exe, string args)
        {
            Process = new Process
            {
                StartInfo = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(exe)!,
                },
                EnableRaisingEvents = true,
            };
            Process.OutputDataReceived += (_, e) => Add(e.Data);
            Process.ErrorDataReceived += (_, e) => Add(e.Data);
            Process.Start();
            Process.BeginOutputReadLine();
            Process.BeginErrorReadLine();
        }

        private void Add(string? l)
        {
            if (l is null) return;
            _lines.Enqueue(l);
            while (_lines.Count > 200) _lines.TryDequeue(out _);
        }

        public string Output => string.Join(Environment.NewLine, _lines);
        public bool Alive => !Process.HasExited;

        public void Dispose()
        {
            try { if (!Process.HasExited) { Process.Kill(true); Process.WaitForExit(3000); } } catch { }
            Process.Dispose();
        }
    }
}

