using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace SMSMock.Core;

public static class JsonUtil
{
    /// <summary>Used for both config binding and responses. Web defaults = camelCase + case-insensitive.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly Regex FormSensitiveRegex = new(
        @"(?i)(\b(?:signature|password|accesskeysecret|access_key_secret|appkey)=)([^&\s]*)",
        RegexOptions.Compiled);

    private static readonly Regex JsonSensitiveRegex = new(
        @"(?i)(""(?:signature|password|accessKeySecret|app[_-]?key)""\s*:\s*"")([^""]*)("")",
        RegexOptions.Compiled);

    public static async Task<string> ReadBodyAsync(HttpRequest request, int maxChars = 4_194_304)
    {
        if (request.HttpContext.Items.TryGetValue(HttpContextKeys.RawBody, out var cached) &&
            cached is string cachedText)
        {
            return cachedText;
        }

        if (!request.Body.CanRead)
            return string.Empty;

        request.EnableBuffering();
        using var reader = new StreamReader(
            request.Body,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: false,
            bufferSize: 8192,
            leaveOpen: true);

        var text = await reader.ReadToEndAsync();
        request.Body.Position = 0;

        if (text.Length > maxChars)
            text = text[..maxChars];

        request.HttpContext.Items[HttpContextKeys.RawBody] = text;
        return text;
    }

    public static Task WriteJsonAsync(
        HttpResponse response,
        object? value,
        int statusCode = StatusCodes.Status200OK,
        CancellationToken ct = default)
    {
        if (response.HasStarted)
            return Task.CompletedTask;

        response.StatusCode = statusCode;
        response.ContentType = "application/json; charset=utf-8";

        var json = value switch
        {
            null => "null",
            JsonNode node => node.ToJsonString(Options),
            JsonElement element => element.GetRawText(),
            _ => JsonSerializer.Serialize(value, Options),
        };

        return response.WriteAsync(json, ct);
    }

    public static Task WriteTextAsync(
        HttpResponse response,
        int statusCode,
        string text,
        string contentType = "text/plain; charset=utf-8",
        CancellationToken ct = default)
    {
        if (response.HasStarted)
            return Task.CompletedTask;

        response.StatusCode = statusCode;
        response.ContentType = contentType;
        return response.WriteAsync(text, ct);
    }

    public static string Redact(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        text = FormSensitiveRegex.Replace(text, "$1***");
        return JsonSensitiveRegex.Replace(text, "$1***$3");
    }

    public static string Truncate(string text, int maxChars)
        => text.Length <= maxChars ? text : text[..maxChars] + "\n...[truncated]";
}

public sealed class RequestMeta
{
    public string Provider { get; set; } = "unknown";
    public string Action { get; set; } = string.Empty;
    public string? Recipient { get; set; }
    public string? Content { get; set; }
    public string? TemplateCode { get; set; }
    public string? TemplateParam { get; set; }
    public string? SignName { get; set; }
    public string? AppId { get; set; }
    public string? Tag { get; set; }
    public string? Project { get; set; }
    public string? AccessKeyId { get; set; }
    public string? MessageId { get; set; }
    public bool Success { get; set; }
}

public static class HttpContextKeys
{
    public const string RawBody = "SMSMock.RawBody";
    public const string RequestMeta = "SMSMock.RequestMeta";
    public const string RequestId = "SMSMock.RequestId";
}
