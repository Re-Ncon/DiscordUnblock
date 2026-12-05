namespace DiscordUnblock;

/// <summary>Все пути в одном месте.</summary>
public static class Paths
{
    /// <summary>Папка установки (Program Files\DiscordUnblock).</summary>
    public static string AppDir => AppContext.BaseDirectory;

    public static string EngineDir => Path.Combine(AppDir, "engine");
    public static string Winws => Path.Combine(EngineDir, "winws.exe");
    /// <summary>Папка с fake-пакетами (*.bin). Заканчивается на '\'.</summary>
    public static string FakeDir => Path.Combine(EngineDir, "files") + Path.DirectorySeparatorChar;

    public static string DefaultProfile => Path.Combine(AppDir, "profile.default.json");

    /// <summary>Изменяемые данные: C:\ProgramData\DiscordUnblock.</summary>
    public static string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "DiscordUnblock");

    public static string ProfileFile => Path.Combine(DataDir, "profile.json");
    public static string StateFile => Path.Combine(DataDir, "state.json");
    public static string LogFile => Path.Combine(DataDir, "log.txt");

    public static string ListsDir => Path.Combine(DataDir, "lists");
    public static string DomainsFile => Path.Combine(ListsDir, "list-discord.txt");
    public static string IpsetFile => Path.Combine(ListsDir, "ipset-discord.txt");

    public static string AwgDir => Path.Combine(DataDir, "awg");
    /// <summary>Конфиг AmneziaWG в том виде, как его загрузил пользователь.</summary>
    public static string AwgSourceConf => Path.Combine(AwgDir, "source.conf");
    /// <summary>Переписанный конфиг (только IP Discord). Имя файла = имя туннеля.</summary>
    public static string AwgTunnelConf => Path.Combine(AwgDir, AwgEngine.TunnelName + ".conf");
}
