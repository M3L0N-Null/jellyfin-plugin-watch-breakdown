using System.IO.Compression;
using System.Text;
using Jellyfin.Plugin.WatchBreakdown.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.WatchBreakdown.Tests;

public class ScriptInjectionMiddlewareTests
{
    private static async Task<(HttpContext Context, string Body)> RunMiddlewareAsync(
        string path,
        string responseBody,
        string contentType = "text/html; charset=utf-8",
        int statusCode = 200,
        string? contentEncoding = null,
        string pathBase = "",
        bool enabled = true,
        string method = "GET")
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.PathBase = pathBase;
        context.Request.Path = path;
        context.Request.Headers["If-None-Match"] = "\"old-etag\"";
        context.Request.Headers["If-Modified-Since"] = "Wed, 21 Oct 2025 07:28:00 GMT";

        var outputStream = new MemoryStream();
        context.Response.Body = outputStream;

        RequestDelegate next = async ctx =>
        {
            ctx.Response.StatusCode = statusCode;
            ctx.Response.ContentType = contentType;
            ctx.Response.Headers["ETag"] = "\"abc123\"";

            var rawBytes = Encoding.UTF8.GetBytes(responseBody);
            if (contentEncoding == "gzip")
            {
                ctx.Response.Headers["Content-Encoding"] = "gzip";
                using var ms = new MemoryStream();
                await using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
                {
                    await gz.WriteAsync(rawBytes);
                }

                await ctx.Response.Body.WriteAsync(ms.ToArray());
            }
            else if (contentEncoding == "br")
            {
                ctx.Response.Headers["Content-Encoding"] = "br";
                using var ms = new MemoryStream();
                await using (var br = new BrotliStream(ms, CompressionLevel.Fastest, leaveOpen: true))
                {
                    await br.WriteAsync(rawBytes);
                }

                await ctx.Response.Body.WriteAsync(ms.ToArray());
            }
            else
            {
                await ctx.Response.Body.WriteAsync(rawBytes);
            }
        };

        var middleware = new ScriptInjectionMiddleware(
            next,
            NullLogger<ScriptInjectionMiddleware>.Instance,
            () => enabled,
            () => "1.0.0.0");

        await middleware.InvokeAsync(context);

        outputStream.Seek(0, SeekOrigin.Begin);
        using var reader = new StreamReader(outputStream, Encoding.UTF8);
        return (context, await reader.ReadToEndAsync());
    }

    [Theory]
    [InlineData("/web", "/WatchBreakdown/client.js?v=1.0.0.0")]
    [InlineData("/web/", "/WatchBreakdown/client.js?v=1.0.0.0")]
    [InlineData("/web/index.html", "/WatchBreakdown/client.js?v=1.0.0.0")]
    [InlineData("/jellyfin/web/index.html", "/jellyfin/WatchBreakdown/client.js?v=1.0.0.0")]
    public async Task InjectsScriptTagIntoWebIndexHtmlAndRespectsBaseUrl(string requestPath, string expectedSrc)
    {
        var html = "<!doctype html><html><body><div id=\"app\"></div></body></html>";
        var (ctx, result) = await RunMiddlewareAsync(requestPath, html);

        Assert.Contains($"<script defer {ScriptInjectionMiddleware.InjectionMarker} src=\"{expectedSrc}\"></script></body>", result);
        Assert.False(ctx.Request.Headers.ContainsKey("If-None-Match"));
        Assert.False(ctx.Response.Headers.ContainsKey("ETag"));
        Assert.Equal(Encoding.UTF8.GetByteCount(result), ctx.Response.ContentLength);
    }

    [Theory]
    [InlineData("gzip")]
    [InlineData("br")]
    public async Task DecompressesCompressedResponsesAndInjectsCleanly(string encoding)
    {
        var html = "<html><body><h1>Jellyfin</h1></body></html>";
        var (ctx, result) = await RunMiddlewareAsync("/web/index.html", html, contentEncoding: encoding);

        Assert.Contains(ScriptInjectionMiddleware.InjectionMarker, result);
        Assert.False(ctx.Response.Headers.ContainsKey("Content-Encoding"));
    }

    [Fact]
    public async Task DoesNotDoubleInjectWhenMarkerAlreadyPresent()
    {
        var html = $"<html><body><script defer {ScriptInjectionMiddleware.InjectionMarker} src=\"/WatchBreakdown/client.js\"></script></body></html>";
        var (_, result) = await RunMiddlewareAsync("/web/index.html", html);

        var occurrences = result.Split(ScriptInjectionMiddleware.InjectionMarker).Length - 1;
        Assert.Equal(1, occurrences);
    }

    [Fact]
    public async Task SkipsInjectionWhenDisabledOrNonWebPathOrJson()
    {
        var html = "<html><body>test</body></html>";

        var (_, disabledResult) = await RunMiddlewareAsync("/web/index.html", html, enabled: false);
        Assert.DoesNotContain(ScriptInjectionMiddleware.InjectionMarker, disabledResult);

        var (_, apiResult) = await RunMiddlewareAsync("/Items/123", html);
        Assert.DoesNotContain(ScriptInjectionMiddleware.InjectionMarker, apiResult);

        var (_, jsonResult) = await RunMiddlewareAsync("/web/index.html", "{\"ok\":true}", contentType: "application/json");
        Assert.DoesNotContain(ScriptInjectionMiddleware.InjectionMarker, jsonResult);
    }
}
