using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace SMSMock.Core;

/// <summary>
/// Reads provider parameters from query string and request body.
/// Submail sends application/x-www-form-urlencoded; Aliyun SDK v4 puts business
/// parameters in the query string, while older RPC clients may use a form body.
/// </summary>
public static class RequestParser
{
    public static Dictionary<string, string> Parse(HttpRequest request, string rawBody)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (key, value) in request.Query)
        {
            result[key] = value.ToString();
        }

        if (string.IsNullOrWhiteSpace(rawBody))
            return result;

        var contentType = request.ContentType ?? string.Empty;

        if (contentType.Contains("json", StringComparison.OrdinalIgnoreCase) ||
            rawBody.TrimStart().StartsWith('{'))
        {
            try
            {
                using var document = JsonDocument.Parse(rawBody);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var property in document.RootElement.EnumerateObject())
                    {
                        result[property.Name] = property.Value.ValueKind switch
                        {
                            JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                            JsonValueKind.Null => string.Empty,
                            _ => property.Value.GetRawText(),
                        };
                    }
                }
            }
            catch (JsonException)
            {
                // Fall through and try form parsing below.
                ParseForm(rawBody, result);
            }

            return result;
        }

        if (contentType.Contains("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            return result;

        ParseForm(rawBody, result);
        return result;
    }

    private static void ParseForm(string rawBody, Dictionary<string, string> target)
    {
        if (string.IsNullOrWhiteSpace(rawBody))
            return;

        var parsed = QueryHelpers.ParseQuery(rawBody);
        foreach (var (key, value) in parsed)
        {
            target[key] = value.ToString();
        }
    }

    public static string? Get(IReadOnlyDictionary<string, string> parameters, string name)
    {
        if (parameters.TryGetValue(name, out var exact))
            return exact;

        foreach (var (key, value) in parameters)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                return value;
        }

        return null;
    }
}
