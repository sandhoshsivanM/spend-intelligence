using SpendIntel.Core;

namespace SpendIntel.Tests;

public class NarrationCleanerTests
{
    [Theory]
    [InlineData("UPI/402918374651/SWIGGY/swiggy1234@ybl/HDFC BANK", "upi swiggy swiggy ybl hdfc bank")]
    [InlineData("POS 416021XXXXXX1234 Apollo Pharmacy CHENNAI", "pos xxxxxx apollo pharmacy chennai")]
    [InlineData("  123456 / 789  ", "")]
    [InlineData(null, "")]
    public void Keeps_letters_only_lower_cased(string? raw, string expected) =>
        Assert.Equal(expected, NarrationCleaner.Clean(raw));

    [Fact]
    public void Features_are_built_the_same_way_for_training_and_serving()
    {
        var input = ModelInput.From("UPI/1/ZOMATO", Direction.Credit, "Food");
        Assert.Equal("upi zomato", input.Text);
        Assert.Equal(1f, input.IsCredit);
        Assert.Equal("Food", input.Label);
    }
}

public class BaselineRulesTests
{
    [Theory]
    [InlineData("UPI/123/SWIGGY/sw@ybl", Direction.Debit, "Food")]
    [InlineData("ACH D- HDFC MUTUAL FUND-123", Direction.Debit, "Investment")]
    [InlineData("NEFT CR-HDFC0001-ZOHO CORPORATION-SALARY NOV", Direction.Credit, "Salary")]
    [InlineData("UPI/123/SRI KRISHNA SWEETS/sks@ybl", Direction.Debit, "")]
    public void Matches_the_khazana_rules(string narration, Direction direction, string expected) =>
        Assert.Equal(expected, BaselineRules.Guess(narration, direction));

    [Fact]
    public void An_outgoing_payment_is_never_salary() =>
        Assert.NotEqual("Salary", BaselineRules.Guess("UPI/1/SALARY ADVANCE TO DRIVER", Direction.Debit));
}

public class CsvStatementTests
{
    [Fact]
    public void Reads_quoted_fields_mixed_date_formats_and_optional_type()
    {
        var rows = CsvStatement.Parse(
            "﻿Date,Description,Amount,Type\r\n" +
            "2026-11-03,\"POS 1234 \"\"A2B\"\", CHENNAI\",\"1,250.50\",DR\r\n" +
            "\r\n" +
            "05/11/2026,NEFT CR-ZOHO,85000,credit\r\n" +
            "06-11-2026,UPI/1/UBER,220,\r\n", maxRows: 10);

        Assert.Equal(3, rows.Count);
        Assert.Equal(new Transaction(new DateOnly(2026, 11, 3), "POS 1234 \"A2B\", CHENNAI", 1250.50m, Direction.Debit), rows[0]);
        Assert.Equal(Direction.Credit, rows[1].Direction);
        Assert.Equal(new DateOnly(2026, 11, 6), rows[2].Date);
        Assert.Equal(Direction.Debit, rows[2].Direction);
    }

    [Fact]
    public void Type_column_is_optional()
    {
        var rows = CsvStatement.Parse("date,narration,amount\n2026-01-01,UPI/1/OLA,90\n", maxRows: 10);
        Assert.Equal(Direction.Debit, Assert.Single(rows).Direction);
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("   \n \n", "empty")]
    [InlineData("when,what,howmuch\n2026-01-01,x,1\n", "header row")]
    [InlineData("date,narration,amount\n", "no transactions")]
    [InlineData("date,narration,amount\n2026-01-01,ok,10\n31/02/2026,bad,10\n", "Line 3: '31/02/2026' is not a date")]
    [InlineData("date,narration,amount\n2026-01-01,x,abc\n", "Line 2: 'abc' is not an amount")]
    [InlineData("date,narration,amount\n2026-01-01,x,-50\n", "Line 2")]
    [InlineData("date,narration,amount\n2026-01-01,x,0\n", "greater than 0")]
    [InlineData("date,narration,amount\n2026-01-01,,10\n", "narration is empty")]
    [InlineData("date,narration,amount,type\n2026-01-01,x,10,refund\n", "not a type")]
    [InlineData("date,narration,amount\n2026-01-01,\"never closed,10\n", "never closed")]
    [InlineData("date,narration,amount\n1850-01-01,x,10\n", "between the years")]
    public void Rejects_bad_input_with_a_message_a_person_can_act_on(string csv, string expectedFragment)
    {
        var ex = Assert.Throws<CsvFormatException>(() => CsvStatement.Parse(csv, maxRows: 10));
        Assert.Contains(expectedFragment, ex.Message);
    }

