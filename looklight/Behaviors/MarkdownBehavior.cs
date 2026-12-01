using System.ComponentModel;
using System.Windows;
using System.Windows.Documents;
using Markdig.Wpf;

namespace looklight.Behaviors;

/// <summary>
/// 给 Markdown 正文加左缩进，标题保持贴左边，靠缩进把层级分开。
/// Markdig 每次更新 Markdown 都会重建文档里的块，所以每次内容变化后都要重新加一遍。
/// 列表、引用块自带缩进（引用块的竖线就贴在标题那一列），不再叠加。
/// </summary>
public static class MarkdownBehavior
{
    /// <summary>正文相对标题缩进的像素数；0 表示不加缩进。</summary>
    public static readonly DependencyProperty ContentIndentProperty = DependencyProperty.RegisterAttached(
        "ContentIndent", typeof(double), typeof(MarkdownBehavior), new PropertyMetadata(0d, OnContentIndentChanged));

    public static double GetContentIndent(DependencyObject d) => (double)d.GetValue(ContentIndentProperty);
    public static void SetContentIndent(DependencyObject d, double value) => d.SetValue(ContentIndentProperty, value);

    private static void OnContentIndentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not MarkdownViewer viewer) return;

        var descriptor = DependencyPropertyDescriptor.FromProperty(
            MarkdownViewer.MarkdownProperty, typeof(MarkdownViewer));
        descriptor.RemoveValueChanged(viewer, OnMarkdownChanged);

        if (e.NewValue is not double indent || indent <= 0) return;

        // 这个监听排在 Markdig 自己的 Markdown 变更回调之后，改的时候块已经重建好了
        descriptor.AddValueChanged(viewer, OnMarkdownChanged);
        Apply(viewer, indent);
    }

    private static void OnMarkdownChanged(object? sender, EventArgs e)
    {
        if (sender is MarkdownViewer viewer)
            Apply(viewer, GetContentIndent(viewer));
    }

    private static void Apply(MarkdownViewer viewer, double indent)
    {
        var document = viewer.Document;
        if (document is null) return;

        var headingStyles = HeadingStyles(viewer);
        if (headingStyles.Count == 0) return;

        foreach (var block in document.Blocks)
        {
            // 标题贴左边，靠正文缩进把层级分开
            if (block is Paragraph paragraph && paragraph.Style is not null && headingStyles.Contains(paragraph.Style)) continue;

            // 列表、引用块本身已经缩进（40 / padding 16），再叠加就比正文缩得太深
            if (block is List or Section) continue;

            // 未设过边距时值是 Auto（NaN），当做 0 处理，否则加出来还是 NaN
            var left = double.IsNaN(block.Margin.Left) ? 0 : block.Margin.Left;
            var top = double.IsNaN(block.Margin.Top) ? 0 : block.Margin.Top;
            var right = double.IsNaN(block.Margin.Right) ? 0 : block.Margin.Right;
            var bottom = double.IsNaN(block.Margin.Bottom) ? 0 : block.Margin.Bottom;

            block.Margin = new Thickness(left + indent, top, right, bottom);
        }
    }

    /// <summary>Markdig 给标题用的六个样式，从查看器的资源里取同一批实例。</summary>
    private static HashSet<Style> HeadingStyles(MarkdownViewer viewer)
    {
        ComponentResourceKey[] keys =
        [
            Styles.Heading1StyleKey, Styles.Heading2StyleKey, Styles.Heading3StyleKey,
            Styles.Heading4StyleKey, Styles.Heading5StyleKey, Styles.Heading6StyleKey
        ];

        var styles = new HashSet<Style>();
        foreach (var key in keys)
        {
            if (viewer.TryFindResource(key) is Style style)
                styles.Add(style);
        }
        return styles;
    }
}
