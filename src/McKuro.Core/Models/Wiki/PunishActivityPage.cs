namespace McKuro.Core.Models.Wiki;

/// <summary>战双图鉴首页当前或即将到来的档期，时间为国服挂钟时间（UTC+8）。</summary>
public sealed record PunishActivityPage(
    IReadOnlyList<PunishActivity> VersionActivities,
    IReadOnlyList<PunishActivity> Pools,
    IReadOnlyList<PunishActivity> Weeklies);

/// <summary>Group 是可见的分区名或战区栏目名；图片不带鸣潮星级含义。</summary>
public sealed record PunishActivity(string Title, string Group, DateTime Start, DateTime End,
    IReadOnlyList<string> Images, string Description = "");