    [Fact]
    public void Enforces_the_row_limit()
    {
        var csv = "date,narration,amount\n" + string.Concat(Enumerable.Repeat("2026-01-01,x,1\n", 11));
        var ex = Assert.Throws<CsvFormatException>(() => CsvStatement.Parse(csv, maxRows: 10));
        Assert.Contains("limit is 10", ex.Message);
    }

    [Fact]
    public void Rejects_an_overlong_narration()
    {
        var csv = $"date,narration,amount\n2026-01-01,{new string('x', CsvStatement.MaxNarrationLength + 1)},1\n";
        Assert.Throws<CsvFormatException>(() => CsvStatement.Parse(csv, maxRows: 10));
    }

    [Fact]
    public void Write_then_parse_round_trips()
    {
        var statement = SampleStatementGenerator.Generate(new DateOnly(2026, 11, 30)).Transactions;
        var parsed = CsvStatement.Parse(CsvStatement.Write(statement), maxRows: 10_000);
        Assert.Equal(statement, parsed);
    }
}

public class ClassificationMetricsTests
{
    [Fact]
    public void Computes_accuracy_and_macro_f1_by_hand_checked_numbers()
    {
        // A: 2 actual, 1 found, 1 wrongly claimed -> precision 1/2, recall 1/2, f1 0.5
        // B: 2 actual, 1 found, 0 wrongly claimed -> precision 1,   recall 1/2, f1 0.6667
        (string, string)[] pairs = [("A", "A"), ("A", ""), ("B", "B"), ("B", "A")];
        var result = ClassificationMetrics.Evaluate(pairs, ["A", "B", "C"]);

        Assert.Equal(0.5, result.Accuracy);
        Assert.Equal(0.5, result.PerClass[0].F1);
        Assert.Equal(0.6667, result.PerClass[1].F1);
        Assert.Equal(0, result.PerClass[2].Support);
        Assert.Equal((0.5 + 0.6667) / 2, result.MacroF1, 4); // "C" never occurs, so it is left out
    }

    [Fact]
    public void Empty_input_scores_zero_instead_of_dividing_by_zero()
    {
        var result = ClassificationMetrics.Evaluate([], ["A"]);
        Assert.Equal(0, result.Accuracy);
        Assert.Equal(0, result.MacroF1);
    }
}

public class SyntheticDataTests
{
    [Fact]
    public void Unseen_test_merchants_never_appear_in_training_or_validation()
    {
        var data = SyntheticData.Build(seed: 42);
        var trained = data.Train.Concat(data.Validation).Select(r => r.Merchant).ToHashSet();

        Assert.DoesNotContain(data.TestUnseenMerchants, r => trained.Contains(r.Merchant));
        Assert.DoesNotContain(data.Validation, r => data.Train.Any(t => t.Merchant == r.Merchant));
        Assert.All(data.TestSeenMerchants, r => Assert.Contains(r.Merchant, trained));
    }

    [Fact]
    public void Every_split_covers_every_category()
    {
        var data = SyntheticData.Build(seed: 42);
        foreach (var split in new[] { data.Train, data.Validation, data.TestSeenMerchants, data.TestUnseenMerchants })
            Assert.Equal(SyntheticData.Categories.Order(), split.Select(r => r.Category).Distinct().Order());
    }

    [Fact]
    public void The_same_seed_gives_the_same_data()
    {
        Assert.Equal(SyntheticData.Build(7, 5).Train, SyntheticData.Build(7, 5).Train);
        Assert.NotEqual(SyntheticData.Build(7, 5).Train, SyntheticData.Build(8, 5).Train);
    }

    [Fact]
    public void Salary_is_the_only_credit_and_amounts_are_positive()
    {
        var rows = SyntheticData.Build(seed: 1, rowsPerMerchant: 5).Train;
        Assert.All(rows, r => Assert.True(r.Amount > 0));
        Assert.All(rows, r => Assert.Equal(r.Category == "Salary", r.Direction == Direction.Credit));
    }
}

public class AnomalyDetectorTests
{
    private static readonly SampleStatement Statement = SampleStatementGenerator.Generate(new DateOnly(2026, 11, 30));

    private static IEnumerable<(Transaction, string)> WithTrueCategories() =>
        Statement.Transactions.Select((t, i) => (t, Statement.TrueCategories[i]));

