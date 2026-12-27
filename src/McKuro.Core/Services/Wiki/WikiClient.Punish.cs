using System.Globalization;
using System.Text;
using System.Text.Json;
using McKuro.Core.Models.Game;
using McKuro.Core.Models.Wiki;

namespace McKuro.Core.Services.Wiki;

public sealed partial class WikiClient
{
    // 国服战双轮播通常只给库街区帖子链接，取官方账号置顶视频的元数据，播放仍走 B 站内嵌播放器。
    public async Task<SlideshowItem?> GetPunishPinnedVideoAsync(CancellationToken ct = default)
    {
        const string official = "382651856";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.bilibili.com/x/space/top/arc?vmid={official}");
            request.Headers.Referrer = new Uri($"https://space.bilibili.com/{official}");
            using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("code", out var code) || code.ToString() != "0"
                || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("owner", out var owner) || owner.ValueKind != JsonValueKind.Object
                || !owner.TryGetProperty("mid", out var mid) || mid.ToString() != official
                || !data.TryGetProperty("bvid", out var id) || id.ToString() is not { Length: 12 } bv
                || !bv.StartsWith("BV", StringComparison.Ordinal) || !bv.All(char.IsAsciiLetterOrDigit)
                || !data.TryGetProperty("title", out var title) || title.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(title.GetString())
                || !data.TryGetProperty("pic", out var pic) || !Uri.TryCreate(pic.ToString(), UriKind.Absolute, out var cover)
                || cover.Scheme is not ("http" or "https") || !cover.Host.EndsWith(".hdslb.com", StringComparison.OrdinalIgnoreCase))
                return null;
            return new SlideshowItem
            {
                Url = new UriBuilder(cover) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri.AbsoluteUri,
                CarouselNotes = title.GetString()!,
                JumpUrl = $"https://www.bilibili.com/video/{bv}/",
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private const string CatalogueUrl = "https://api.kurobbs.com/wiki/core/catalogue/item/getPage";
    private const int PunishCharacterCatalogueId = 1030;

    /// <summary>免登录读取战双角色图鉴。空目录返回空列表，网络或分页异常返回 null，不发布半份目录。</summary>
    public async Task<IReadOnlyList<PunishCatalogueEntry>?> GetPunishCatalogueAsync(CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        var token = timeout.Token;
        var entries = new List<PunishCatalogueEntry>();
        var seen = new HashSet<long>();
        var tags = new Dictionary<long, (long Group, string Name)>();
        long pages = 1;
        long total = -1;
        var received = 0;
        try
        {
            for (var page = 1; page <= pages; page++)
            {
                token.ThrowIfCancellationRequested();
                using var doc = await GetCataloguePageAsync(page, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var root = doc.RootElement;
                var data = Field(root, "data");
                var results = Field(data, "results");
                var records = Field(results, "records");
                var tree = Field(data, "tagTree");
                var pageCount = Number(Field(results, "pages"));
                var current = Field(results, "current");
                var count = Field(results, "total");
                // 服务端可能忽略 limit（实测 size=1000），不能用 records.Count < limit 判断末页。
                if (Number(Field(root, "code")) != 200 || Field(root, "success").ValueKind == JsonValueKind.False
                    || records.ValueKind != JsonValueKind.Array
                    || pageCount is < 0 or > 20 || (page > 1 && pageCount != pages)
                    || (current.ValueKind != JsonValueKind.Undefined && Number(current) != page)
                    || (tree.ValueKind != JsonValueKind.Undefined && Number(Field(tree, "id")) != PunishCharacterCatalogueId))
                {
                    return null;
                }
                pages = pageCount;
                if (count.ValueKind != JsonValueKind.Undefined)
                {
                    var value = Number(count);
                    if (value < 0 || (total >= 0 && total != value)) return null;
                    total = value;
                }
                if (records.GetArrayLength() == 0)
                {
                    return page == 1 && pages <= 1 && total <= 0 ? [] : null;
                }
                if (pages == 0 || (page == 1 && tree.ValueKind != JsonValueKind.Object)) return null;
                received += records.GetArrayLength();
                ReadCatalogueTags(tree, tags);
                foreach (var row in records.EnumerateArray())
                {
                    token.ThrowIfCancellationRequested();
                    var id = Number(Field(row, "entryId"));
                    var name = Text(row, "name");
                    if (Field(row, "invalid").ValueKind == JsonValueKind.True || id <= 0 || name.Length == 0 || !seen.Add(id))
                    {
                        continue;
                    }
                    entries.Add(ReadCatalogueEntry(id, name, Field(row, "content"), tags));
                }
            }
            token.ThrowIfCancellationRequested();
            return entries.Count == 0 || (total >= 0 && total != received) ? null : entries;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidOperationException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }

    private async Task<JsonDocument> GetCataloguePageAsync(int page, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, CatalogueUrl);
        request.Headers.TryAddWithoutValidation("wiki_type", ((int)WikiType.Punish).ToString(CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation("Origin", "https://wiki.kurobbs.com");
        request.Headers.Referrer = new Uri("https://wiki.kurobbs.com/");
        request.Content = new StringContent(FormattableString.Invariant(
            $"catalogueId={PunishCharacterCatalogueId}&page={page}&limit=60"), Encoding.UTF8, "application/x-www-form-urlencoded");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(4 * 1024 * 1024, ct).ConfigureAwait(false);
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
    }

    private static void ReadCatalogueTags(JsonElement tree, Dictionary<long, (long Group, string Name)> tags)
    {
        foreach (var group in Rows(Field(tree, "children")))
        {
            foreach (var tag in Rows(Field(group, "children")))
            {
                var id = Number(Field(tag, "id"));
                var name = Text(tag, "name");
                if (id > 0 && name.Length > 0) tags[id] = (Number(Field(group, "id")), name);
            }
        }
    }

    private static PunishCatalogueEntry ReadCatalogueEntry(long id, string name, JsonElement content,
        Dictionary<long, (long Group, string Name)> tags)
    {
        var labels = Rows(Field(content, "relateTagIds")).Select(Number).Distinct()
            .Where(tags.ContainsKey).Select(key => tags[key]).ToLookup(tag => tag.Group, tag => tag.Name);
        // 18=初始品质（部分 B 级卡片的 content.level 实际为 A）；45 可同时标注元素和「混合」。
        return new PunishCatalogueEntry(id, name, Portrait(Text(content, "contentUrl")),
            labels[18].FirstOrDefault() ?? "", labels[45].ToArray(), string.Join(" / ", labels[195]),
            string.Join(" / ", labels[612]), string.Join(" / ", labels[15]));
    }

    private static string Portrait(string url)
    {
        // AsyncImage 也支持本地路径，禁止直接绑定任意远端字符串。
        const string prefix = "https://prod-alicdn-community.kurobbs.com/forum/";
        return url.StartsWith(prefix, StringComparison.Ordinal) && url.EndsWith(".png", StringComparison.Ordinal)
            && url.Length > prefix.Length + 4 && url[prefix.Length..^4].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? url : "";
    }

    private static JsonElement Field(JsonElement row, string key) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key, out var field) ? field : default;

    private static IEnumerable<JsonElement> Rows(JsonElement element) =>
        element.ValueKind == JsonValueKind.Array ? element.EnumerateArray() : [];

    private static string Text(JsonElement row, string key) =>
        Field(row, key) is { ValueKind: JsonValueKind.String } value ? value.GetString()?.Trim() ?? "" : "";

    private static long Number(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number when value.TryGetInt64(out var number) => number,
        JsonValueKind.String when long.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) => number,
        _ => -1,
    };
}
