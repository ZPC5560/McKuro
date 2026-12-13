using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using McKuro.Core.Services.Update;
using McKuro.Services;

namespace McKuro.Controls;

/// <summary>
/// 更新说明(Release 正文)渲染控件:把一个版本的发布说明按
/// 「分组标题 + 条目(加粗摘要 + 行内代码 + 可点链接)」摆出来。
/// <para>
/// <b>为什么是控件而不是 XAML 模板</b>:行内标记(<c>**加粗**</c> / <c>`代码`</c> / 链接)
/// 必须落到 <see cref="TextBlock.Inlines"/> 上才能与文字一起折行 —— 用多个 TextBlock 拼接
/// 会在每个加粗片段处断行。解析工作已经在 Core 层(<see cref="ReleaseNotesParser"/>)
/// 做完,这里只负责把片段摆进 Inlines,所以渲染逻辑薄到读一遍就能核对。
/// </para>
/// <para>
/// <b>链接</b>:Avalonia 12 的 Documents 里没有 <c>Hyperlink</c>(只有 Run/Span/Bold/Italic),
/// 因此链接做成「强调色 + 下划线」的 Run,并由宿主 TextBlock 接管指针事件:
/// 用 <see cref="TextLayout.HitTestPoint"/> 把点击位置换成字符下标,只有真正点在链接
/// 字符区间内才打开。链接一律先过 <see cref="SafeUrl"/> —— 更新说明来自远程正文,
/// 不能让 <c>file:</c> / <c>ms-msdt:</c> 这类协议处理器经由 UseShellExecute 被执行。
/// </para>
/// </summary>
public sealed class ReleaseNotesView : ContentControl
{
    /// <summary>要渲染的发布说明;为 null 或空时整个控件不占位(高 0)。</summary>
    public static readonly StyledProperty<ReleaseNotes?> NotesProperty =
        AvaloniaProperty.Register<ReleaseNotesView, ReleaseNotes?>(nameof(Notes));

    public ReleaseNotes? Notes
    {
        get => GetValue(NotesProperty);
        set => SetValue(NotesProperty, value);
    }

