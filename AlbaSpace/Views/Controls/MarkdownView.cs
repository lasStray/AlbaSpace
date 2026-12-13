using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AlbaSpace.Models;
using AlbaSpace.Services;

namespace AlbaSpace.Views.Controls;

public sealed class MarkdownView : StackPanel
{
    private const double ImageMaxWidth = 420;
    private const double ImageMaxHeight = 640;
    private static readonly FontFamily MonoFontFamily = new("Cascadia Code, JetBrains Mono, Consolas, monospace");
    private static readonly IBrush CodeBackgroundBrush = new SolidColorBrush(Color.FromArgb(70, 128, 128, 160));
    private static readonly IBrush LinkBrush = new SolidColorBrush(Color.FromRgb(120, 170, 255));

    public static readonly StyledProperty<string?> SourceProperty =
        AvaloniaProperty.Register<MarkdownView, string?>("Source");

    public static readonly StyledProperty<string?> MacroUserNameProperty =
        AvaloniaProperty.Register<MarkdownView, string?>("MacroUserName");

    public static readonly StyledProperty<string?> MacroCharacterNameProperty =
        AvaloniaProperty.Register<MarkdownView, string?>("MacroCharacterName");

    public static readonly StyledProperty<double> FontSizeProperty =
        AvaloniaProperty.Register<MarkdownView, double>("FontSize", 14.5);

    public static readonly StyledProperty<double> LineHeightProperty =
        AvaloniaProperty.Register<MarkdownView, double>("LineHeight", 22);

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<MarkdownView, IBrush?>("Foreground");

    public string? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public string? MacroUserName
    {
        get => GetValue(MacroUserNameProperty);
        set => SetValue(MacroUserNameProperty, value);
    }

    public string? MacroCharacterName
    {
        get => GetValue(MacroCharacterNameProperty);
        set => SetValue(MacroCharacterNameProperty, value);
    }

