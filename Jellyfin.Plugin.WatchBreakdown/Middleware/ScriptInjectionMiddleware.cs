using System.IO.Compression;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.WatchBreakdown.Middleware;

/// <summary>
/// Intercepts Jellyfin Web's index.html response in memory and appends the Watch Breakdown client script tag.
/// </summary>
public sealed class ScriptInjectionMiddleware
{
    internal const string InjectionMarker = "data-plugin=\"watch-breakdown\"";

    private readonly RequestDelegate _next;
    private readonly ILogger<ScriptInjectionMiddleware> _logger;
    private readonly Func<bool> _isEnabled;
    private readonly Func<string> _getVersion;

    public ScriptInjectionMiddleware(
        RequestDelegate next,
        ILogger<ScriptInjectionMiddleware> logger)
        : this(
            next,
            logger,
            () => Plugin.Instance?.Configuration.EnableContextMenuInjection ?? true,
            () => Plugin.Instance?.Version.ToString() ?? "1.0.0.0")
    {
    }

    internal ScriptInjectionMiddleware(
        RequestDelegate next,
        ILogger<ScriptInjectionMiddleware> logger,
        Func<bool> isEnabled,
        Func<string> getVersion)
    {
        _next = next;
        _logger = logger;
        _isEnabled = isEnabled;
        _getVersion = getVersion;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!_isEnabled() || !IsWebIndexRequest(context.Request))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        // Prevent a pre-plugin cached 304 Not Modified response from hiding the injected script.
        context.Request.Headers.Remove("If-None-Match");
        context.Request.Headers.Remove("If-Modified-Since");

        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;

        try
        {
            await _next(context).ConfigureAwait(false);

            buffer.Seek(0, SeekOrigin.Begin);
            context.Response.Body = originalBody;

            if (context.Response.StatusCode != StatusCodes.Status200OK ||
                !IsHtmlResponse(context.Response.ContentType) ||
                HttpMethods.IsHead(context.Request.Method))
            {
                await buffer.CopyToAsync(originalBody).ConfigureAwait(false);
                return;
            }

            var encoding = context.Response.Headers.ContentEncoding.ToString();
            var html = await ReadHtmlAsync(buffer, encoding).ConfigureAwait(false);

            var bodyCloseIndex = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            if (bodyCloseIndex < 0 || html.Contains(InjectionMarker, StringComparison.Ordinal))
            {
                buffer.Seek(0, SeekOrigin.Begin);
                await buffer.CopyToAsync(originalBody).ConfigureAwait(false);
                return;
            }

            var scriptUrl = BuildScriptUrl(context.Request.PathBase, context.Request.Path, _getVersion());
            var scriptTag = $"<script defer {InjectionMarker} src=\"{scriptUrl}\"></script>";
            var modifiedHtml = string.Concat(
                html.AsSpan(0, bodyCloseIndex),
                scriptTag,
                html.AsSpan(bodyCloseIndex));

            var outputBytes = Encoding.UTF8.GetBytes(modifiedHtml);
            context.Response.Headers.Remove("Content-Encoding");
            context.Response.Headers.Remove("ETag");
            context.Response.ContentLength = outputBytes.Length;

            await originalBody.WriteAsync(outputBytes).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Watch Breakdown script injection failed; serving original response.");
            context.Response.Body = originalBody;
            if (buffer.CanSeek && buffer.Length > 0 && !context.Response.HasStarted)
            {
                buffer.Seek(0, SeekOrigin.Begin);
                await buffer.CopyToAsync(originalBody).ConfigureAwait(false);
            }
        }
        finally
        {
            context.Response.Body = originalBody;
        }
    }

    internal static bool IsWebIndexRequest(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            return false;
        }

        var path = request.Path.Value ?? string.Empty;
        return path.EndsWith("/web", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith("/web/", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase);
    }

    internal static string BuildScriptUrl(PathString pathBase, PathString path, string version)
    {
        var pathValue = path.Value ?? string.Empty;
        var webIndex = pathValue.LastIndexOf("/web", StringComparison.OrdinalIgnoreCase);
        var pathBeforeWeb = webIndex > 0 ? pathValue[..webIndex] : string.Empty;
        var combinedBase = (pathBase.Value ?? string.Empty).TrimEnd('/') + pathBeforeWeb.TrimEnd('/');
        return $"{combinedBase}/WatchBreakdown/client.js?v={Uri.EscapeDataString(version)}";
    }

    private static bool IsHtmlResponse(string? contentType)
    {
        return !string.IsNullOrEmpty(contentType) &&
               contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> ReadHtmlAsync(MemoryStream stream, string contentEncoding)
    {
        stream.Seek(0, SeekOrigin.Begin);

        if (contentEncoding.Contains("gzip", StringComparison.OrdinalIgnoreCase))
        {
            await using var gzip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
            using var reader = new StreamReader(gzip, Encoding.UTF8);
            return await reader.ReadToEndAsync().ConfigureAwait(false);
        }

        if (contentEncoding.Contains("br", StringComparison.OrdinalIgnoreCase))
        {
            await using var brotli = new BrotliStream(stream, CompressionMode.Decompress, leaveOpen: true);
            using var reader = new StreamReader(brotli, Encoding.UTF8);
            return await reader.ReadToEndAsync().ConfigureAwait(false);
        }

        if (contentEncoding.Contains("deflate", StringComparison.OrdinalIgnoreCase))
        {
            await using var deflate = new DeflateStream(stream, CompressionMode.Decompress, leaveOpen: true);
            using var reader = new StreamReader(deflate, Encoding.UTF8);
            return await reader.ReadToEndAsync().ConfigureAwait(false);
        }

        using var plainReader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return await plainReader.ReadToEndAsync().ConfigureAwait(false);
    }
}