    /// <summary>分组标题与条目符号的颜色。</summary>
    public static readonly StyledProperty<IBrush> GroupForegroundProperty =
        AvaloniaProperty.Register<ReleaseNotesView, IBrush>(nameof(GroupForeground),
            new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A)));

    public IBrush GroupForeground
    {
        get => GetValue(GroupForegroundProperty);
        set => SetValue(GroupForegroundProperty, value);
    }

    /// <summary>条目正文的颜色。</summary>
    public static readonly StyledProperty<IBrush> ItemForegroundProperty =
        AvaloniaProperty.Register<ReleaseNotesView, IBrush>(nameof(ItemForeground),
            new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0)));

    public IBrush ItemForeground
    {
        get => GetValue(ItemForegroundProperty);
        set => SetValue(ItemForegroundProperty, value);
    }

    /// <summary>行内代码的背景色(半透明,只做轻微区分,不抢正文)。</summary>
    public static readonly StyledProperty<IBrush> CodeBackgroundProperty =
        AvaloniaProperty.Register<ReleaseNotesView, IBrush>(nameof(CodeBackground),
            new SolidColorBrush(Color.FromArgb(0x28, 0x80, 0x80, 0x80)));

    public IBrush CodeBackground
    {
        get => GetValue(CodeBackgroundProperty);
        set => SetValue(CodeBackgroundProperty, value);
    }

    /// <summary>链接颜色(宿主可绑到全局强调色)。</summary>
    public static readonly StyledProperty<IBrush> LinkForegroundProperty =
        AvaloniaProperty.Register<ReleaseNotesView, IBrush>(nameof(LinkForeground),
            new SolidColorBrush(Color.FromRgb(0x4F, 0x9C, 0xF0)));

    public IBrush LinkForeground
    {
        get => GetValue(LinkForegroundProperty);
        set => SetValue(LinkForegroundProperty, value);
    }

    /// <summary>条目字号(DIP)。</summary>
    public static readonly StyledProperty<double> ItemFontSizeProperty =
        AvaloniaProperty.Register<ReleaseNotesView, double>(nameof(ItemFontSize), 12d);

    public double ItemFontSize
    {
        get => GetValue(ItemFontSizeProperty);
        set => SetValue(ItemFontSizeProperty, value);
    }

    /// <summary>分组标题字号(DIP)。</summary>
    public static readonly StyledProperty<double> GroupFontSizeProperty =
        AvaloniaProperty.Register<ReleaseNotesView, double>(nameof(GroupFontSize), 12d);

    public double GroupFontSize
    {
        get => GetValue(GroupFontSizeProperty);
        set => SetValue(GroupFontSizeProperty, value);
    }

    static ReleaseNotesView()
    {
        // 任一输入变化都整块重建:一版更新说明最多几十条,重建远比维护增量更新的分支廉价
        foreach (var property in new AvaloniaProperty[]
                 {
                     NotesProperty, GroupForegroundProperty, ItemForegroundProperty,
                     CodeBackgroundProperty, LinkForegroundProperty, ItemFontSizeProperty, GroupFontSizeProperty,
                 })
        {
            property.Changed.AddClassHandler<ReleaseNotesView>((view, _) => view.Rebuild());
        }
    }

    public ReleaseNotesView()
    {
        Rebuild();
    }

    /// <summary>把当前 <see cref="Notes"/> 重建为「分组标题 + 条目」的纵向列表。</summary>
    private void Rebuild()
    {
        var notes = Notes;
        if (notes is null || notes.IsEmpty || notes.Primary is null)
        {
            Content = null;
            IsVisible = false;
            return;
        }

        IsVisible = true;
        var stack = new StackPanel { Spacing = 3 };
        foreach (var group in notes.Primary.Groups)
        {
            if (!string.IsNullOrEmpty(group.Title))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = group.Title,
                    FontSize = GroupFontSize,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = GroupForeground,
                    Margin = new Thickness(0, 8, 0, 2),
                });
            }
            foreach (var item in group.Items)
            {
                stack.Children.Add(CreateItemBlock(item));
            }
        }
        Content = stack;
    }

    /// <summary>单条条目:条目符号 + 行内片段;缩进层级体现在左边距与符号上。</summary>
    private TextBlock CreateItemBlock(ReleaseNoteItem item)
    {
        var block = new TextBlock
        {
            FontSize = ItemFontSize,
            Foreground = ItemForeground,
            TextWrapping = TextWrapping.Wrap,
            // 行高略大于字号:更新说明的条目常常两三行,紧贴会读串行
            LineHeight = Math.Round(ItemFontSize * 1.6, 1),
            Margin = new Thickness(item.Indent * 14, 0, 0, 0),
            // 透明背景让整行都可命中,链接的指针判定才有范围可依
            Background = Brushes.Transparent,
        };

        var inlines = block.Inlines!;
        // 子条目用空心圆点区分从属关系;顶层用实心圆点
        var bullet = item.Indent > 0 ? "◦ " : "• ";
        inlines.Add(new Run(bullet) { Foreground = GroupForeground });

        var links = new List<TrackedLink>();
        // 字符偏移必须与最终 Inline 文本一致:从条目符号之后开始累计
        var offset = bullet.Length;
        foreach (var segment in item.Segments)
        {
            AppendSegment(inlines, segment, offset, links);
            offset += segment.Text.Length;
        }

        if (links.Count > 0)
        {
            var targets = links;
            block.Cursor = new Cursor(StandardCursorType.Hand);
            block.PointerPressed += (_, e) =>
            {
                var url = ResolveLinkAt(block, targets, e.GetPosition(block));
                if (url is not null && SafeUrl.TryOpen(url))
                {
                    e.Handled = true;
                }
            };
        }
        return block;
    }

    /// <summary>
    /// 把点击位置换算成条目里的字符下标,再找出落在哪条链接上。
    /// 用命中结果而不是「整行都能点」:一行里可能既有链接又有普通文字,
    /// 点普通文字就开浏览器会让人莫名其妙。
    /// </summary>
    private static string? ResolveLinkAt(TextBlock block, List<TrackedLink> links, Point position)
    {
        if (links.Count == 0 || block.TextLayout is null)
        {
            return null;
        }
        // TextLayout 从 TextBlock 的内容原点开始绘制(本控件不设 Padding,故直传)
        var local = new Point(position.X - block.Padding.Left, position.Y - block.Padding.Top);
        var hit = block.TextLayout.HitTestPoint(local);
        if (!hit.IsInside)
        {
            return null;
        }
        var index = hit.TextPosition;
        foreach (var link in links)
        {
            if (index >= link.Start && index < link.End)
            {
                return link.Url;
            }
        }
        return null;
    }

    /// <summary>把一个行内片段追加成 Run(加粗 / 行内代码 / 链接 / 纯文本四种形态)。</summary>
    private void AppendSegment(
        InlineCollection inlines, ReleaseNoteSegment segment, int offset, List<TrackedLink> links)
    {
        if (segment.LinkUrl is { Length: > 0 } url && SafeUrl.IsWebUrl(url))
        {
            inlines.Add(new Run(segment.Text)
            {
                Foreground = LinkForeground,
                TextDecorations = TextDecorations.Underline,
                FontWeight = segment.Bold ? FontWeight.SemiBold : FontWeight.Normal,
            });
            links.Add(new TrackedLink(offset, offset + segment.Text.Length, url));
            return;
        }

        if (segment.Code)
        {
            // 反引号里的类名/文件名用等宽字体 + 半透明底色,与正文区分开
            inlines.Add(new Run(segment.Text)
            {
                FontFamily = MonospaceFamily,
                Background = CodeBackground,
            });
            return;
        }

        inlines.Add(new Run(segment.Text)
        {
            FontWeight = segment.Bold ? FontWeight.SemiBold : FontWeight.Normal,
        });
    }

    /// <summary>等宽字体栈(三平台各有默认等宽字体,任取其一即可)。</summary>
    private static readonly FontFamily MonospaceFamily =
        new("Cascadia Mono,Consolas,SF Mono,Menlo,DejaVu Sans Mono,monospace");

    /// <summary>条目里一段链接文本的字符区间(<c>[Start, End)</c>)与目标地址。</summary>
    private readonly record struct TrackedLink(int Start, int End, string Url);
}
