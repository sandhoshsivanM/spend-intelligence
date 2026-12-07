using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using SpendIntel.Core;

namespace SpendIntel.Tests;

/// <summary>
/// The build fails if the model gets worse. Floors sit a few points under the measured
/// scores (see README) so ordinary run-to-run noise passes and a real regression does not.
/// </summary>
[Collection(ModelCollection.Name)]
public class ModelQualityGate(TrainedModelFixture fixture)
{
    private readonly TrainingReport _report = fixture.Report;

    [Fact]
    public void Merchants_seen_in_training_are_categorised_almost_perfectly() =>
        Assert.True(_report.SeenMerchants.Model.MacroF1 >= 0.97, $"macro-F1 was {_report.SeenMerchants.Model.MacroF1}");

    [Fact]
    public void Model_beats_the_keyword_rules_on_both_test_sets()
    {
        Assert.True(_report.SeenMerchants.Model.MacroF1 > _report.SeenMerchants.KeywordRules.MacroF1);
        Assert.True(_report.UnseenMerchants.Model.MacroF1 > _report.UnseenMerchants.KeywordRules.MacroF1,
            $"model {_report.UnseenMerchants.Model.MacroF1} vs rules {_report.UnseenMerchants.KeywordRules.MacroF1}");
    }

    [Fact]
    public void Unseen_merchants_stay_above_the_floor() =>
        Assert.True(_report.UnseenMerchants.Model.MacroF1 >= 0.55, $"macro-F1 was {_report.UnseenMerchants.Model.MacroF1}");

    [Fact]
    public void When_the_model_does_answer_for_an_unseen_merchant_it_is_usually_right() =>
        Assert.True(_report.UnseenMerchants.AtThreshold.AccuracyWhenAnswered >= 0.85,
            $"accuracy when answered was {_report.UnseenMerchants.AtThreshold.AccuracyWhenAnswered}");

    [Fact]
    public void Trainer_was_chosen_on_validation_data_and_recorded()
    {
        Assert.Contains(_report.Trainer, _report.ValidationMacroF1ByTrainer.Keys);
        Assert.Equal(_report.ValidationMacroF1ByTrainer.Values.Max(), _report.ValidationMacroF1ByTrainer[_report.Trainer]);
    }
}

