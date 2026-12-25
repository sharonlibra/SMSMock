namespace SMSMock.Core;

/// <summary>Process-local sequence generators; /__admin/reset restarts the numbering.</summary>
public sealed class IdGenerator
{
    private long _requestId;
    private long _submailSendId;
    private long _aliyunBizId;

    public string NextRequestId() => $"req-{Interlocked.Increment(ref _requestId):D4}";

    /// <summary>32-char lowercase hex, similar in shape to a real Submail send_id.</summary>
    public string NextSubmailSendId()
    {
        var n = Interlocked.Increment(ref _submailSendId);
        return $"{n:x16}{n:x16}";
    }

    /// <summary>Real Aliyun BizId looks like "900619746936498440^0".</summary>
    public string NextAliyunBizId()
    {
        var n = Interlocked.Increment(ref _aliyunBizId);
        return $"{900_000_000_000_000_000L + n}^0";
    }

    public void Reset()
    {
        Interlocked.Exchange(ref _requestId, 0);
        Interlocked.Exchange(ref _submailSendId, 0);
        Interlocked.Exchange(ref _aliyunBizId, 0);
    }
}
