using System.Globalization;

namespace McKuro.Core.Models.Wiki;

/// <summary>库街区战双公开图鉴条目。品质为机体初始品质，不是玩家养成数据。</summary>
public sealed record PunishCatalogueEntry(long EntryId, string Name, string ImageUrl, string Rank,
    IReadOnlyList<string> Attributes, string FrameType, string Effect, string Category)
{
    public string AttributeText => string.Join(" / ", Attributes);

    // 只接受图鉴数字条目 ID，不使用卡片里的 linkUrl / linkConfig 等跳转目标。
    public string DetailUrl => "https://wiki.kurobbs.com/pns/item/" + EntryId.ToString(CultureInfo.InvariantCulture);
}