[Collection(ModelCollection.Name)]
public class ApiTests(TrainedModelFixture fixture)
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static StringContent Csv(string text) => new(text, Encoding.UTF8, "text/csv");

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Web));

    [Fact]
    public async Task Health_and_model_info_report_the_loaded_model()
    {
        using var factory = new ApiFactory(fixture.Directory);
        var client = factory.CreateClient();

        var health = await Json(await client.GetAsync("/health"));
        Assert.Equal("ok", health.GetProperty("status").GetString());
        Assert.Equal(fixture.Report.ModelVersion, health.GetProperty("modelVersion").GetString());

        var info = await Json(await client.GetAsync("/api/model-info"));
        Assert.Equal(fixture.Report.Trainer, info.GetProperty("trainer").GetString());
        Assert.Equal(fixture.Report.SeenMerchants.Model.MacroF1, info.GetProperty("seenMerchants").GetProperty("model").GetProperty("macroF1").GetDouble());
    }

    [Fact]
    public async Task Categorise_labels_known_merchants_and_admits_when_it_does_not_know()
    {
        using var factory = new ApiFactory(fixture.Directory);
        var response = await factory.CreateClient().PostAsJsonAsync("/api/categorise", new
        {
            transactions = new object[]
            {
                new { narration = "UPI/402918374651/SWIGGY/swiggy@ybl/HDFC BANK", amount = 349 },
                new { narration = "NEFT CR-HDFC0001234-ZOHO CORPORATION-SALARY NOV", amount = 85000, type = "credit" },
                new { narration = "ACH D- BAJAJ FINANCE EMI-9876543210", amount = 6450, type = "Debit" },
                new { narration = "QWXZ 918273", amount = 10 },
            },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = (await Json(response)).GetProperty("transactions").EnumerateArray().ToList();
        Assert.Equal(["Food", "Salary", "EMI"], rows.Take(3).Select(r => r.GetProperty("category").GetString()));
        Assert.Equal("credit", rows[1].GetProperty("type").GetString());
        Assert.All(rows.Take(3), r => Assert.True(r.GetProperty("confidence").GetDouble() >= 0.5));
        Assert.Equal(CategoryModel.Uncategorised, rows[3].GetProperty("category").GetString());
    }

    [Fact]
    public async Task The_size_of_a_spend_does_not_change_its_category()
    {
        // Regression: with the amount as a feature, a 9,800 restaurant bill fell below the
        // confidence threshold and was never checked for being unusual.
        using var factory = new ApiFactory(fixture.Directory);
        var response = await factory.CreateClient().PostAsJsonAsync("/api/categorise", new
        {
            transactions = new[] { 250, 9_800, 250_000 }.Select(amount => new { narration = "POS 594731XXXXXX0377 BARBEQUE NATION PUNE", amount }),
        });

        var rows = (await Json(response)).GetProperty("transactions").EnumerateArray().ToList();
        Assert.All(rows, r => Assert.Equal("Food", r.GetProperty("category").GetString()));
        Assert.Single(rows.Select(r => r.GetProperty("confidence").GetDouble()).Distinct());
    }

    [Theory]
    [InlineData("{}", "transactions")]
    [InlineData("{\"transactions\":[]}", "transactions")]
    [InlineData("{\"transactions\":[{\"narration\":\"\",\"amount\":10}]}", "transactions[0].narration")]
    [InlineData("{\"transactions\":[{\"narration\":\"x\",\"amount\":-1}]}", "transactions[0].amount")]
    [InlineData("{\"transactions\":[{\"narration\":\"x\",\"amount\":1},{\"narration\":\"y\",\"amount\":0}]}", "transactions[1].amount")]
    public async Task Categorise_rejects_invalid_requests_with_field_level_errors(string body, string field)
    {
        using var factory = new ApiFactory(fixture.Directory);
        var response = await factory.CreateClient().PostAsync("/api/categorise", new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True((await Json(response)).GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task Malformed_json_is_a_400_not_a_500()
    {
        using var factory = new ApiFactory(fixture.Directory);
        var response = await factory.CreateClient().PostAsync("/api/categorise", new StringContent("{ not json", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Categorise_enforces_the_row_limit()
    {
        using var factory = new ApiFactory(fixture.Directory, maxRows: 2);
        var response = await factory.CreateClient().PostAsJsonAsync("/api/categorise", new
        {
            transactions = Enumerable.Repeat(new { narration = "UPI/1/OLA", amount = 90 }, 3),
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Sample_statement_analyses_end_to_end()
    {
        using var factory = new ApiFactory(fixture.Directory);
        var client = factory.CreateClient();

        var sample = await client.GetAsync("/api/sample");
        Assert.Equal("text/csv", sample.Content.Headers.ContentType?.MediaType);
        var csv = await sample.Content.ReadAsStringAsync();

        var response = await client.PostAsync("/api/analyse", Csv(csv));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);

        var summary = body.GetProperty("summary");
        Assert.Equal(CsvStatement.Parse(csv, 10_000).Count, summary.GetProperty("count").GetInt32());
        Assert.Equal(6 * 85000m, summary.GetProperty("totalIncome").GetDecimal());
        Assert.True(summary.GetProperty("totalSpend").GetDecimal() > 0);
        Assert.Equal(180, body.GetProperty("daily").GetArrayLength());

        // The shipped model is refit on every merchant, so the sample should be almost fully categorised.
        var rows = body.GetProperty("transactions").EnumerateArray().ToList();
        var uncategorised = rows.Count(r => r.GetProperty("category").GetString() == CategoryModel.Uncategorised);
        Assert.True(uncategorised <= rows.Count * 0.05, $"{uncategorised} of {rows.Count} rows were uncategorised");

        var anomalies = body.GetProperty("anomalies").EnumerateArray().Select(a => a.GetProperty("amount").GetDecimal()).ToList();
        Assert.Contains(48500m, anomalies);
        Assert.Contains(9800m, anomalies);
        Assert.Contains(14200m, anomalies);

        if (X64FactAttribute.Supported)
        {
            Assert.Equal(JsonValueKind.Null, body.GetProperty("forecastNote").ValueKind);
            Assert.Equal(30, body.GetProperty("forecast").GetProperty("days").GetArrayLength());
        }
        else
        {
            // Off x64 the rest of the analysis must still come back, with the reason the forecast is missing.
            Assert.Equal(JsonValueKind.Null, body.GetProperty("forecast").ValueKind);
            Assert.Contains("x64", body.GetProperty("forecastNote").GetString());
        }
    }

    [Fact]
    public async Task A_short_statement_is_analysed_without_a_forecast()
    {
        using var factory = new ApiFactory(fixture.Directory);
        var response = await factory.CreateClient().PostAsync("/api/analyse",
            Csv("date,narration,amount\n2026-11-01,UPI/1/SWIGGY,250\n2026-11-02,UPI/2/UBER INDIA,180\n"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("forecast").ValueKind);
        Assert.Contains("at least 60 days", body.GetProperty("forecastNote").GetString());
        Assert.Equal(0, body.GetProperty("anomalies").GetArrayLength());
    }

    [Fact]
    public async Task A_bad_csv_is_a_400_that_names_the_line()
    {
        using var factory = new ApiFactory(fixture.Directory);
        var response = await factory.CreateClient().PostAsync("/api/analyse", Csv("date,narration,amount\n2026-11-01,ok,10\nyesterday,bad,10\n"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Line 3", (await Json(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task An_oversized_upload_is_refused_with_413()
    {
        using var factory = new ApiFactory(fixture.Directory, maxBodyBytes: 2_000);
        var csv = "date,narration,amount\n" + string.Concat(Enumerable.Repeat("2026-11-01,UPI/1/SWIGGY,250\n", 200));
        var response = await factory.CreateClient().PostAsync("/api/analyse", Csv(csv));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task Analyse_accepts_csv_only()
    {
        using var factory = new ApiFactory(fixture.Directory);
        var response = await factory.CreateClient().PostAsync("/api/analyse", new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task Anomalies_endpoint_respects_supplied_categories()
    {
        using var factory = new ApiFactory(fixture.Directory);
        var day = new DateOnly(2026, 9, 1);
        var transactions = Enumerable.Range(0, 40).Select(i => new
        {
            date = day.AddDays(i).ToString("yyyy-MM-dd"),
            narration = "corner shop",
            amount = i == 35 ? 25_000 : 200 + i % 7 * 15,
            category = "Groceries",
        });

        var response = await factory.CreateClient().PostAsJsonAsync("/api/anomalies", new { transactions });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var anomaly = Assert.Single((await Json(response)).GetProperty("anomalies").EnumerateArray());
        Assert.Equal(25_000m, anomaly.GetProperty("amount").GetDecimal());
        Assert.Equal("Groceries", anomaly.GetProperty("category").GetString());
    }

    [Fact]
    public async Task Forecast_endpoint_needs_dates_and_enough_history()
    {
        using var factory = new ApiFactory(fixture.Directory);
        var client = factory.CreateClient();

        var noDate = await client.PostAsJsonAsync("/api/forecast", new { transactions = new[] { new { amount = 10 } } });
        Assert.Equal(HttpStatusCode.BadRequest, noDate.StatusCode);

        var badHorizon = await client.PostAsJsonAsync("/api/forecast", new { horizonDays = 90, transactions = new[] { new { date = "2026-01-01", amount = 10 } } });
        Assert.Equal(HttpStatusCode.BadRequest, badHorizon.StatusCode);

        var tooShort = await client.PostAsJsonAsync("/api/forecast", new { transactions = new[] { new { date = "2026-01-01", amount = 10 } } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooShort.StatusCode);
        Assert.Contains("at least 60 days", (await Json(tooShort)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Rate_limit_returns_429_with_retry_after()
    {
        using var factory = new ApiFactory(fixture.Directory, requestsPerMinute: 3);
        var client = factory.CreateClient();

        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/model-info")).StatusCode);

        var limited = await client.GetAsync("/api/model-info");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("60", limited.Headers.GetValues("Retry-After").Single());

        // The health probe is outside the limiter, or the platform would mark a busy app as down.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task Responses_carry_the_security_headers()
    {
        using var factory = new ApiFactory(fixture.Directory);
        var response = await factory.CreateClient().GetAsync("/health");

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("default-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task Server_errors_do_not_leak_details()
    {
        using var factory = new ApiFactory(fixture.Directory);
        var response = await factory.CreateClient().GetAsync("/api/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("Exception", await response.Content.ReadAsStringAsync());
    }
}
