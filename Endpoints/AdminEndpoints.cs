using System.Text.Json;
using System.Text.Json.Nodes;
using SMSMock.Config;
using SMSMock.Core;
using Microsoft.AspNetCore.Http;

namespace SMSMock.Endpoints;

public static class AdminEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/health", (HttpContext context) =>
            JsonUtil.WriteJsonAsync(
                context.Response,
                new { status = "ok", time = DateTimeOffset.Now.ToString("O") }));

        var admin = app.MapGroup("/__admin");

        admin.MapGet("/requests", (HttpContext context, RequestRecorder recorder, int? take) =>
            JsonUtil.WriteJsonAsync(context.Response, recorder.List(take ?? 50)));

        admin.MapGet("/requests/{id}", (HttpContext context, string id, RequestRecorder recorder) =>
        {
            var record = recorder.Get(id);
            if (record is null)
                return JsonUtil.WriteJsonAsync(context.Response, new Dictionary<string, object?>
                {
                    ["error"] = $"Request '{id}' not found.",
                }, StatusCodes.Status404NotFound);

            return JsonUtil.WriteJsonAsync(context.Response, record);
        });

        admin.MapGet("/messages", (
            HttpContext context,
            SmsMessageStore messages,
            string? provider,
            string? to,
            int? take) =>
            JsonUtil.WriteJsonAsync(context.Response, messages.List(provider, to, take ?? 50)));

        admin.MapGet("/messages/{messageId}", (
            HttpContext context,
            string messageId,
            SmsMessageStore messages) =>
        {
            var message = messages.Get(messageId);
            if (message is null)
                return JsonUtil.WriteJsonAsync(context.Response, new Dictionary<string, object?>
                {
                    ["error"] = $"Message '{messageId}' not found.",
                }, StatusCodes.Status404NotFound);

            return JsonUtil.WriteJsonAsync(context.Response, message);
        });

        admin.MapDelete("/messages/{messageId}", (
            HttpContext context,
            string messageId,
            SmsMessageStore messages) =>
        {
            if (!messages.Remove(messageId))
                return JsonUtil.WriteJsonAsync(context.Response, new Dictionary<string, object?>
                {
                    ["error"] = $"Message '{messageId}' not found.",
                }, StatusCodes.Status404NotFound);

            return JsonUtil.WriteJsonAsync(context.Response, new { status = "ok" });
        });

        admin.MapPost("/reset", (
            HttpContext context,
            RequestRecorder recorder,
            SmsMessageStore messages,
            FaultInjector faults,
            IdGenerator ids) =>
        {
            recorder.Reset();
            messages.Reset();
            faults.Reset();
            ids.Reset();
            return JsonUtil.WriteJsonAsync(context.Response, new { status = "ok" });
        });

        admin.MapGet("/config", (HttpContext context, MockConfigStore store) =>
            JsonUtil.WriteJsonAsync(context.Response, store.Snapshot()));

        admin.MapPost("/config", async (
            HttpContext context,
            MockConfigStore store) =>
        {
            var raw = await JsonUtil.ReadBodyAsync(context.Request);
            if (string.IsNullOrWhiteSpace(raw))
            {
                await JsonUtil.WriteJsonAsync(context.Response, new Dictionary<string, object?>
                {
                    ["error"] = "Config body is required.",
                }, StatusCodes.Status400BadRequest);
                return;
            }

            JsonObject patch;
            try
            {
                var node = JsonNode.Parse(
                    raw,
                    documentOptions: new JsonDocumentOptions
                    {
                        AllowTrailingCommas = true,
                        CommentHandling = JsonCommentHandling.Skip,
                    });

                if (node is not JsonObject root)
                    throw new ArgumentException("Config body must be a JSON object.");

                var mockKey = root
                    .Select(kv => kv.Key)
                    .FirstOrDefault(k => string.Equals(k, "Mock", StringComparison.OrdinalIgnoreCase));

                patch = mockKey is not null && root[mockKey] is JsonObject mock ? mock : root;
            }
            catch (Exception ex)
            {
                await JsonUtil.WriteJsonAsync(context.Response, new Dictionary<string, object?>
                {
                    ["error"] = $"Invalid config JSON: {ex.Message}",
                }, StatusCodes.Status400BadRequest);
                return;
            }

            try
            {
                store.Replace(patch);
                await JsonUtil.WriteJsonAsync(context.Response, store.Snapshot());
            }
            catch (Exception ex)
            {
                await JsonUtil.WriteJsonAsync(context.Response, new Dictionary<string, object?>
                {
                    ["error"] = $"Invalid config: {ex.Message}",
                }, StatusCodes.Status400BadRequest);
            }
        });
    }
}
