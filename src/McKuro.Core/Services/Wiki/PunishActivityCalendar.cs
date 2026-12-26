using System.Globalization;
using System.Text.Json;
using McKuro.Core.Models.Wiki;
using McKuro.Core.Services.Notification;

namespace McKuro.Core.Services.Wiki;

public sealed partial class WikiClient
{
    /// <summary>从一次战双图鉴首页请求读取活动、研发池和周期挑战。失败为 null，无档期为空列表。</summary>
    public async Task<PunishActivityPage?> GetPunishActivityPageAsync(DateTime now, CancellationToken ct = default)
    {
        try
        {
            var json = await RequestHomePageAsync(WikiType.Punish, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            using var document = JsonDocument.Parse(json);
            return PunishActivityCalendar.Read(document.RootElement, ReminderWindows.ToServerTime(now));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }
}

/// <summary>仅读取日历需要的字段。首页各层 id、entryId 混用数字与字符串，均不是档期标识。</summary>
internal static class PunishActivityCalendar
{
    internal static PunishActivityPage? Read(JsonElement root, DateTime now)
    {
        var code = Field(root, "code");
        var page = Field(Field(root, "data"), "contentJson");
        var side = Field(page, "sideModules");
        var main = Field(page, "mainModules");
        if (code.ValueKind != JsonValueKind.Number || !code.TryGetInt32(out var status) || status != 200
            || Field(root, "success").ValueKind == JsonValueKind.False || page.ValueKind != JsonValueKind.Object
            || side.ValueKind == JsonValueKind.Undefined && main.ValueKind == JsonValueKind.Undefined
            || side.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.Array)
            || main.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.Array)) return null;

        List<PunishActivity> activities = [], pools = [], weeklies = [];
        foreach (var module in Rows(side))
        {
            var content = Field(module, "content");
            switch (Text(module, "type"))
            {
                case "hot-content-side":
                    ReadHot(content, "", activities, now);
                    break;
                case "events-side":
                    var title = Text(module, "title");
                    if (title.Length == 0) continue;
                    // visible 控制页签栏，不是模块开关。研发池常为 false，隐藏的 tab.name 是占位分区名。
                    var showTabs = Field(content, "visible").ValueKind == JsonValueKind.True;
                    foreach (var tab in Rows(Field(content, "tabs")))
                    {
                        if (!TryWindow(Field(tab, "countDown"), now, out var start, out var end)) continue;
                        var images = Rows(Field(tab, "imgs")).Select(img => Image(img, "img")).OfType<string>().ToList();
                        var group = showTabs ? Text(tab, "name") : "";
                        // 两类模块均为 events-side，不能按先后顺序映射成鸣潮角色/武器池。
                        var target = title.Contains('池') || title.Contains("研发", StringComparison.Ordinal) ? pools : weeklies;
                        target.Add(new PunishActivity(title, group, start, end, images, Description(tab)));
                    }
                    break;
            }
        }
        foreach (var module in Rows(main))
        {
            // 纷争战区每个场地有独立的当期时间，active 只是编辑器/页签的选中状态。
            if (Text(module, "type") == "hot-content-main")
                ReadHot(Field(module, "content"), Text(module, "title"), weeklies, now);
        }
        return new PunishActivityPage(activities, pools, weeklies);
    }

    private static void ReadHot(JsonElement content, string group, List<PunishActivity> target, DateTime now)
    {
        foreach (var item in Rows(content))
        {
            var title = Text(item, "title");
            if (title.Length == 0 || !TryWindow(Field(item, "countDown"), now, out var start, out var end)) continue;
            target.Add(new PunishActivity(title, group, start, end, Image(item, "contentUrl") is { } image ? [image] : []));
        }
    }

    private static string Description(JsonElement tab)
    {
        // 历战映射的当期加成在 innerTabs；线上字段拼写即 Visbile。
        if (Field(tab, "innerTabsVisbile").ValueKind == JsonValueKind.True)
        {
            foreach (var inner in Rows(Field(tab, "innerTabs")))
            {
                var description = Text(inner, "description");
                if (description.Length == 0) continue;
                var name = Text(inner, "name");
                return name.Length > 0 ? $"{name} · {description}" : description;
            }
        }
        return Text(tab, "description");
    }

    private static bool TryWindow(JsonElement countdown, DateTime now, out DateTime start, out DateTime end)
    {
        start = end = default;
        switch (Text(countdown, "type"))
        {
            case "":
            case "no-repeat":
                // 非循环项有时也残留旧的 repeat 模板，不可用它复活已结束的战区。
                return TryRange(Field(countdown, "dateRange"), out start, out end) && end > now;
            case "repeat":
                break;
            default:
                return false;
        }

        // 循环项的 dateRange 是两个空字符串。以 dataRanges[].dataRange 为首轮锚点，
        // repeatInterval 为 0 时按首轮跨度连续轮换（囚笼 7 天，历战/诺曼 14 天）。
        var repeat = Field(countdown, "repeat");
        var interval = Field(repeat, "repeatInterval");
        if (interval.ValueKind != JsonValueKind.Number || !interval.TryGetInt32(out var days) || days < 0) return false;
        foreach (var phase in Rows(Field(repeat, "dataRanges")))
        {
            if (!TryRange(Field(phase, "dataRange"), out var from, out var to)) continue;
            if (start == default || from < start) start = from;
            if (to > end) end = to;
        }
        if (start == default || days > (DateTime.MaxValue - start).Days) return false;
        var duration = end - start;
        var period = days == 0 ? duration : TimeSpan.FromDays(days);
        if (period < duration) return false;
        if (now >= end)
        {
            // 区间左闭右开，轮换边界直接显示下一期。跳过间歇已开始的上一期。
            var cycles = (now - start).Ticks / period.Ticks;
            start += TimeSpan.FromTicks(cycles * period.Ticks);
            if (now - start >= duration)
            {
                if (DateTime.MaxValue - start < period) return false;
                start += period;
            }
            if (DateTime.MaxValue - start < duration) return false;
            end = start + duration;
        }
        if (Field(repeat, "isNeverEnd").ValueKind != JsonValueKind.True)
        {
            if (!TryDate(Text(repeat, "endDate"), out var cutoff)) return false;
            if (cutoff < end) end = cutoff;
        }
        return end > start && end > now;
    }

    private static bool TryRange(JsonElement range, out DateTime start, out DateTime end)
    {
        start = end = default;
        return Rows(range).ToList() is [var first, var last]
            && first.ValueKind == JsonValueKind.String && last.ValueKind == JsonValueKind.String
            && TryDate(first.GetString(), out start) && TryDate(last.GetString(), out end)
            && end > start && end.Date < DateTime.MaxValue.Date;
    }

    private static bool TryDate(string? text, out DateTime date) => DateTime.TryParseExact(text,
        ["yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static string? Image(JsonElement row, string key)
    {
        var url = Text(row, key);
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            && uri.Host.EndsWith(".kurobbs.com", StringComparison.OrdinalIgnoreCase) ? url : null;
    }

    private static JsonElement Field(JsonElement row, string key) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key, out var value) ? value : default;

    private static string Text(JsonElement row, string key) =>
        Field(row, key) is { ValueKind: JsonValueKind.String } value ? value.GetString()?.Trim() ?? "" : "";

    private static IEnumerable<JsonElement> Rows(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];
}
