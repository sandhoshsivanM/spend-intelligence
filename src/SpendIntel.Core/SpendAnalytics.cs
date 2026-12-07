using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Transforms.TimeSeries;

namespace SpendIntel.Core;

public sealed record SpendAnomaly(DateOnly Date, string Narration, decimal Amount, string Category, decimal TypicalAmount, double PValue);

/// <summary>
/// Flags spends that are unusually large for their own category, using ML.NET's IID spike
/// detector over each category's amounts in date order.
/// </summary>
public static class AnomalyDetector
{
    /// <summary>A category needs this many spends before "unusual" means anything.</summary>
    public const int MinTransactionsPerCategory = 12;

    public static IReadOnlyList<SpendAnomaly> Detect(
        IEnumerable<(Transaction Transaction, string Category)> categorised,
        double confidence = 99.5,
        decimal minMultipleOfTypical = 3m)
    {
        var ml = new MLContext(seed: 0);
        var anomalies = new List<SpendAnomaly>();

        var groups = categorised
            .Where(x => x.Transaction.Direction == Direction.Debit && x.Category != CategoryModel.Uncategorised)
            .GroupBy(x => x.Category);

        foreach (var group in groups)
        {
            var items = group.OrderBy(x => x.Transaction.Date).ToList();
            if (items.Count < MinTransactionsPerCategory) continue;

            var typical = Median([.. items.Select(x => x.Transaction.Amount)]);
            // Amounts are heavily right-skewed; on a log scale an ordinary "large-ish" spend stops looking like a spike.
            var series = items.Select(x => new SeriesPoint { Value = (float)Math.Log10(1 + (double)x.Transaction.Amount) });
            var view = ml.Data.LoadFromEnumerable(series);
            var history = Math.Clamp(items.Count / 2, 8, 60);
            var transformed = ml.Transforms
                .DetectIidSpike(nameof(SpikeOutput.Prediction), nameof(SeriesPoint.Value), confidence, history, AnomalySide.Positive)
                .Fit(view).Transform(view);

            var outputs = ml.Data.CreateEnumerable<SpikeOutput>(transformed, reuseRowObject: false).ToList();
            for (var i = 0; i < outputs.Count; i++)
            {
                var (txn, category) = items[i];
                var isAlert = outputs[i].Prediction[0] == 1;
                // The statistical test alone would flag a 600 spend in a run of 300s; the multiple keeps alerts worth reading.
                if (isAlert && txn.Amount >= typical * minMultipleOfTypical)
                    anomalies.Add(new SpendAnomaly(txn.Date, txn.Narration, txn.Amount, category, typical, Math.Round(outputs[i].Prediction[2], 6)));
            }
        }

        return [.. anomalies.OrderByDescending(a => a.Amount)];
    }

    private static decimal Median(decimal[] values)
    {
        Array.Sort(values);
        var mid = values.Length / 2;
        return values.Length % 2 == 1 ? values[mid] : Math.Round((values[mid - 1] + values[mid]) / 2, 2);
    }

    public sealed class SeriesPoint { public float Value { get; set; } }

    public sealed class SpikeOutput
    {
        // [alert (0/1), raw score, p-value]
        [VectorType(3)] public double[] Prediction { get; set; } = [];
    }
}

public sealed record DailyPoint(DateOnly Date, decimal Amount);

public sealed record ForecastDay(DateOnly Date, decimal Expected, decimal Lower, decimal Upper);

public sealed record SpendForecast(int HistoryDays, int HorizonDays, decimal Total, decimal Lower, decimal Upper, IReadOnlyList<ForecastDay> Days);

/// <summary>
/// Forecasts daily spend with Singular Spectrum Analysis, which splits the series into trend,
/// repeating patterns (weekly, monthly) and noise, then projects the first two forward.
/// </summary>
public static class SpendForecaster
{
    public const int MinHistoryDays = 60;
    public const int MaxHistoryDays = 365;
    public const int MaxHorizonDays = 31;

    /// <summary>Total debits per calendar day, with spend-free days filled in as zero so the series has no gaps.</summary>
    public static IReadOnlyList<DailyPoint> ToDailySeries(IEnumerable<Transaction> transactions)
    {
        var byDay = transactions.Where(t => t.Direction == Direction.Debit)
            .GroupBy(t => t.Date).ToDictionary(g => g.Key, g => g.Sum(t => t.Amount));
        if (byDay.Count == 0) return [];

        var first = byDay.Keys.Min();
        var last = byDay.Keys.Max();
        var series = new List<DailyPoint>(last.DayNumber - first.DayNumber + 1);
        for (var day = first; day <= last; day = day.AddDays(1))
            series.Add(new DailyPoint(day, byDay.GetValueOrDefault(day)));
        return series;
    }

    /// <exception cref="ArgumentException">Fewer than <see cref="MinHistoryDays"/> days of history, or a bad horizon.</exception>
    public static SpendForecast Forecast(IReadOnlyList<DailyPoint> daily, int horizon = 30)
    {
        if (horizon is < 1 or > MaxHorizonDays)
            throw new ArgumentException($"The horizon must be between 1 and {MaxHorizonDays} days.", nameof(horizon));
        if (daily.Count < MinHistoryDays)
            throw new ArgumentException($"A forecast needs at least {MinHistoryDays} days of history; this statement covers {daily.Count}.", nameof(daily));

        var history = daily.Count > MaxHistoryDays ? [.. daily.Skip(daily.Count - MaxHistoryDays)] : daily;
        var ml = new MLContext(seed: 0);
        var view = ml.Data.LoadFromEnumerable(history.Select(d => new SeriesPoint { Value = (float)d.Amount }));

        // A 31-day window lets the model see month-long patterns (rent, EMI); SSA needs more than
        // twice the window in history, so shorter statements fall back to a weekly window.
        var window = history.Count >= 100 ? 31 : 7;
        var model = ml.Forecasting.ForecastBySsa(
            outputColumnName: nameof(ForecastOutput.Forecast),
            inputColumnName: nameof(SeriesPoint.Value),
            windowSize: window,
            seriesLength: history.Count,
            trainSize: history.Count,
            horizon: horizon,
            confidenceLevel: 0.95f,
            confidenceLowerBoundColumn: nameof(ForecastOutput.Lower),
            confidenceUpperBoundColumn: nameof(ForecastOutput.Upper)).Fit(view);

        var output = model.CreateTimeSeriesEngine<SeriesPoint, ForecastOutput>(ml).Predict();

        var lastDay = history[^1].Date;
        var days = new List<ForecastDay>(horizon);
        for (var i = 0; i < horizon; i++)
        {
            // Spend cannot be negative, whatever the extrapolation says.
            var expected = Money(output.Forecast[i]);
            days.Add(new ForecastDay(lastDay.AddDays(i + 1), expected, Math.Min(expected, Money(output.Lower[i])), Math.Max(expected, Money(output.Upper[i]))));
        }

        // Summing daily bounds assumes every day lands on the same side at once, so the
        // month-level range is deliberately wide rather than falsely precise.
        return new SpendForecast(history.Count, horizon, days.Sum(d => d.Expected), days.Sum(d => d.Lower), days.Sum(d => d.Upper), days);
    }

    private static decimal Money(float value) =>
        float.IsFinite(value) ? Math.Round((decimal)Math.Clamp(value, 0f, 1e12f), 2) : 0m;

    public sealed class SeriesPoint { public float Value { get; set; } }

    public sealed class ForecastOutput
    {
        public float[] Forecast { get; set; } = [];
        public float[] Lower { get; set; } = [];
        public float[] Upper { get; set; } = [];
    }
}
