using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SMSMock.Config;
using SMSMock.Core;
using Microsoft.AspNetCore.Http;

namespace SMSMock.Endpoints;

/// <summary>
/// Submail (赛邮) v4 SMS API endpoints used by AskForm's SubmailSender:
///   GET  /service/timestamp.json
///   POST /sms/send.json
///   POST /sms/xsend.json
///   POST /internationalsms/send.json
///   POST /internationalsms/xsend.json
/// </summary>
public static class SubmailEndpoints
{
    public static void Map(WebApplication app)
    {
        // Both the official root paths and an optional "/submail" prefix are supported,
        // so AskForm's SMSServer.Url can be "http://host:18081/submail".
        foreach (var prefix in new[] { "", "/submail" })
        {
            app.MapMethods(prefix + "/service/timestamp.json", new[] { "GET", "POST" }, async (HttpContext context) =>
            {
                context.Items[HttpContextKeys.RequestMeta] = new RequestMeta
                {
                    Provider = "submail",
                    Action = "service/timestamp",
                    Success = true,
                };

                await JsonUtil.WriteJsonAsync(context.Response, new Dictionary<string, object?>
                {
                    ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                });
            });

            MapSmsEndpoint(app, prefix + "/sms/send.json", "sms/send", template: false);
            MapSmsEndpoint(app, prefix + "/sms/xsend.json", "sms/xsend", template: true);
            MapSmsEndpoint(app, prefix + "/internationalsms/send.json", "internationalsms/send", template: false);
            MapSmsEndpoint(app, prefix + "/internationalsms/xsend.json", "internationalsms/xsend", template: true);
        }
    }

    private static void MapSmsEndpoint(WebApplication app, string path, string action, bool template)
    {
        app.MapPost(path, async (
            HttpContext context,
            MockConfigStore store,
            IdGenerator ids,
            FaultInjector faults,
            SmsMessageStore messages) =>
        {
            await HandleSendAsync(context, action, template, store, ids, faults, messages);
        });
    }

