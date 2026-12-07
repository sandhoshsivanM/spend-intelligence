using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.ML;
using SpendIntel.Api;
using SpendIntel.Core;

// A published app has wwwroot and the model next to its binaries. Anchor the content root there
// so the app works whatever folder it is started from; under "dotnet run" the default (the
// project folder) is already right.
var publishedLayout = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot"));
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = publishedLayout ? AppContext.BaseDirectory : null,
});

var limits = builder.Configuration.GetSection("Limits").Get<ApiLimits>() ?? new ApiLimits();
// The content root is the project folder under "dotnet run" but the working directory once
// published, so fall back to the folder the binaries are in: that is where publish puts the model.
var modelDirectory = builder.Configuration["Model:Directory"] is { Length: > 0 } configured
    ? configured
    : new[] { builder.Environment.ContentRootPath, AppContext.BaseDirectory }
        .Select(root => Path.Combine(root, "model"))
        .FirstOrDefault(Directory.Exists) ?? Path.Combine(builder.Environment.ContentRootPath, "model");
var modelPath = Path.Combine(modelDirectory, CategoryModel.ModelFileName);
var metricsPath = Path.Combine(modelDirectory, CategoryModel.MetricsFileName);
if (!File.Exists(modelPath) || !File.Exists(metricsPath))
{
    // Fail at start-up, not on the first request: a service without its model is not "up".
    throw new InvalidOperationException(
        $"No trained model in '{modelDirectory}'. Run: dotnet run --project src/SpendIntel.Training");
}

using var metricsDocument = JsonDocument.Parse(File.ReadAllText(metricsPath));
var modelInfo = new ModelInfo(
    metricsDocument.RootElement.GetProperty("modelVersion").GetString() ?? "unknown",
    metricsDocument.RootElement.Clone());

builder.Services.AddSingleton(limits);
builder.Services.AddSingleton(modelInfo);
builder.Services.AddSingleton<SpendAnalysisService>();
builder.Services.AddPredictionEnginePool<ModelInput, ModelOutput>().FromFile(modelPath, watchForChanges: false);
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = limits.MaxBodyBytes);

// Azure App Service terminates TLS and forwards the caller's address; without this every
// visitor would share the proxy's IP and therefore one rate-limit bucket. Only the last
// hop is trusted (ForwardLimit = 1), which is the one the platform itself appends.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.Services.AddRateLimiter(o =>
{
    o.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.HttpContext.Response.Headers.RetryAfter = "60";
        await context.HttpContext.Response.WriteAsJsonAsync(
            new { title = "Too many requests", status = 429, detail = "Try again in a minute." }, ct);
    };
    o.AddPolicy("per-client", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limits.RequestsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));
});

var app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers.XFrameOptions = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers.ContentSecurityPolicy =
        "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();

app.MapGet("/health", () => Results.Ok(new { status = "ok", modelVersion = modelInfo.Version }));

var api = app.MapGroup("/api").RequireRateLimiting("per-client");

api.MapGet("/model-info", () => Results.Json(modelInfo.Report));

api.MapGet("/sample", () =>
{
    var statement = SampleStatementGenerator.Generate(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1));
    return Results.Text(CsvStatement.Write(statement.Transactions), "text/csv", Encoding.UTF8);
});

api.MapPost("/categorise", (TransactionsRequest request, SpendAnalysisService service) =>
    Validate(request, limits, needDate: false, needNarration: true) is { } problem
        ? problem
        : Results.Ok(new { modelVersion = modelInfo.Version, transactions = service.Categorise(request.Transactions!) }));

api.MapPost("/anomalies", (TransactionsRequest request, SpendAnalysisService service) =>
{
    if (Validate(request, limits, needDate: true, needNarration: true) is { } problem) return problem;

    // Rows that arrive with a category keep it; the rest are categorised by the model first.
    var categorised = service.Categorise(request.Transactions!)
        .Select((row, i) => string.IsNullOrWhiteSpace(request.Transactions![i].Category)
            ? row
            : row with { Category = request.Transactions![i].Category!.Trim(), Confidence = 1f })
        .ToList();
    return Results.Ok(new { anomalies = service.Anomalies(categorised) });
});