    [Fact]
    public void Finds_every_planted_oversized_spend()
    {
        var found = AnomalyDetector.Detect(WithTrueCategories());

        foreach (var planted in Statement.PlantedAnomalies)
            Assert.Contains(found, a => a.Date == planted.Date && a.Amount == planted.Amount);
    }

    [Fact]
    public void Does_not_bury_them_in_false_alarms()
    {
        var found = AnomalyDetector.Detect(WithTrueCategories());
        Assert.InRange(found.Count, Statement.PlantedAnomalies.Count, Statement.PlantedAnomalies.Count + 3);
        Assert.All(found, a => Assert.True(a.Amount >= a.TypicalAmount * 3));
    }

    [Fact]
    public void Says_nothing_about_a_category_with_too_little_history()
    {
        var day = new DateOnly(2026, 1, 1);
        var few = Enumerable.Range(0, AnomalyDetector.MinTransactionsPerCategory - 1)
            .Select(i => (new Transaction(day.AddDays(i), "x", i == 5 ? 90_000m : 200m, Direction.Debit), "Food"));
        Assert.Empty(AnomalyDetector.Detect(few));
    }

    [Fact]
    public void Ignores_credits_and_uncategorised_rows()
    {
        var day = new DateOnly(2026, 1, 1);
        var rows = Enumerable.Range(0, 40).SelectMany(i => new[]
        {
            (new Transaction(day.AddDays(i), "salary", i == 30 ? 900_000m : 1_000m, Direction.Credit), "Salary"),
            (new Transaction(day.AddDays(i), "?", i == 30 ? 900_000m : 1_000m, Direction.Debit), CategoryModel.Uncategorised),
        });
        Assert.Empty(AnomalyDetector.Detect(rows));
    }
}

public class SpendForecasterTests
{
    private static readonly IReadOnlyList<DailyPoint> Daily =
        SpendForecaster.ToDailySeries(SampleStatementGenerator.Generate(new DateOnly(2026, 11, 30)).Transactions);

    [Fact]
    public void Daily_series_has_no_gaps_and_counts_debits_only()
    {
        var day = new DateOnly(2026, 3, 1);
        var series = SpendForecaster.ToDailySeries(
        [
            new Transaction(day, "a", 100m, Direction.Debit),
            new Transaction(day, "b", 50m, Direction.Debit),
            new Transaction(day.AddDays(1), "salary", 9999m, Direction.Credit),
            new Transaction(day.AddDays(3), "c", 70m, Direction.Debit),
        ]);

        Assert.Equal([150m, 0m, 0m, 70m], series.Select(p => p.Amount));
        Assert.Equal(day.AddDays(3), series[^1].Date);
        Assert.Empty(SpendForecaster.ToDailySeries([]));
    }

    [Fact]
    public void Refuses_to_forecast_from_too_little_history()
    {
        var ex = Assert.Throws<ArgumentException>(() => SpendForecaster.Forecast([.. Daily.Take(SpendForecaster.MinHistoryDays - 1)]));
        Assert.Contains("at least 60 days", ex.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    public void Refuses_a_horizon_outside_one_to_31_days(int horizon) =>
        Assert.Throws<ArgumentException>(() => SpendForecaster.Forecast(Daily, horizon));

    [X64Fact]
    public void Forecast_is_ordered_non_negative_and_in_a_believable_range()
    {
        var forecast = SpendForecaster.Forecast(Daily, horizon: 30);

        Assert.Equal(30, forecast.Days.Count);
        Assert.Equal(new DateOnly(2026, 12, 1), forecast.Days[0].Date);
        Assert.All(forecast.Days, d => Assert.True(0 <= d.Lower && d.Lower <= d.Expected && d.Expected <= d.Upper));
        Assert.Equal(forecast.Days.Sum(d => d.Expected), forecast.Total);

        // The last 30 real days are the yardstick: the forecast should be the same order of magnitude.
        var lastMonth = Daily.TakeLast(30).Sum(d => d.Amount);
        Assert.InRange(forecast.Total, lastMonth * 0.4m, lastMonth * 2.0m);
        Assert.True(forecast.Lower <= forecast.Total && forecast.Total <= forecast.Upper);
    }

    [X64Fact]
    public void Short_history_uses_the_weekly_window()
    {
        var forecast = SpendForecaster.Forecast([.. Daily.TakeLast(70)], horizon: 7);
        Assert.Equal(7, forecast.Days.Count);
        Assert.Equal(70, forecast.HistoryDays);
    }
}