    public double FontSize
    {
        get => GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public double LineHeight
    {
        get => GetValue(LineHeightProperty);
        set => SetValue(LineHeightProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    static MarkdownView()
    {
        SourceProperty.Changed.AddClassHandler<MarkdownView>((v, e) => v.Render(e.NewValue as string));
        MacroUserNameProperty.Changed.AddClassHandler<MarkdownView>((v, e) => v.Render(v.Source));
        MacroCharacterNameProperty.Changed.AddClassHandler<MarkdownView>((v, e) => v.Render(v.Source));
        FontSizeProperty.Changed.AddClassHandler<MarkdownView>((v, e) => v.Render(v.Source));
        LineHeightProperty.Changed.AddClassHandler<MarkdownView>((v, e) => v.Render(v.Source));
        ForegroundProperty.Changed.AddClassHandler<MarkdownView>((v, e) => v.Render(v.Source));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ChatAppearanceSettings.Instance.PropertyChanged += OnAppearanceChanged;
        Render(Source);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ChatAppearanceSettings.Instance.PropertyChanged -= OnAppearanceChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnAppearanceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChatAppearanceSettings.ItalicColor) or nameof(ChatAppearanceSettings.BoldColor)
            or nameof(ChatAppearanceSettings.ItalicEnabled) or nameof(ChatAppearanceSettings.BoldEnabled))
            Render(Source);
    }

    private void Render(string? text)
    {
        Children.Clear();
        Spacing = 2;
        text = ChatMacroProcessor.Apply(text, new ChatMacroContext(MacroUserName, MacroCharacterName));
        if (string.IsNullOrWhiteSpace(text))
            return;

        var paragraphs = text
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n');

        foreach (var raw in paragraphs)
        {
            var paragraph = raw.TrimEnd();
            if (paragraph.Length > 0)
                RenderParagraph(paragraph);
        }
    }

    private static readonly System.Text.RegularExpressions.Regex HtmlTag = new(
        @"<(/?)\s*([a-zA-Z][a-zA-Z0-9]*)((?:\s+[^<>]*?)?)\s*/?>", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex HtmlColor = new(
        @"(?<![-\w])color\s*[:=]\s*[""']?\s*(#[0-9a-fA-F]{3,8}|[a-zA-Z]+)", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex HtmlSrc = new(
        @"src\s*=\s*[""']([^""']+)[""']", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private void RenderParagraph(string paragraph)
    {
        var buf = new StringBuilder();
        bool italic = false, bold = false, strike = false, underline = false;
        var colors = new System.Collections.Generic.Stack<IBrush?>();
        TextBlock? block = null;

        void Flush()
        {
            if (buf.Length == 0)
                return;

            block ??= NewTextBlock();
            var run = new Run(buf.ToString());
            var look = ChatAppearanceSettings.Instance;
            if (colors.Count > 0 && colors.Peek() is { } htmlColor)
                run.Foreground = htmlColor;
            if (underline)
                run.TextDecorations = TextDecorations.Underline;
            if (italic)
            {
                if (look.ItalicEnabled)
                    run.FontStyle = FontStyle.Italic;
                if (look.ItalicBrush is { } italicBrush)
                    run.Foreground = italicBrush;
            }
            if (bold)
            {
                if (look.BoldEnabled)
                    run.FontWeight = FontWeight.Bold;
                if (look.BoldBrush is { } boldBrush)
                    run.Foreground = boldBrush;
            }
            if (strike)
                run.TextDecorations = TextDecorations.Strikethrough;

            block.Inlines!.Add(run);
            buf.Clear();
        }

        var index = 0;
        while (index < paragraph.Length)
        {
            var ch = paragraph[index];

            if (ch == '<')
            {
                var tag = HtmlTag.Match(paragraph, index);
                if (tag.Success && tag.Index == index)
                {
                    var closing = tag.Groups[1].Length > 0;
                    var name = tag.Groups[2].Value.ToLowerInvariant();
                    var attrs = tag.Groups[3].Value;
                    Flush();
                    index += tag.Length;
                    switch (name)
                    {
                        case "b" or "strong": bold = !closing; break;
                        case "i" or "em": italic = !closing; break;
                        case "u": underline = !closing; break;
                        case "s" or "strike" or "del": strike = !closing; break;
                        case "br": block = null; break;
                        case "img" when !closing:
                            var src = HtmlSrc.Match(attrs);
                            if (src.Success)
                            {
                                AppendImage(src.Groups[1].Value);
                                block = null;
                            }
                            break;
                        case "font" or "span":
                            if (closing)
                            {
                                if (colors.Count > 0) colors.Pop();
                            }
                            else
                            {
                                var c = HtmlColor.Match(attrs);
                                IBrush? brush = null;
                                if (c.Success && Color.TryParse(c.Groups[1].Value, out var parsed))
                                    brush = new SolidColorBrush(parsed);
                                colors.Push(brush ?? (colors.Count > 0 ? colors.Peek() : null));
                            }
                            break;
                    }

                    continue;
                }
            }

            if (ch == '!')
            {
                var imageMatch = MarkdownInlineRenderer.ImageSyntax.Match(paragraph, index);
                if (imageMatch.Success && imageMatch.Index == index)
                {
                    Flush();
                    AppendImage(imageMatch.Groups[2].Value);
                    block = null;
                    index += imageMatch.Length;
                    continue;
                }
            }

            if (ch == '`')
            {
                int end = paragraph.IndexOf('`', index + 1);
                if (end > index)
                {
                    Flush();
                    block ??= NewTextBlock();
                    block.Inlines!.Add(new Run(paragraph.Substring(index + 1, end - index - 1))
                    {
                        FontFamily = MonoFontFamily,
                        Background = CodeBackgroundBrush,
                        FontSize = FontSize * 0.92
                    });
                    index = end + 1;
                    continue;
                }
            }
            else if (ch == '*')
            {
                bool dbl = index + 1 < paragraph.Length && paragraph[index + 1] == '*';
                int len = dbl ? 2 : 1;
                bool opening = (dbl ? bold : italic) == false;
                bool ok = opening
                    ? index + len < paragraph.Length && !char.IsWhiteSpace(paragraph[index + len]) && paragraph.IndexOf(new string('*', len), index + len) > 0
                    : true;
                if (ok)
                {
                    Flush();
                    if (dbl)
                        bold = !bold;
                    else
                        italic = !italic;
                    index += len;
                    continue;
                }
            }
            else if (ch == '~' && index + 1 < paragraph.Length && paragraph[index + 1] == '~')
            {
                Flush();
                strike = !strike;
                index += 2;
                continue;
            }
            else if (ch == 'h' && IsUrlStart(paragraph, index))
            {
                var urlMatch = MarkdownInlineRenderer.BareUrl.Match(paragraph, index);
                if (urlMatch.Success && urlMatch.Index == index)
                {
                    var url = urlMatch.Value.TrimEnd('.', ',', ')', ']', '!');
                    Flush();
                    index += url.Length;

                    if (RemoteImageCacheService.IsImageUrl(url))
                    {
                        AppendImage(url);
                        block = null;
                    }
                    else
                    {
                        block ??= NewTextBlock();
                        block.Inlines!.Add(new Run(url)
                        {
                            Foreground = LinkBrush,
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

    private SelectableTextBlock NewTextBlock()
    {
        var created = new SelectableTextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = FontSize,
            LineHeight = LineHeight,
            Foreground = Foreground,
            Inlines = new InlineCollection()
        };
        Children.Add(created);
        return created;
    }

    private static bool IsUrlStart(string text, int index) =>
        text[index..].StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        text[index..].StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    private void AppendImage(string url)
    {
        var source = url.Trim();
        if (source is "[IMG:GEN]" or "[IMG:ERROR]")
        {
            var failed = source == "[IMG:ERROR]";
            Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(42, 120, 170, 190)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 120, 170, 190)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8),
                Margin = new Thickness(0, 4),
                Child = new TextBlock
                {
                    Text = failed ? "Не удалось сгенерировать изображение" : "Генерирую изображение…",
                    FontSize = FontSize * 0.9,
                    Foreground = Foreground,
                    TextWrapping = TextWrapping.Wrap
                }
            });
            return;
        }

        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri))
        {
            Children.Add(new SelectableTextBlock
            {
                Text = url,
                TextWrapping = TextWrapping.Wrap,
                FontSize = FontSize,
                Foreground = Foreground
            });
            return;
        }

        var image = new Image
        {
            MaxWidth = ImageMaxWidth,
            MaxHeight = ImageMaxHeight,
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 4)
        };
        Children.Add(image);
        if (uri.Scheme == Uri.UriSchemeFile)
            _ = LoadLocalImageAsync(image, uri.LocalPath);
        else if (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            _ = LoadImageAsync(image, uri.AbsoluteUri);
        else
            Children.Remove(image);
    }

    private async Task LoadLocalImageAsync(Image image, string path)
    {
        try
        {
            var mediaRoot = Path.GetFullPath(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AlbaSpace", "media", "generated"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var fullPath = Path.GetFullPath(path);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!fullPath.StartsWith(mediaRoot, comparison) || !File.Exists(fullPath))
            {
                await Dispatcher.UIThread.InvokeAsync(() => Children.Remove(image));
                return;
            }

            await using var stream = File.OpenRead(fullPath);
            var bitmap = Bitmap.DecodeToWidth(stream, (int)ImageMaxWidth);
            await Dispatcher.UIThread.InvokeAsync(() => image.Source = bitmap);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            await Dispatcher.UIThread.InvokeAsync(() => Children.Remove(image));
        }
    }

    private async Task LoadImageAsync(Image image, string url)
    {
        var bitmap = await RemoteImageCacheService.Instance.GetAsync(url);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (bitmap is null)
            {
                var idx = Children.IndexOf(image);
                if (idx >= 0)
                {
                    Children[idx] = new SelectableTextBlock
                    {
                        Text = url,
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = FontSize,
                        Foreground = LinkBrush
                    };
                }

                return;
            }

            image.Source = bitmap;
        });
    }
}