    private static async Task HandleSendAsync(
        HttpContext context,
        string action,
        bool template,
        MockConfigStore store,
        IdGenerator ids,
        FaultInjector faults,
        SmsMessageStore messages)
    {
        var rawBody = await JsonUtil.ReadBodyAsync(context.Request);
        var parameters = RequestParser.Parse(context.Request, rawBody);

        var appid = RequestParser.Get(parameters, "appid")?.Trim();
        var to = RequestParser.Get(parameters, "to")?.Trim();
        var signature = RequestParser.Get(parameters, "signature")?.Trim();
        var content = template ? null : RequestParser.Get(parameters, "content");
        var project = template ? RequestParser.Get(parameters, "project")?.Trim() : null;
        var tag = RequestParser.Get(parameters, "tag");

        var variables = ExtractVariables(parameters);
        var variablesJson = variables.Count > 0
            ? JsonSerializer.Serialize(variables, JsonUtil.Options)
            : null;

        var meta = new RequestMeta
        {
            Provider = "submail",
            Action = action,
            Recipient = to,
            Content = content ?? project,
            TemplateCode = project,
            TemplateParam = variablesJson,
            AppId = appid,
            Tag = tag,
            Project = project,
        };
        context.Items[HttpContextKeys.RequestMeta] = meta;

        var options = store.Current.Submail;

        if (options.ValidateRequiredParams)
        {
            if (string.IsNullOrEmpty(appid))
            {
                await WriteError(context, 200, "106", "appid is null");
                return;
            }

            if (string.IsNullOrEmpty(signature))
            {
                await WriteError(context, 200, "107", "signature is null");
                return;
            }

            if (string.IsNullOrEmpty(to))
            {
                await WriteError(context, 200, "108", "to is null");
                return;
            }

            if (template)
            {
                if (string.IsNullOrEmpty(project))
                {
                    await WriteError(context, 200, "110", "project is null");
                    return;
                }
            }
            else if (string.IsNullOrEmpty(content))
            {
                await WriteError(context, 200, "109", "content is null");
                return;
            }
        }

        if (options.VerifySignature)
        {
            var error = VerifySignature(parameters, options, appid, signature);
            if (error is not null)
            {
                await WriteError(context, 200, "102", error);
                return;
            }
        }

        var path = context.Request.Path.Value ?? string.Empty;
        var hit = faults.TryMatch("submail", action, path, to, content ?? project, project);
        if (hit is not null)
        {
            var rule = hit.Rule;
            if (rule.DelayMs > 0)
            {
                try
                {
                    await Task.Delay(rule.DelayMs, context.RequestAborted);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            if (!string.IsNullOrEmpty(rule.Code) ||
                !string.IsNullOrEmpty(rule.Message) ||
                rule.Status > 0)
            {
                await WriteError(
                    context,
                    rule.Status > 0 ? rule.Status : 200,
                    string.IsNullOrEmpty(rule.Code) ? "106" : rule.Code,
                    string.IsNullOrEmpty(rule.Message) ? "injected fault" : rule.Message);
                return;
            }
        }

        var messageId = ids.NextSubmailSendId();
        meta.MessageId = messageId;
        meta.Success = true;

        messages.Add(new SmsMessageRecord
        {
            Provider = "submail",
            Action = action,
            MessageId = messageId,
            RequestId = context.Items.TryGetValue(HttpContextKeys.RequestId, out var requestId)
                ? requestId as string
                : null,
            Recipient = to ?? string.Empty,
            Content = content,
            TemplateCode = project,
            TemplateParam = variablesJson,
            AppId = appid,
            Tag = tag,
            Project = project,
            CreatedAt = DateTimeOffset.Now,
        });

        await JsonUtil.WriteJsonAsync(context.Response, new Dictionary<string, object?>
        {
            ["status"] = "success",
            ["send_id"] = messageId,
            ["fee"] = options.DefaultFee,
            ["sms_credits"] = options.DefaultSmsCredits,
        });
    }

    private static Dictionary<string, string> ExtractVariables(IReadOnlyDictionary<string, string> parameters)
    {
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in parameters)
        {
            if (key.StartsWith("vars[", StringComparison.Ordinal) &&
                key.EndsWith(']') &&
                key.Length > "vars[]".Length)
            {
                variables[key["vars[".Length..^1]] = value;
            }
        }

        return variables;
    }

    private static string? VerifySignature(
        IReadOnlyDictionary<string, string> parameters,
        SubmailOptions options,
        string? appid,
        string? signature)
    {
        if (string.IsNullOrEmpty(options.AppId) || string.IsNullOrEmpty(options.AppKey))
            return "mock signature verification is enabled but AppId/AppKey is not configured";

        if (!string.Equals(appid, options.AppId, StringComparison.Ordinal))
            return "appid error";

        if (string.IsNullOrEmpty(signature))
            return "signature is null";

        var signType = RequestParser.Get(parameters, "sign_type") ?? "normal";
        if (signType.Equals("md5", StringComparison.OrdinalIgnoreCase) ||
            signType.Equals("sha1", StringComparison.OrdinalIgnoreCase))
        {
            var formatted = FormatRequest(parameters);
            if (formatted is null)
                return "signature error";

            var signString = $"{options.AppId}{options.AppKey}{formatted}{options.AppId}{options.AppKey}";
            var expected = signType.Equals("md5", StringComparison.OrdinalIgnoreCase)
                ? HashHex(signString, MD5.Create())
                : HashHex(signString, SHA1.Create());

            return string.Equals(expected, signature, StringComparison.OrdinalIgnoreCase)
                ? null
                : "signature error";
        }

        // "normal" (旧版): signature 直接传 appkey
        return string.Equals(signature, options.AppKey, StringComparison.Ordinal)
            ? null
            : "signature error";
    }

    private static string? FormatRequest(IReadOnlyDictionary<string, string> parameters)
    {
        var parts = parameters
            .Where(kv => !string.Equals(kv.Key, "signature", StringComparison.OrdinalIgnoreCase))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"{kv.Key}={kv.Value}")
            .ToList();

        return parts.Count == 0 ? null : string.Join("&", parts);
    }

    private static string HashHex(string input, HashAlgorithm algorithm)
    {
        using (algorithm)
        {
            var bytes = algorithm.ComputeHash(Encoding.UTF8.GetBytes(input));
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes)
                builder.Append(b.ToString("x2"));
            return builder.ToString();
        }
    }

    private static Task WriteError(HttpContext context, int statusCode, string code, string message)
    {
        return JsonUtil.WriteJsonAsync(context.Response, new Dictionary<string, object?>
        {
            ["status"] = "error",
            ["code"] = code,
            ["msg"] = message,
        }, statusCode);
    }
}
