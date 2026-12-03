namespace MeterWatch.Api.Domain;

/// <summary>Per-day chat request counter. A shared row keeps the budget across restarts and replicas.</summary>
public sealed class ChatBudgetDay
{
    public DateOnly Day { get; set; }

    public int Used { get; set; }
}
