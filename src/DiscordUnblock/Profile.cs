using System.Text.Encodings.Web;
using System.Text.Json;

namespace DiscordUnblock;

public sealed class Strategy
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Блоки фильтров winws для TCP; соединяются через --new вместе с CommonBlocks.</summary>
    public List<string> Blocks { get; set; } = new();
    public string? Note { get; set; }

    public override string ToString() => Name;
}

/// <summary>
/// Профиль = всё, что можно поменять без переустановки: стратегии, домены, IP, адреса проверки.
/// Импортируемый JSON может содержать только часть полей — остальные берутся из встроенного профиля.
/// </summary>
public sealed class Profile
{
    public int Version { get; set; } = 1;
    public string? Name { get; set; }
    /// <summary>Какие порты вообще перехватывает WinDivert (всё остальное даже не попадает в winws).</summary>
    public string? Wf { get; set; }
    /// <summary>Запасной "wf", если winws не принял основной.</summary>
    public string? WfFallback { get; set; }
    /// <summary>Во время работы: основной wf не принят, используется запасной.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool FallbackActive { get; set; }
    public bool CanFallback => !FallbackActive && !string.IsNullOrWhiteSpace(WfFallback);
    public List<string>? CommonBlocks { get; set; }
    public List<Strategy>? Strategies { get; set; }
    /// <summary>Домены Discord (поддомены включаются автоматически).</summary>
    public List<string>? Domains { get; set; }
    /// <summary>Подсети Discord: для ipset winws и для маршрутов VPN.</summary>
    public List<string>? IpRanges { get; set; }
    /// <summary>Дополнительные хосты, чьи IP добавляются в VPN-маршруты при включении.</summary>
    public List<string>? ResolveHosts { get; set; }
    public List<string>? CheckUrls { get; set; }
    /// <summary>Большие ответы для проверки «обрыва на 16 КБ».</summary>
    public List<string>? BigCheckUrls { get; set; }

    private static readonly JsonSerializerOptions Opts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static Profile Parse(string json) =>
        JsonSerializer.Deserialize<Profile>(json, Opts) ?? throw new InvalidDataException("пустой JSON");

    public string ToJson() => JsonSerializer.Serialize(this, Opts);

    public static Profile LoadDefault()
    {
        var p = Parse(File.ReadAllText(Paths.DefaultProfile));
        p.Validate();
        return p;
    }

    /// <summary>Пользовательский профиль поверх встроенного; при ошибке — встроенный.</summary>
    public static Profile LoadCurrent()
    {
        var def = LoadDefault();
        if (!File.Exists(Paths.ProfileFile)) return def;
        try
        {
            var p = Parse(File.ReadAllText(Paths.ProfileFile));
            p.FillFrom(def);
            p.Validate();
            return p;
        }
        catch (Exception ex)
        {
            Log.Write($"profile.json повреждён ({ex.Message}) — используется встроенный конфиг");
            return def;
        }
    }

    /// <summary>Проверить импортируемый JSON и сохранить его как текущий профиль.</summary>
    public static Profile Import(string json)
    {
        var p = Parse(json);
        p.FillFrom(LoadDefault());
        p.Validate();
        Directory.CreateDirectory(Paths.DataDir);
        File.WriteAllText(Paths.ProfileFile, p.ToJson());
        return p;
    }

    public void FillFrom(Profile d)
    {
        Name ??= d.Name;
        if (string.IsNullOrWhiteSpace(Wf)) { Wf = d.Wf; WfFallback ??= d.WfFallback; }
        CommonBlocks ??= d.CommonBlocks;
        if (Strategies is null || Strategies.Count == 0) Strategies = d.Strategies;
        if (Domains is null || Domains.Count == 0) Domains = d.Domains;
        if (IpRanges is null || IpRanges.Count == 0) IpRanges = d.IpRanges;
        ResolveHosts ??= d.ResolveHosts;
        if (CheckUrls is null || CheckUrls.Count == 0) CheckUrls = d.CheckUrls;
        BigCheckUrls ??= d.BigCheckUrls;
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Wf)) throw new InvalidDataException("нет поля wf");
        if (Strategies is null || Strategies.Count == 0) throw new InvalidDataException("нет стратегий");
        foreach (var s in Strategies)
        {
            if (string.IsNullOrWhiteSpace(s.Id)) throw new InvalidDataException("у стратегии нет id");
            if (s.Blocks.Count == 0) throw new InvalidDataException($"у стратегии {s.Id} нет blocks");
            if (string.IsNullOrWhiteSpace(s.Name)) s.Name = s.Id;
        }
        if (Domains is null || Domains.Count == 0) throw new InvalidDataException("нет доменов");
        CommonBlocks ??= new();
        IpRanges ??= new();
        ResolveHosts ??= new();
        CheckUrls ??= new();
        BigCheckUrls ??= new();
    }

    public Strategy? FindStrategy(string? id) => Strategies!.FirstOrDefault(s => s.Id == id);

    public string BuildArgs(Strategy s)
    {
        var blocks = s.Blocks.Concat(CommonBlocks!).Where(b => !string.IsNullOrWhiteSpace(b));
        var args = (FallbackActive ? WfFallback : Wf) + " " + string.Join(" --new ", blocks);
        return args
            .Replace("%BIN%", Paths.FakeDir)
            .Replace("%LIST%", Paths.DomainsFile)
            .Replace("%IPSET%", Paths.IpsetFile);
    }

    public void WriteLists()
    {
        Directory.CreateDirectory(Paths.ListsDir);
        File.WriteAllLines(Paths.DomainsFile, Domains!.Select(d => d.Trim().ToLowerInvariant()).Where(d => d.Length > 0));
        File.WriteAllLines(Paths.IpsetFile, IpRanges!.Select(d => d.Trim()).Where(d => d.Length > 0));
    }
}

public sealed class State
{
    /// <summary>off | zapret | awg</summary>
    public string Mode { get; set; } = "off";
    public string? StrategyId { get; set; }

    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static State Load()
    {
        try
        {
            if (File.Exists(Paths.StateFile))
                return JsonSerializer.Deserialize<State>(File.ReadAllText(Paths.StateFile), Opts) ?? new State();
        }
        catch { }
        return new State();
    }

    public void Save()
    {
        Directory.CreateDirectory(Paths.DataDir);
        File.WriteAllText(Paths.StateFile, JsonSerializer.Serialize(this, Opts));
    }
}

