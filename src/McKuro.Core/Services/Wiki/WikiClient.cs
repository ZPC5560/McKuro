using System.Text.Json;
using McKuro.Core.Models.Wiki;

namespace McKuro.Core.Services.Wiki;

/// <summary>图鉴 (wiki) 客户端:拉取库街区图鉴首页数据与官方资讯。</summary>
public sealed partial class WikiClient
{
    private const string HomePageUrl = "https://api.kurobbs.com/wiki/core/homepage/getPage";

    /// <summary>库街区官方资讯/公告/活动列表接口(免登录,与 www.kurobbs.com/mc/official 页面一致)。</summary>
    public const string OfficialEventUrl = "https://api.kurobbs.com/forum/companyEvent/findEventList";

    private readonly HttpClient _http;

    public WikiClient(HttpClient http)
    {
        _http = http;
    }

    // 首页请求相同，但两款游戏的模块和标识符类型不同，按用途分别解析。
    private async Task<string> RequestHomePageAsync(WikiType type, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, HomePageUrl);
        request.Headers.TryAddWithoutValidation("wiki_type", ((int)type).ToString());
        request.Headers.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36");
        request.Content = new StringContent("", System.Text.Encoding.UTF8, "application/x-www-form-urlencoded");
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    /// <summary>获取图鉴首页。</summary>
    public async Task<WikiHomeModel?> GetHomePageAsync(WikiType type, CancellationToken ct = default)
    {
        try
        {
            var json = await RequestHomePageAsync(type, ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize(json, WikiJsonContext.Default.WikiHomeModel);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 获取库街区官方资讯列表(免登录;与 www.kurobbs.com/mc/official 页面同源)。
    /// eventType:1=活动 2=资讯 3=公告;gameId:鸣潮=3。失败返回 null。
    /// </summary>
    public async Task<List<OfficialEventItem>?> GetOfficialEventsAsync(
        int eventType, int gameId = 3, int pageSize = 12, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, OfficialEventUrl);
            request.Headers.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36");
            request.Headers.TryAddWithoutValidation("source", "h5");
            request.Content = new StringContent(
                $"eventType={eventType}&gameId={gameId}&pageSize={pageSize}",
                System.Text.Encoding.UTF8, "application/x-www-form-urlencoded");
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var envelope = JsonSerializer.Deserialize(json, WikiJsonContext.Default.OfficialEventEnvelope);
            return envelope is { Code: 200 } ? envelope.Data?.List : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>获取热点内容列表。</summary>
    public async Task<List<HotContentSide>?> GetEventDataAsync(WikiType type, CancellationToken ct = default)
    {
        var model = await GetHomePageAsync(type, ct).ConfigureAwait(false);
        return ReadEventData(model?.Data?.ContentJson?.SideModules);
    }

    private static List<HotContentSide>? ReadEventData(List<WikiSideModule>? modules)
    {
        var side = modules?.FirstOrDefault(x => x.Type == "hot-content-side");
        if (side?.Content is not { } element || element.ValueKind != JsonValueKind.Array)
        {
            return null;
        }
        return element.Deserialize(WikiJsonContext.Default.ListHotContentSide);
    }

    /// <summary>获取活动内容(单个 events-side,兼容旧调用)。</summary>
    public async Task<EventContentSide?> GetEventTabDataAsync(WikiType type, CancellationToken ct = default)
    {
        var list = await GetEventTabDataListAsync(type, ct).ConfigureAwait(false);
        return list?.FirstOrDefault();
    }

    /// <summary>获取全部活动内容(所有 events-side:角色/武器卡池等)。</summary>
    public async Task<List<EventContentSide>?> GetEventTabDataListAsync(WikiType type, CancellationToken ct = default)
    {
        var model = await GetHomePageAsync(type, ct).ConfigureAwait(false);
        return ReadEventTabs(model?.Data?.ContentJson?.SideModules);
    }

    /// <summary>从同一次首页响应读取两类活动。首页请求失败返回 null；成功但无活动模块返回空列表。</summary>
    public async Task<(List<HotContentSide> VersionActivities, List<EventContentSide> Pools)?> GetActivityPageAsync(
        WikiType type, CancellationToken ct = default)
    {
        var model = await GetHomePageAsync(type, ct).ConfigureAwait(false);
        if (model is not { Code: 200, Data.ContentJson: { } page })
        {
            return null;
        }
        return (ReadEventData(page.SideModules) ?? [], ReadEventTabs(page.SideModules) ?? []);
    }

    private static List<EventContentSide>? ReadEventTabs(List<WikiSideModule>? modules)
    {
        var sides = modules?
            .Where(x => x.Type == "events-side")
            .ToList();
        if (sides is null || sides.Count == 0)
        {
            return null;
        }
        var result = new List<EventContentSide>(sides.Count);
        foreach (var side in sides)
        {
            if (side.Content is { } element && element.ValueKind == JsonValueKind.Object)
            {
                var parsed = element.Deserialize(WikiJsonContext.Default.EventContentSide);
                if (parsed is not null)
                {
                    result.Add(parsed);
                }
            }
        }
        return result.Count > 0 ? result : null;
    }
}
