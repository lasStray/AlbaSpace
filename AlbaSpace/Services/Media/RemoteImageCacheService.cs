using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;

namespace AlbaSpace.Services;

/// <summary>Загружает изображения по URL и кэширует их на диске.</summary>
public sealed class RemoteImageCacheService
{
    private static readonly string CacheDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AlbaSpace", "image-cache");

    private static readonly HttpClient HttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private readonly ConcurrentDictionary<string, Task<Bitmap?>> _inflight = new();

    public static RemoteImageCacheService Instance { get; } = new();

    public static bool IsImageUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return false;

        var path = uri.AbsolutePath;
        return path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".avif", StringComparison.OrdinalIgnoreCase);
    }

    public Task<Bitmap?> GetAsync(string url) => _inflight.GetOrAdd(url, DownloadAsync);

    private async Task<Bitmap?> DownloadAsync(string url)
    {
        Directory.CreateDirectory(CacheDirectory);
        var cachePath = Path.Combine(CacheDirectory, GetCacheFileName(url));

        try
        {
            if (File.Exists(cachePath))
            {
                var cached = TryLoad(cachePath);
                if (cached is not null)
                    return cached;

                File.Delete(cachePath);
            }

            using var response = await HttpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode)
                return null;

            var contentType = response.Content.Headers.ContentType?.MediaType;
            if (contentType is not null &&
                !contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            await using (var source = await response.Content.ReadAsStreamAsync())
            await using (var target = File.Create(cachePath))
            {
                await source.CopyToAsync(target);
            }

            return TryLoad(cachePath);
        }
        catch
        {
            try
            {
                if (File.Exists(cachePath))
                    File.Delete(cachePath);
            }
            catch
            {
                // ignore cleanup failures
            }

            return null;
        }
        finally
        {
            _inflight.TryRemove(url, out _);
        }
    }

    private static Bitmap? TryLoad(string path)
    {
        try
        {
            return new Bitmap(path);
        }
        catch
        {
            return null;
        }
    }

    private static string GetCacheFileName(string url)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant();
        var extension = Path.GetExtension(new Uri(url).AbsolutePath);
        if (string.IsNullOrWhiteSpace(extension) || extension.Length > 6)
            extension = ".img";

        return $"{hash}{extension.ToLowerInvariant()}";
    }
}