api.MapPost("/forecast", (TransactionsRequest request, SpendAnalysisService service) =>
{
    if (Validate(request, limits, needDate: true, needNarration: false) is { } problem) return problem;
    if (ValidateHorizon(request.HorizonDays) is { } horizonProblem) return horizonProblem;

    var daily = SpendForecaster.ToDailySeries(request.Transactions!
        .Select(t => new Transaction(t.Date!.Value, t.Narration ?? "", t.Amount, t.Type ?? Direction.Debit)));
    var result = service.Forecast(daily, request.HorizonDays ?? 30);
    return result.Forecast is null
        ? Results.Problem(result.Note, statusCode: StatusCodes.Status422UnprocessableEntity, title: "No forecast for this statement")
        : Results.Ok(result.Forecast);
});

api.MapPost("/analyse", async (HttpRequest http, SpendAnalysisService service, int? horizonDays, CancellationToken ct) =>
{
    if (ValidateHorizon(horizonDays) is { } horizonProblem) return horizonProblem;

    var mediaType = http.ContentType?.Split(';')[0].Trim();
    if (!string.Equals(mediaType, "text/csv", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(mediaType, "text/plain", StringComparison.OrdinalIgnoreCase))
    {
        return Results.Problem("Send the statement as text/csv.", statusCode: StatusCodes.Status415UnsupportedMediaType);
    }

    var csv = await ReadBodyAsync(http.Body, limits.MaxBodyBytes, ct);
    if (csv is null)
    {
        return Results.Problem($"The statement is larger than {limits.MaxBodyBytes / 1000} KB.",
            statusCode: StatusCodes.Status413PayloadTooLarge);
    }

    try
    {
        return Results.Ok(service.Analyse(CsvStatement.Parse(csv, limits.MaxRows), horizonDays ?? 30));
    }
    catch (CsvFormatException ex)
    {
        return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest, title: "The CSV could not be read");
    }
});

app.Run();

static IResult? ValidateHorizon(int? horizon) =>
    horizon is null or (>= 1 and <= SpendForecaster.MaxHorizonDays)
        ? null
        : Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["horizonDays"] = [$"Must be between 1 and {SpendForecaster.MaxHorizonDays}."],
        });

static IResult? Validate(TransactionsRequest? request, ApiLimits limits, bool needDate, bool needNarration)
{
    var errors = new Dictionary<string, string[]>();
    var rows = request?.Transactions;
    if (rows is null || rows.Count == 0)
        errors["transactions"] = ["At least one transaction is required."];
    else if (rows.Count > limits.MaxRows)
        errors["transactions"] = [$"At most {limits.MaxRows} transactions per request."];
    else
    {
        for (var i = 0; i < rows.Count && errors.Count < 20; i++)
        {
            var row = rows[i];
            var key = $"transactions[{i}]";
            if (row is null) { errors[key] = ["Must be an object."]; continue; }
            if (needNarration && string.IsNullOrWhiteSpace(row.Narration)) errors[$"{key}.narration"] = ["Required."];
            else if (row.Narration?.Length > CsvStatement.MaxNarrationLength)
                errors[$"{key}.narration"] = [$"At most {CsvStatement.MaxNarrationLength} characters."];
            if (row.Amount is <= 0 or > 1_000_000_000m) errors[$"{key}.amount"] = ["Must be greater than 0."];
            if (needDate && row.Date is null) errors[$"{key}.date"] = ["Required (yyyy-MM-dd)."];
            else if (row.Date is { Year: < 2000 or > 2100 }) errors[$"{key}.date"] = ["Must be between the years 2000 and 2100."];
            if (row.Category?.Length > 40) errors[$"{key}.category"] = ["At most 40 characters."];
        }
    }
    return errors.Count == 0 ? null : Results.ValidationProblem(errors);
}

// Reads at most maxBytes; returns null when the body is larger. The cap is enforced here as
// well as in Kestrel so it holds behind any proxy and for chunked uploads with no Content-Length.
static async Task<string?> ReadBodyAsync(Stream body, int maxBytes, CancellationToken ct)
{
    using var buffer = new MemoryStream();
    var chunk = new byte[16 * 1024];
    int read;
    while ((read = await body.ReadAsync(chunk, ct)) > 0)
    {
        if (buffer.Length + read > maxBytes) return null;
        buffer.Write(chunk, 0, read);
    }
    return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
}

public partial class Program;
