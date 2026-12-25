using System.Text.Encodings.Web;
using System.Text.Json;
using SMSMock.Config;
using SMSMock.Core;
using SMSMock.Endpoints;
using SMSMock.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

var builder = WebApplication.CreateBuilder(args);

var (initialOptions, initialNode) = MockConfigLoader.Load(
    builder.Environment.ContentRootPath,
    AppContext.BaseDirectory,
    Environment.GetEnvironmentVariable("MOCK_CONFIG_FILE"));

var configStore = new MockConfigStore(initialOptions, initialNode);

builder.Services.AddSingleton(configStore);
builder.Services.AddSingleton<FaultInjector>();
builder.Services.AddSingleton<IdGenerator>();
builder.Services.AddSingleton<RequestRecorder>();
builder.Services.AddSingleton<SmsMessageStore>();
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.PropertyNameCaseInsensitive = true;
    options.SerializerOptions.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
});

// Local runs bind to loopback only. In containers ASPNETCORE_URLS is set explicitly.
if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")) &&
    string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DOTNET_URLS")))
{
    builder.WebHost.UseUrls($"http://127.0.0.1:{initialOptions.Port}");
}

var app = builder.Build();

// Web UI at / (GET). POST / still falls through to the Aliyun RPC endpoint.
app.UseDefaultFiles();
app.UseStaticFiles();

// Outermost recorder: captures timing, status, and (capped) bodies.
app.UseMiddleware<RequestRecordingMiddleware>();

app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    if (context.Response.HasStarted)
    {
        context.Abort();
        return;
    }

    await JsonUtil.WriteJsonAsync(
        context.Response,
        new Dictionary<string, object?>
        {
            ["error"] = "Internal mock server error.",
        },
        StatusCodes.Status500InternalServerError);
}));

AdminEndpoints.Map(app);
SubmailEndpoints.Map(app);
AliyunEndpoints.Map(app);

var listenUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS")
                 ?? $"http://127.0.0.1:{initialOptions.Port}";
app.Logger.LogInformation(
    "SMSMock ready. urls={Urls} config={ConfigPath}",
    listenUrls,
    MockConfigLoader.LastLoadedPath ?? "(built-in defaults)");

app.Run();
