namespace SMSMock.Core;

/// <summary>Records successfully accepted SMS messages, newest first.</summary>
public sealed class SmsMessageStore
{
    private readonly object _gate = new();
    private readonly List<SmsMessageRecord> _messages = new();
    private const int MaxMessages = 10_000;

    public void Add(SmsMessageRecord message)
    {
        lock (_gate)
        {
            _messages.Add(message);
            if (_messages.Count > MaxMessages)
                _messages.RemoveRange(0, _messages.Count - MaxMessages);
        }
    }

    public IReadOnlyList<SmsMessageRecord> List(string? provider, string? to, int take)
    {
        take = Math.Clamp(take, 1, 10_000);

        lock (_gate)
        {
            IEnumerable<SmsMessageRecord> query = Enumerable.Reverse(_messages);

            if (!string.IsNullOrWhiteSpace(provider))
            {
                query = query.Where(m =>
                    string.Equals(m.Provider, provider, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(to))
            {
                query = query.Where(m =>
                    m.Recipient.Contains(to, StringComparison.OrdinalIgnoreCase));
            }

            return query.Take(take).ToList();
        }
    }

    public SmsMessageRecord? Get(string messageId)
    {
        lock (_gate)
        {
            return _messages.FirstOrDefault(m =>
                string.Equals(m.MessageId, messageId, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool Remove(string messageId)
    {
        lock (_gate)
        {
            var index = _messages.FindIndex(m =>
                string.Equals(m.MessageId, messageId, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                return false;

            _messages.RemoveAt(index);
            return true;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _messages.Clear();
        }
    }
}

public sealed class SmsMessageRecord
{
    public string Provider { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string MessageId { get; set; } = string.Empty;
    /// <summary>Links to /__admin/requests/{RequestId} for full request/response details.</summary>
    public string? RequestId { get; set; }
    public string Recipient { get; set; } = string.Empty;
    public string? Content { get; set; }
    public string? TemplateCode { get; set; }
    public string? TemplateParam { get; set; }
    public string? SignName { get; set; }
    public string? AppId { get; set; }
    public string? Tag { get; set; }
    public string? Project { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
