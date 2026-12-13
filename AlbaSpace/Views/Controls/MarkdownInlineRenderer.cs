using System;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Threading;
using AlbaSpace.Services;

namespace AlbaSpace.Views.Controls;

/// <summary>Лёгкий Markdown: *курсив*, **жирный**, `код`, ~~зачёркнутый~~, ссылки и картинки по URL.</summary>
public static class MarkdownInlineRenderer
{
    internal static readonly Regex ImageSyntax = new(
        @"!\[([^\]]*)\]\((\S+?)\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static readonly Regex BareUrl = new(
        @"https?://[^\s<>\[\]()]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static readonly AttachedProperty<string?> SourceProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, string?>("Source", typeof(MarkdownInlineRenderer));

    public static string? GetSource(TextBlock t) => t.GetValue(SourceProperty);
    public static void SetSource(TextBlock t, string? v) => t.SetValue(SourceProperty, v);

    static MarkdownInlineRenderer()
    {
        SourceProperty.Changed.AddClassHandler<TextBlock>((tb, e) => Render(tb, e.NewValue as string));
    }

    private static void Render(TextBlock tb, string? text)
    {
        tb.Inlines?.Clear();
        if (string.IsNullOrEmpty(text))
        {
            tb.Text = string.Empty;
            return;
        }

        tb.Text = null;
        tb.Inlines ??= new InlineCollection();
        var inlines = tb.Inlines;
        var buf = new StringBuilder();
        bool italic = false, bold = false, strike = false;

        void Flush()
        {
            if (buf.Length == 0) return;
            var run = new Run(buf.ToString());
            if (italic) { run.FontStyle = FontStyle.Italic; run.Foreground = new SolidColorBrush(Color.FromArgb(185, 200, 205, 225)); }
            if (bold) run.FontWeight = FontWeight.Bold;
            if (strike) run.TextDecorations = TextDecorations.Strikethrough;
            inlines.Add(run);
            buf.Clear();
        }

        var index = 0;
        while (index < text.Length)
        {
            var ch = text[index];

            if (ch == '!')
            {
                var imageMatch = ImageSyntax.Match(text, index);
                if (imageMatch.Success && imageMatch.Index == index)
                {
                    Flush();
                    AppendImage(inlines, imageMatch.Groups[2].Value);
                    index += imageMatch.Length;
                    continue;
                }
            }

            if (ch == '`')
            {
                int end = text.IndexOf('`', index + 1);
                if (end > index)
                {
                    Flush();
                    inlines.Add(new Run(text.Substring(index + 1, end - index - 1))
                    {
                        FontFamily = new FontFamily("Cascadia Code, JetBrains Mono, Consolas, monospace"),
                        Background = new SolidColorBrush(Color.FromArgb(70, 128, 128, 160)),
                        FontSize = tb.FontSize * 0.92
                    });
                    index = end + 1;
                    continue;
                }
            }
            else if (ch == '*')
            {
                bool dbl = index + 1 < text.Length && text[index + 1] == '*';
                int len = dbl ? 2 : 1;
                // Маркер допустим, если закрывающий находится дальше и рядом нет пробела
                bool opening = (dbl ? bold : italic) == false;
                bool ok = opening
                    ? index + len < text.Length && !char.IsWhiteSpace(text[index + len]) && text.IndexOf(new string('*', len), index + len) > 0
                    : true;
                if (ok)
                {
                    Flush();
                    if (dbl) bold = !bold; else italic = !italic;
                    index += len;
                    continue;
                }
            }
            else if (ch == '~' && index + 1 < text.Length && text[index + 1] == '~')
            {
                Flush();
                strike = !strike;
                index += 2;
                continue;
            }
            else if (ch == 'h' && IsUrlStart(text, index))
            {
                var urlMatch = BareUrl.Match(text, index);
                if (urlMatch.Success && urlMatch.Index == index)
                {
                    var url = urlMatch.Value.TrimEnd('.', ',', ')', ']', '!');
                    Flush();
                    index += url.Length;

                    if (RemoteImageCacheService.IsImageUrl(url))
                    {
                        AppendImage(inlines, url);
                    }
                    else
                    {
                        inlines.Add(new Run(url)
                        {
                            Foreground = new SolidColorBrush(Color.FromRgb(120, 170, 255)),
                            TextDecorations = TextDecorations.Underline
                        });
                    }

                    continue;
                }
            }

            buf.Append(ch);
            index++;
        }

        Flush();
    }

    private static bool IsUrlStart(string text, int index) =>
        text[index..].StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        text[index..].StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    private static void AppendImage(InlineCollection inlines, string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            inlines.Add(new Run(url));
            return;
        }

        var image = new Image
        {
            MaxWidth = 320,
            MaxHeight = 320,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 4)
        };

        var container = new InlineUIContainer(image);
        inlines.Add(container);

        _ = LoadImageAsync(inlines, container, uri.AbsoluteUri);
    }

    private static async Task LoadImageAsync(InlineCollection inlines, InlineUIContainer container, string url)
    {
        var bitmap = await RemoteImageCacheService.Instance.GetAsync(url);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (bitmap is null)
            {
                // Не картинка (или недоступна) — показываем ссылку текстом.
                if (inlines.Contains(container))
                {
                    inlines.Remove(container);
                    inlines.Add(new Run(url)
                    {
                        Foreground = new SolidColorBrush(Color.FromRgb(120, 170, 255)),
                        TextDecorations = TextDecorations.Underline
                    });
                }

                return;
            }

            ((Image)container.Child!).Source = bitmap;
        });
    }
}
