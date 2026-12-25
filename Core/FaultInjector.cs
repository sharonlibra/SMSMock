using SMSMock.Config;

namespace SMSMock.Core;

/// <summary>
/// Matches fault rules and keeps per-rule hit counters. Counters reset when the
/// configuration version changes or /__admin/reset is called.
/// </summary>
public sealed class FaultInjector
{
    private readonly MockConfigStore _store;
    private readonly object _gate = new();
    private int[] _counters = Array.Empty<int>();
    private int _version = -1;

    public FaultInjector(MockConfigStore store) => _store = store;

    public FaultMatch? TryMatch(
        string provider,
        string action,
        string path,
        string? recipient,
        string? content,
        string? templateCode)
    {
        var config = _store.Current.FaultInjection;
        if (config is null || !config.Enabled || config.Rules.Count == 0)
            return null;

        lock (_gate)
        {
            var version = _store.Version;
            if (version != _version || _counters.Length != config.Rules.Count)
            {
                _version = version;
                _counters = new int[config.Rules.Count];
            }

            for (var i = 0; i < config.Rules.Count; i++)
            {
                var rule = config.Rules[i];

                if (!string.IsNullOrEmpty(rule.Provider) &&
                    !string.Equals(rule.Provider, provider, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.IsNullOrEmpty(rule.Action) &&
                    !string.Equals(rule.Action, action, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.IsNullOrEmpty(rule.PathContains) &&
                    !path.Contains(rule.PathContains, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.IsNullOrEmpty(rule.To) &&
                    !string.Equals(rule.To, recipient, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.IsNullOrEmpty(rule.ToContains) &&
                    (string.IsNullOrEmpty(recipient) ||
                     !recipient.Contains(rule.ToContains, StringComparison.OrdinalIgnoreCase)))
                    continue;

                if (!string.IsNullOrEmpty(rule.ContentContains) &&
                    (string.IsNullOrEmpty(content) ||
                     !content.Contains(rule.ContentContains, StringComparison.OrdinalIgnoreCase)))
                    continue;

                if (!string.IsNullOrEmpty(rule.TemplateCode) &&
                    !string.Equals(rule.TemplateCode, templateCode, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (rule.Times > 0)
                {
                    if (_counters[i] >= rule.Times)
                        continue;

                    _counters[i]++;
                }

                return new FaultMatch(rule);
            }
        }

        return null;
    }

    public void Reset()
    {
        lock (_gate)
        {
            Array.Clear(_counters, 0, _counters.Length);
        }
    }
}

public sealed record FaultMatch(FaultRule Rule);
