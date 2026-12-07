using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Jellyfin.Plugin.Jellyreel;

/// <summary>Registers the startup filter that injects the Jellyreel home link into Jellyfin Web responses.</summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddTransient<IStartupFilter, HomeMenuStartupFilter>();
    }
}

/// <summary>Installs <see cref="HomeMenuMiddleware" /> at the front of the ASP.NET Core pipeline.</summary>
internal sealed class HomeMenuStartupFilter : IStartupFilter
{
    /// <inheritdoc />
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.UseMiddleware<HomeMenuMiddleware>();
            next(app);
        };
    }
}

/// <summary>Intercepts GET requests for Jellyfin Web's index document and injects the Jellyreel home-menu script.</summary>
internal sealed class HomeMenuMiddleware
{
    private readonly RequestDelegate _next;

    public HomeMenuMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var config = Plugin.Instance?.Configuration;
        if (config is not null && !config.Enabled)
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        if (!IsIndexRequest(context.Request))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        var headers = context.Request.Headers;
        var hadAcceptEncoding = TryTakeHeader(headers, HeaderNames.AcceptEncoding, out var acceptEncoding);
        var hadIfNoneMatch = TryTakeHeader(headers, HeaderNames.IfNoneMatch, out var ifNoneMatch);
        var hadIfModifiedSince = TryTakeHeader(headers, HeaderNames.IfModifiedSince, out var ifModifiedSince);

        var originalBody = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;

        try
        {
            await _next(context).ConfigureAwait(false);
        }
        finally
        {
            context.Response.Body = originalBody;
            RestoreHeader(headers, HeaderNames.AcceptEncoding, hadAcceptEncoding, acceptEncoding);
            RestoreHeader(headers, HeaderNames.IfNoneMatch, hadIfNoneMatch, ifNoneMatch);
            RestoreHeader(headers, HeaderNames.IfModifiedSince, hadIfModifiedSince, ifModifiedSince);
        }

        if (!context.Response.HasStarted
            && context.Response.StatusCode == StatusCodes.Status200OK
            && buffer.Length > 0
            && IsHtmlContentType(context.Response.ContentType))
        {
            var (decoded, html) = await TryDecodeBodyAsync(
                buffer,
                context.Response.Headers.ContentEncoding,
                context.RequestAborted).ConfigureAwait(false);

            if (decoded)
            {
                var activeYear = Data.WrappedStatsService.ResolveBannerYear(config);
                var patched = HomeMenuPatch.Inject(html, activeYear);
                if (!string.Equals(patched, html, StringComparison.Ordinal))
                {
                    var bytes = Encoding.UTF8.GetBytes(patched);
                    context.Response.Headers.Remove(HeaderNames.ContentEncoding);
                    context.Response.Headers.Remove(HeaderNames.TransferEncoding);
                    context.Response.Headers.Remove(HeaderNames.LastModified);
                    context.Response.Headers.ETag =
                        $"\"{Convert.ToHexStringLower(SHA256.HashData(bytes)).Substring(0, 16)}\"";
                    context.Response.ContentLength = bytes.Length;
                    await originalBody.WriteAsync(bytes, context.RequestAborted).ConfigureAwait(false);
                    return;
                }
            }
        }

        if (buffer.Length > 0)
        {
            buffer.Position = 0;
            await buffer.CopyToAsync(originalBody, context.RequestAborted).ConfigureAwait(false);
        }
    }

    private static bool IsIndexRequest(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method))
        {
            return false;
        }

        var path = request.Path.Value;
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        return path.EndsWith("/web/", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsHtmlContentType(string? contentType)
    {
        return !string.IsNullOrEmpty(contentType)
            && contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryTakeHeader(IHeaderDictionary headers, string name, out StringValues values)
    {
        if (headers.TryGetValue(name, out values))
        {
            headers.Remove(name);
            return true;
        }

        return false;
    }

    private static void RestoreHeader(IHeaderDictionary headers, string name, bool hadValue, StringValues values)
    {
        if (hadValue)
        {
            headers[name] = values;
        }
    }

    private static async Task<(bool Decoded, string Text)> TryDecodeBodyAsync(
        MemoryStream buffer,
        StringValues contentEncoding,
        CancellationToken cancellationToken)
    {
        buffer.Position = 0;
        var encoding = contentEncoding.ToString().Trim();

        Stream? decodedStream = encoding.ToLowerInvariant() switch
        {
            "" or "identity" => buffer,
            "gzip" => new GZipStream(buffer, CompressionMode.Decompress, leaveOpen: true),
            "br" => new BrotliStream(buffer, CompressionMode.Decompress, leaveOpen: true),
            "deflate" => new DeflateStream(buffer, CompressionMode.Decompress, leaveOpen: true),
            _ => null,
        };

        if (decodedStream is null)
        {
            return (false, string.Empty);
        }

        try
        {
            using var reader = new StreamReader(decodedStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            var text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            return (true, text);
        }
        finally
        {
            if (!ReferenceEquals(decodedStream, buffer))
            {
                await decodedStream.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
