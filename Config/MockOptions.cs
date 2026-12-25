namespace SMSMock.Config;

/// <summary>
/// Effective mock configuration. Bound from the "Mock" section of appsettings.json
/// and replaceable at runtime through POST /__admin/config.
/// </summary>
public sealed class MockOptions
{
    public int Port { get; set; } = 18081;
    public SubmailOptions Submail { get; set; } = new();
    public AliyunOptions Aliyun { get; set; } = new();
    public RequestLogOptions RequestLog { get; set; } = new();
    public FaultInjectionOptions FaultInjection { get; set; } = new();

    /// <summary>Fills in defaults after a JSON merge that may contain nulls, then validates.</summary>
    public void NormalizeAndValidate()
    {
        Submail ??= new();
        Aliyun ??= new();
        RequestLog ??= new();
        FaultInjection ??= new();

        Submail.AppId ??= string.Empty;
        Submail.AppKey ??= string.Empty;
        Submail.DefaultFee = string.IsNullOrWhiteSpace(Submail.DefaultFee) ? "0.010" : Submail.DefaultFee;
        Submail.DefaultSmsCredits = string.IsNullOrWhiteSpace(Submail.DefaultSmsCredits)
            ? "1"
            : Submail.DefaultSmsCredits;

        RequestLog.Capacity = Math.Clamp(
            RequestLog.Capacity <= 0 ? 500 : RequestLog.Capacity, 1, 100_000);
        RequestLog.MaxBodyChars = Math.Clamp(
            RequestLog.MaxBodyChars <= 0 ? 65536 : RequestLog.MaxBodyChars, 1024, 1_048_576);

        FaultInjection.Rules ??= new();
        foreach (var rule in FaultInjection.Rules)
        {
            rule.Provider ??= string.Empty;
            rule.Action ??= string.Empty;
            rule.PathContains ??= string.Empty;
            rule.To ??= string.Empty;
            rule.ToContains ??= string.Empty;
            rule.ContentContains ??= string.Empty;
            rule.TemplateCode ??= string.Empty;
            rule.Code ??= string.Empty;
            rule.Message ??= string.Empty;
            rule.DelayMs = Math.Clamp(rule.DelayMs, 0, 600_000);
            if (rule.Status is < 0 or > 599)
                rule.Status = 0;
            if (rule.Times < 0)
                rule.Times = 0;
        }

        if (Port is < 1 or > 65535)
            Port = 18081;
    }
}

public sealed class SubmailOptions
{
    /// <summary>
    /// When true, requests must carry a valid signature. Supports normal (signature = AppKey),
    /// md5 and sha1 modes used by AskForm's SubmailSender.
    /// </summary>
    public bool VerifySignature { get; set; }

    public string AppId { get; set; } = string.Empty;
    public string AppKey { get; set; } = string.Empty;
    public string DefaultFee { get; set; } = "0.010";
    public string DefaultSmsCredits { get; set; } = "1";
    public bool ValidateRequiredParams { get; set; } = true;
}

public sealed class AliyunOptions
{
    public bool ValidateRequiredParams { get; set; } = true;
}

public sealed class RequestLogOptions
{
    public int Capacity { get; set; } = 500;
    public bool StoreBodies { get; set; } = true;
    public int MaxBodyChars { get; set; } = 65536;
}

public sealed class FaultInjectionOptions
{
    public bool Enabled { get; set; }
    public List<FaultRule> Rules { get; set; } = new();
}

public sealed class FaultRule
{
    /// <summary>"submail", "aliyun" or empty for any provider.</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>Action / API name, e.g. "sms/send", "sms/xsend", "SendSms".</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>Substring match against the request path (case-insensitive).</summary>
    public string PathContains { get; set; } = string.Empty;

    /// <summary>Exact recipient match (Submail "to" or Aliyun "PhoneNumbers").</summary>
    public string To { get; set; } = string.Empty;

    public string ToContains { get; set; } = string.Empty;

    /// <summary>Substring match against SMS content (Submail) or template params (Aliyun).</summary>
    public string ContentContains { get; set; } = string.Empty;

    /// <summary>Exact match against Aliyun TemplateCode or Submail project.</summary>
    public string TemplateCode { get; set; } = string.Empty;

    /// <summary>HTTP status to return when faulting. 0 = provider default (HTTP 200).</summary>
    public int Status { get; set; }

    /// <summary>Provider error code. Empty with empty Message and Status 0 = delay only.</summary>
    public string Code { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public int DelayMs { get; set; }

    /// <summary>0 = permanent; n = active for n hits and then auto-disabled.</summary>
    public int Times { get; set; }
}
