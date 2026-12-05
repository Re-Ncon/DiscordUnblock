namespace DiscordUnblock;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        Log.TrimIfLarge();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("КРАХ: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write("Ошибка задачи: " + e.Exception); e.SetObserved(); };
        var cmd = args.FirstOrDefault()?.ToLowerInvariant();
        try
        {
            switch (cmd)
            {
                case "--uninstall":           // вызывается деинсталлятором
                    Controller.StopAll();
                    Controller.StopWinDivert();
                    return 0;
                case "--stop-for-update":     // перед обновлением: освободить winws.exe, сохранив state.json
                    ZapretEngine.Disable();
                    try { AwgEngine.Disable(); } catch { }
                    Controller.StopWinDivert();
                    return 0;
                case "--restore":             // после установки/обновления: вернуть прежний режим
                    Controller.Restore();
                    return 0;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"{cmd}: {ex.Message}");
            return 1;
        }

        using var mutex = new Mutex(true, @"Global\DiscordUnblock.UI", out var first);
        if (!first)
        {
            MessageBox.Show("Программа уже запущена.", "Discord Unblock", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            Log.Write("ОШИБКА интерфейса: " + e.Exception);
            MessageBox.Show(e.Exception.Message + "\n\nПодробности в логе. Нажмите «Выгрузить логи» и пришлите файл.",
                "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        Log.Write($"Запуск {Application.ProductVersion}, Windows {Environment.OSVersion.Version}");
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }
}
