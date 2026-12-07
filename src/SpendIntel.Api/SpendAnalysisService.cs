using Microsoft.Extensions.ML;
using SpendIntel.Core;

namespace SpendIntel.Api;

/// <summary>
/// The three ML features behind one seam. Nothing here stores or logs a transaction:
/// everything lives for the length of one request.
/// </summary>
public sealed class SpendAnalysisService(PredictionEnginePool<ModelInput, ModelOutput> pool, ApiLimits limits, ModelInfo modelInfo)
{
    public IReadOnlyList<CategorisedTransaction> Categorise(IReadOnlyList<TransactionDto> rows)
    {
        var result = new List<CategorisedTransaction>(rows.Count);
        foreach (var row in rows)
        {
            var direction = row.Type ?? Direction.Debit;
            // PredictionEngine is not thread-safe; the pool hands each request its own engine.
            var output = pool.Predict(ModelInput.From(row.Narration!, direction));
            var (category, confidence) = CategoryModel.Decide(output, limits.ConfidenceThreshold);
            result.Add(new CategorisedTransaction(row.Date, row.Narration!, row.Amount, direction, category, MathF.Round(confidence, 4)));
        }
        return result;
    }

    public IReadOnlyList<SpendAnomaly> Anomalies(IReadOnlyList<CategorisedTransaction> rows) =>
        AnomalyDetector.Detect(rows.Select(r => (ToTransaction(r), r.Category)));

    /// <summary>A forecast, or the reason there is none. Too little history is an answer, not an error.</summary>
    public ForecastResult Forecast(IReadOnlyList<DailyPoint> daily, int horizon)
    {
        try
        {
            return new ForecastResult(SpendForecaster.Forecast(daily, horizon), null);
        }
        catch (ArgumentException ex)
        {
            return new ForecastResult(null, ex.Message.Split(" (Parameter")[0]);
        }
        catch (Exception ex) when (IsMissingNativeLibrary(ex))
        {
            // ML.NET's SSA forecaster needs Intel MKL plus Intel OpenMP. The package provides both on
            // Windows x64 (the production host); Linux x64 needs libiomp5 installed; ARM has neither.
            return new ForecastResult(null, "Forecasting is unavailable on this machine: ML.NET's forecaster needs Windows x64, or Linux x64 with libiomp5 installed.");
        }
    }

    public AnalyseResponse Analyse(IReadOnlyList<Transaction> statement, int horizon)
    {
        var categorised = Categorise([.. statement.Select(t => new TransactionDto(t.Date, t.Narration, t.Amount, t.Direction, null))]);
        var daily = SpendForecaster.ToDailySeries(statement);
        var forecast = Forecast(daily, horizon);

        var debits = categorised.Where(t => t.Type == Direction.Debit).ToList();
        var byCategory = debits.GroupBy(t => t.Category)
            .Select(g => new CategoryTotal(g.Key, g.Sum(t => t.Amount), g.Count()))
            .OrderByDescending(c => c.Total).ToList();
        var summary = new StatementSummary(
            statement.Min(t => t.Date), statement.Max(t => t.Date), statement.Count,
            debits.Sum(t => t.Amount),
            categorised.Where(t => t.Type == Direction.Credit).Sum(t => t.Amount),
            byCategory);

        return new AnalyseResponse(modelInfo.Version, summary, categorised, Anomalies(categorised), daily, forecast.Forecast, forecast.Note);
    }

    private static Transaction ToTransaction(CategorisedTransaction row) =>
        new(row.Date ?? default, row.Narration, row.Amount, row.Type);

    private static bool IsMissingNativeLibrary(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
            if (ex is DllNotFoundException) return true;
        return false;
    }
}

/// <summary>What <c>metrics.json</c> said when the model was trained; served as-is so the numbers cannot drift from the model.</summary>
public sealed record ModelInfo(string Version, System.Text.Json.JsonElement Report);
