using System.Diagnostics;
using System.Text;
using SMSMock.Config;
using SMSMock.Core;
using Microsoft.AspNetCore.Http;

namespace SMSMock.Middleware;

public sealed class RequestRecordingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly RequestRecorder _recorder;
    private readonly MockConfigStore _store;
    private readonly IdGenerator _ids;
    private readonly ILogger<RequestRecordingMiddleware> _logger;

    public RequestRecordingMiddleware(
        RequestDelegate next,
        RequestRecorder recorder,
        MockConfigStore store,
        IdGenerator ids,
        ILogger<RequestRecordingMiddleware> logger)
    {
        _next = next;
        _recorder = recorder;
        _store = store;
        _ids = ids;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        if (path.StartsWith("/__admin", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/health", StringComparison.OrdinalIgnoreCase) ||
            (path == "/" &&
             (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) &&
             string.IsNullOrEmpty(context.Request.Headers["x-acs-action"]) &&
             !context.Request.Query.ContainsKey("Action")))
        {
            await _next(context);
            return;
        }

        var id = _ids.NextRequestId();
        context.Items[HttpContextKeys.RequestId] = id;
        context.Response.Headers["X-Mock-Request-Id"] = id;
        var stopwatch = Stopwatch.StartNew();

        var rawRequestBody = string.Empty;
        if (HttpMethods.IsPost(context.Request.Method) ||
            HttpMethods.IsPut(context.Request.Method) ||
            HttpMethods.IsPatch(context.Request.Method))
        {
            try
            {
                rawRequestBody = await JsonUtil.ReadBodyAsync(context.Request);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not pre-read request body for recording.");
            }
        }

        var options = _store.Current;
        var maxBodyChars = Math.Max(1024, options.RequestLog.MaxBodyChars);
        var originalBody = context.Response.Body;
        var capture = new CapturingStream(originalBody, maxBodyChars);
        context.Response.Body = capture;

        var statusCode = StatusCodes.Status500InternalServerError;
        try
        {
            await _next(context);
            statusCode = context.Response.StatusCode;
        }
        finally
        {
            try
            {
                await capture.FlushAsync(context.RequestAborted);
            }
            catch
            {
                // The client may already be gone; recording still matters.
            }

            context.Response.Body = originalBody;
            stopwatch.Stop();

            var meta = context.Items.TryGetValue(HttpContextKeys.RequestMeta, out var metaValue)
                ? metaValue as RequestMeta
                : null;
            meta ??= new RequestMeta
            {
                Provider = "unknown",
                Action = path.Trim('/'),
            };

            var record = new RequestRecord
            {
                Id = id,
                Timestamp = DateTimeOffset.Now,
                Provider = meta.Provider,
                Action = meta.Action,
                Method = context.Request.Method,
                Path = path,
                Query = options.RequestLog.StoreBodies
                    ? JsonUtil.Redact(context.Request.QueryString.Value ?? string.Empty)
                    : null,
                Recipient = meta.Recipient,
                Content = meta.Content,
                TemplateCode = meta.TemplateCode,
                TemplateParam = meta.TemplateParam,
                SignName = meta.SignName,
                AppId = meta.AppId,
                Tag = meta.Tag,
                Project = meta.Project,
                AccessKeyId = meta.AccessKeyId,
                MessageId = meta.MessageId,
                Success = meta.Success,
                StatusCode = statusCode,
                DurationMs = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1),
                RequestBody = options.RequestLog.StoreBodies
                    ? FormatBody(rawRequestBody, options.RequestLog)
                    : null,
                ResponseBody = options.RequestLog.StoreBodies
                    ? FormatBody(capture.Text, options.RequestLog)
                    : null,
            };

            _recorder.Add(record);

            _logger.LogInformation(
                "[SMSMock] {Provider} {Action} {Method} {Path} to={Recipient} status={Status} {Elapsed:0.0}ms id={Id}",
                record.Provider,
                record.Action,
                record.Method,
                record.Path,
                record.Recipient ?? "-",
                record.StatusCode,
                record.DurationMs,
                record.Id);
        }
    }

    private static string FormatBody(string body, RequestLogOptions options)
    {
        if (string.IsNullOrEmpty(body))
            return string.Empty;

        body = JsonUtil.Redact(body);
        return JsonUtil.Truncate(body, Math.Max(1024, options.MaxBodyChars));
    }
}

/// <summary>
/// Forwards writes to the real response stream while keeping a capped UTF-8 copy
/// for /__admin/requests/{id}.
/// </summary>
internal sealed class CapturingStream : Stream
{
    private readonly Stream _inner;
    private readonly int _maxChars;
    private readonly StringBuilder _builder = new();
    private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
    private readonly object _gate = new();

    public CapturingStream(Stream inner, int maxChars)
    {
        _inner = inner;
        _maxChars = maxChars;
    }

    public string Text
    {
        get
        {
            lock (_gate)
                return _builder.ToString();
        }
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    private void Capture(ReadOnlySpan<byte> bytes)
    {
        lock (_gate)
        {
            var remaining = _maxChars - _builder.Length;
            if (remaining <= 0 || bytes.IsEmpty)
                return;

            var charCount = _decoder.GetCharCount(bytes, flush: false);
            if (charCount == 0)
                return;

            var chars = new char[charCount];
            _decoder.GetChars(bytes, chars, flush: false);

            _builder.Append(chars, 0, Math.Min(charCount, remaining));
        }
    }

    public override void Flush() => _inner.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);

    public override void Write(byte[] buffer, int offset, int count)
    {
        Capture(buffer.AsSpan(offset, count));
        _inner.Write(buffer, offset, count);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        Capture(buffer.AsSpan(offset, count));
        return _inner.WriteAsync(buffer, offset, count, cancellationToken);
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Capture(buffer.Span);
        return _inner.WriteAsync(buffer, cancellationToken);
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        // Never dispose the wrapped response stream.
        base.Dispose(disposing);
    }
}
