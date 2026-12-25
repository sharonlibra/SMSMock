using System.Text.RegularExpressions;
using SMSMock.Config;
using SMSMock.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace SMSMock.Endpoints;

/// <summary>
/// Aliyun Dysmsapi RPC endpoint used by AskForm's AlibabaCloud.SDK.Dysmsapi20170525 4.x client.
/// SDK v4 sends POST /?PhoneNumbers=...&amp;SignName=...&amp;TemplateCode=... with x-acs-action: SendSms;
/// older RPC clients put Action and parameters in the query string or form body.
/// </summary>
public static class AliyunEndpoints
{
    private static readonly Regex CredentialRegex = new(
        @"(?:Credential|AccessKeyId)=([^,\s]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static void Map(WebApplication app)
    {
        app.MapFallback(async (
            HttpContext context,
            MockConfigStore store,
            IdGenerator ids,
            FaultInjector faults,
            SmsMessageStore messages) =>
        {
            await HandleAsync(context, store, ids, faults, messages);
        });
    }

    private static async Task HandleAsync(
        HttpContext context,
        MockConfigStore store,
        IdGenerator ids,
        FaultInjector faults,
        SmsMessageStore messages)
    {
        var path = context.Request.Path.Value ?? "/";
        var rawBody = await JsonUtil.ReadBodyAsync(context.Request);
        var parameters = RequestParser.Parse(context.Request, rawBody);

        var action = context.Request.Headers["x-acs-action"].ToString();
        if (string.IsNullOrWhiteSpace(action))
            action = RequestParser.Get(parameters, "Action");
        action = action?.Trim() ?? string.Empty;

        var requestId = context.Items.TryGetValue(HttpContextKeys.RequestId, out var rid)
            ? rid as string
            : null;
        requestId ??= ids.NextRequestId();

        if (string.IsNullOrEmpty(action))
        {
            if (path == "/" &&
                (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)))
            {
                var env = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
                var webRoot = string.IsNullOrEmpty(env.WebRootPath)
                    ? Path.Combine(env.ContentRootPath, "wwwroot")
                    : env.WebRootPath;
                var indexFile = Path.Combine(webRoot, "index.html");
                if (File.Exists(indexFile))
                {
                    context.Response.ContentType = "text/html; charset=utf-8";
                    await context.Response.SendFileAsync(indexFile);
                    return;
                }
            }

            context.Items[HttpContextKeys.RequestMeta] = new RequestMeta
            {
                Provider = "aliyun",
                Action = string.Empty,
            };

            await WriteError(context, requestId, 404, "InvalidAction.NotFound",
                $"The action '{action}' is not supported by SMSMock.");
            return;
        }

        var phoneNumbers = RequestParser.Get(parameters, "PhoneNumbers")?.Trim() ?? string.Empty;
        var signName = RequestParser.Get(parameters, "SignName")?.Trim() ?? string.Empty;
        var templateCode = RequestParser.Get(parameters, "TemplateCode")?.Trim() ?? string.Empty;
        var templateParam = RequestParser.Get(parameters, "TemplateParam") ?? string.Empty;
        var accessKeyId = ExtractAccessKeyId(context.Request) ??
                          RequestParser.Get(parameters, "AccessKeyId");

        var meta = new RequestMeta
        {
            Provider = "aliyun",
            Action = action,
            Recipient = phoneNumbers,
            Content = templateParam,
            TemplateCode = templateCode,
            TemplateParam = templateParam,
            SignName = signName,
            AccessKeyId = accessKeyId,
            AppId = accessKeyId,
        };
        context.Items[HttpContextKeys.RequestMeta] = meta;

        if (!string.Equals(action, "SendSms", StringComparison.OrdinalIgnoreCase))
        {
            await WriteError(context, requestId, 404, "InvalidAction.NotFound",
                $"The action '{action}' is not supported by SMSMock.");
            return;
        }

        if (store.Current.Aliyun.ValidateRequiredParams)
        {
            if (string.IsNullOrEmpty(phoneNumbers))
            {
                await WriteError(context, requestId, 400, "MissingParameter",
                    "The parameter PhoneNumbers is required.");
                return;
            }

            if (string.IsNullOrEmpty(signName))
            {
                await WriteError(context, requestId, 400, "MissingParameter",
                    "The parameter SignName is required.");
                return;
            }

            if (string.IsNullOrEmpty(templateCode))
            {
                await WriteError(context, requestId, 400, "MissingParameter",
                    "The parameter TemplateCode is required.");
                return;
            }
        }

        var hit = faults.TryMatch("aliyun", "SendSms", path, phoneNumbers, templateParam, templateCode);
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
                    requestId,
                    rule.Status > 0 ? rule.Status : 200,
                    string.IsNullOrEmpty(rule.Code) ? "isv.BUSINESS_LIMIT_CONTROL" : rule.Code,
                    string.IsNullOrEmpty(rule.Message) ? "injected fault" : rule.Message);
                return;
            }
        }

        var bizId = ids.NextAliyunBizId();
        meta.MessageId = bizId;
        meta.Success = true;

        messages.Add(new SmsMessageRecord
        {
            Provider = "aliyun",
            Action = "SendSms",
            MessageId = bizId,
            RequestId = context.Items.TryGetValue(HttpContextKeys.RequestId, out var recordRequestId)
                ? recordRequestId as string
                : null,
            Recipient = phoneNumbers,
            TemplateCode = templateCode,
            TemplateParam = templateParam,
            SignName = signName,
            AppId = accessKeyId,
            CreatedAt = DateTimeOffset.Now,
        });

        await JsonUtil.WriteJsonAsync(context.Response, new Dictionary<string, object?>
        {
            ["RequestId"] = requestId,
            ["Code"] = "OK",
            ["Message"] = "OK",
            ["BizId"] = bizId,
        });
    }

    private static string? ExtractAccessKeyId(HttpRequest request)
    {
        var authorization = request.Headers.Authorization.ToString();
        if (string.IsNullOrEmpty(authorization))
            return null;

        var match = CredentialRegex.Match(authorization);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static Task WriteError(
        HttpContext context, string requestId, int statusCode, string code, string message)
    {
        return JsonUtil.WriteJsonAsync(context.Response, new Dictionary<string, object?>
        {
            ["RequestId"] = requestId,
            ["Code"] = code,
            ["Message"] = message,
        }, statusCode);
    }
}
