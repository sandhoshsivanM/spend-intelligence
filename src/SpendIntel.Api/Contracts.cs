using SpendIntel.Core;

namespace SpendIntel.Api;

/// <summary>Bound from the "Limits" configuration section. Every limit exists to keep a free, public demo from being abused.</summary>
public sealed class ApiLimits
{
    public int MaxRows { get; set; } = 5000;
    public int MaxBodyBytes { get; set; } = 1_000_000;
    public int RequestsPerMinute { get; set; } = 30;
    public float ConfidenceThreshold { get; set; } = ModelTrainer.DefaultThreshold;
}

public sealed record TransactionDto(DateOnly? Date, string? Narration, decimal Amount, Direction? Type, string? Category);

public sealed record TransactionsRequest(List<TransactionDto>? Transactions, int? HorizonDays);

public sealed record CategorisedTransaction(DateOnly? Date, string Narration, decimal Amount, Direction Type, string Category, float Confidence);

public sealed record CategoryTotal(string Category, decimal Total, int Count);

public sealed record StatementSummary(DateOnly From, DateOnly To, int Count, decimal TotalSpend, decimal TotalIncome, IReadOnlyList<CategoryTotal> ByCategory);

public sealed record ForecastResult(SpendForecast? Forecast, string? Note);

public sealed record AnalyseResponse(
    string ModelVersion,
    StatementSummary Summary,
    IReadOnlyList<CategorisedTransaction> Transactions,
    IReadOnlyList<SpendAnomaly> Anomalies,
    IReadOnlyList<DailyPoint> Daily,
    SpendForecast? Forecast,
    string? ForecastNote);
