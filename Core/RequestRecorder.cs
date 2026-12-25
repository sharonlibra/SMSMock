using SMSMock.Config;

namespace SMSMock.Core;

/// <summary>In-memory ring buffer; nothing is written to disk.</summary>
public sealed class RequestRecorder
{
    private readonly object _gate = new();
    private readonly Queue<RequestRecord> _records = new();
    private readonly MockConfigStore _store;

    public RequestRecorder(MockConfigStore store) => _store = store;

    public void Add(RequestRecord record)
    {
        var capacity = Math.Max(1, _store.Current.RequestLog.Capacity);

        lock (_gate)
        {
            _records.Enqueue(record);
            while (_records.Count > capacity)
                _records.Dequeue();
        }
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<RequestSummary> List(int take)
    {
        take = Math.Clamp(take, 1, 10_000);

        lock (_gate)
        {
            return _records
                .Reverse()
                .Take(take)
                .Select(ToSummary)
                .ToList();
        }
    }

    public RequestRecord? Get(string id)
    {
        lock (_gate)
        {
            return _records.FirstOrDefault(r =>
                string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _records.Clear();
        }
    }

    private static RequestSummary ToSummary(RequestRecord record) => new()
    {
        Id = record.Id,
        Timestamp = record.Timestamp,
        Provider = record.Provider,
        Action = record.Action,
        Method = record.Method,
        Path = record.Path,
        Recipient = record.Recipient,
        TemplateCode = record.TemplateCode,
        MessageId = record.MessageId,
        Success = record.Success,
        StatusCode = record.StatusCode,
        DurationMs = record.DurationMs,
    };
}

public sealed class RequestRecord
{
    public string Id { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string? Query { get; set; }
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
    public int StatusCode { get; set; }
    public double DurationMs { get; set; }
    public string? RequestBody { get; set; }
    public string? ResponseBody { get; set; }
}

public sealed class RequestSummary
{
    public string Id { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string? Recipient { get; set; }
    public string? TemplateCode { get; set; }
    public string? MessageId { get; set; }
    public bool Success { get; set; }
    public int StatusCode { get; set; }
    public double DurationMs { get; set; }
}
