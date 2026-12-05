namespace DiscordUnblock;

public static class Log
{
    private static readonly object Sync = new();
    public static event Action<string>? Line;

    public static void Write(string text)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {text}";
        lock (Sync)
        {
            try
            {
                Directory.CreateDirectory(Paths.DataDir);
                File.AppendAllText(Paths.LogFile, line + Environment.NewLine);
            }
            catch { /* лог не критичен */ }
        }
        Line?.Invoke(line);
    }

    public static void TrimIfLarge()
    {
        try
        {
            var fi = new FileInfo(Paths.LogFile);
            if (fi.Exists && fi.Length > 1_000_000)
            {
                var tail = File.ReadAllLines(Paths.LogFile).TakeLast(2000).ToArray();
                File.WriteAllLines(Paths.LogFile, tail);
            }
        }
        catch { }
    }
}
