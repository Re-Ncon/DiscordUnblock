using System.Net;
using System.Net.Http.Headers;

namespace DiscordUnblock;

public sealed record CheckItem(string Name, bool Ok, string Detail);

public sealed class CheckResult
{
    public List<CheckItem> Items { get; } = new();
    public int Passed => Items.Count(i => i.Ok);
    public bool AllOk => Items.Count > 0 && Items.All(i => i.Ok);
    public string Summary => $"{Passed}/{Items.Count}";
    public override string ToString() =>
        string.Join(Environment.NewLine, Items.Select(i => $"   {(i.Ok ? "OK  " : "FAIL")} {i.Name} — {i.Detail}"));
}

/// <summary>Проверка доступности Discord. Каждый запуск — новое подключение (без переиспользования TLS).</summary>
public static class Checker
{
    private const string Ua = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Safari/537.36";

    public static async Task<CheckResult> RunAsync(Profile p, CancellationToken ct = default)
    {
        var res = new CheckResult();
        var tasks = p.CheckUrls!.Select(u => CheckUrl(u, ct)).ToList();
        tasks.AddRange(p.BigCheckUrls!.Select(u => CheckBig(u, ct)));
        var items = await Task.WhenAll(tasks);

        // Один повтор для упавших: отдельные адреса (например i.ytimg.com) бывают нестабильны
        var urls = p.CheckUrls!.Concat(p.BigCheckUrls!).ToList();
        var retry = Enumerable.Range(0, items.Length).Where(i => !items[i].Ok).ToList();
        if (retry.Count > 0 && retry.Count < items.Length)
        {
            var again = await Task.WhenAll(retry.Select(i =>
                i < p.CheckUrls!.Count ? CheckUrl(urls[i], ct) : CheckBig(urls[i], ct)));
            for (var k = 0; k < retry.Count; k++)
                if (again[k].Ok) items[retry[k]] = again[k] with { Detail = again[k].Detail + " (со 2-й попытки)" };
        }

        res.Items.AddRange(items);
        return res;
    }

    private static HttpClient NewClient(bool redirects) => new(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = redirects,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        PooledConnectionLifetime = TimeSpan.Zero,
        AutomaticDecompression = DecompressionMethods.None,
    }, disposeHandler: true)
    {
        Timeout = TimeSpan.FromSeconds(8),
        DefaultRequestHeaders = { UserAgent = { ProductInfoHeaderValue.Parse("Mozilla/5.0") } },
    };

    private static string Host(string url) => System.Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host + u.AbsolutePath.TrimEnd('/') : url;

    private static string HostOf(string url) => System.Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;

    private static async Task<CheckItem> CheckUrl(string url, CancellationToken ct)
    {
        using var http = NewClient(false);
        http.DefaultRequestHeaders.UserAgent.Clear();
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Ua);
        try
        {
            using var r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            // Любой HTTP-ответ = TLS прошёл, DPI не оборвал
            return new CheckItem(Host(url), true, $"HTTP {(int)r.StatusCode}");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return new CheckItem(Host(url), false, Short(ex));
        }
    }

    /// <summary>ТСПУ часто пропускают рукопожатие, но рвут соединение после ~16 КБ. Качаем 128 КБ.</summary>
    private static async Task<CheckItem> CheckBig(string url, CancellationToken ct)
    {
        const int need = 128 * 1024;
        using var http = NewClient(true);
        http.Timeout = TimeSpan.FromSeconds(15);
        http.DefaultRequestHeaders.UserAgent.Clear();
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Ua);
        long total = 0;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(12));
            using var r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            await using var s = await r.Content.ReadAsStreamAsync(cts.Token);
            var buf = new byte[16384];
            while (total < need)
            {
                var n = await s.ReadAsync(buf, cts.Token);
                if (n == 0) break;
                total += n;
            }
            var ok = total >= need || (total > 0 && r.Content.Headers.ContentLength == total);
            return new CheckItem($"{HostOf(url)} (тест 16 КБ)", ok, $"{total / 1024} КБ");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return new CheckItem($"{HostOf(url)} (тест 16 КБ)", false, $"{total / 1024} КБ, {Short(ex)}");
        }
    }

    private static string Short(Exception ex)
    {
        var e = ex;
        while (e.InnerException != null) e = e.InnerException;
        return ex is TaskCanceledException or OperationCanceledException ? "таймаут" : e.Message;
    }
}

