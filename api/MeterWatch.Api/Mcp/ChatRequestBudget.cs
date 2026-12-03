namespace MeterWatch.Api.Mcp;

/// <summary>
/// Per-process daily request budget for the private chat loop. This is intentionally
/// single-instance; see ADR 0003 for the shared-deployment limitation.
/// </summary>
public sealed class ChatRequestBudget(IConfiguration configuration)
{
    private readonly int _limit = configuration.GetValue("LlmChat:DailyRequestBudget", 50);
    private readonly object _lock = new();
    private DateOnly _day = DateOnly.FromDateTime(DateTime.UtcNow);
    private int _used;

    public void Reserve()
    {
        lock (_lock)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            if (today != _day)
            {
                _day = today;
                _used = 0;
            }

            if (_used >= _limit)
            {
                throw new LlmUnavailableException("The daily chat budget has been reached.");
            }

            _used++;
        }
    }
}
