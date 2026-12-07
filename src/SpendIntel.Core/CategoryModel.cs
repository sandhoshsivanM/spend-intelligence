using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.ML;
using Microsoft.ML.Trainers;

namespace SpendIntel.Core;

public enum TrainerKind { Sdca, Lbfgs }

/// <summary>How often the model answers at the confidence threshold, and how often those answers are right.</summary>
public sealed record ThresholdStats(float Threshold, double Coverage, double AccuracyWhenAnswered);

public sealed record SplitReport(EvalResult Model, EvalResult KeywordRules, ThresholdStats AtThreshold);

public sealed record TrainingReport(
    string ModelVersion,
    DateTimeOffset TrainedAtUtc,
    string Trainer,
    int Seed,
    string DataSource,
    int TrainRows,
    IReadOnlyDictionary<string, double> ValidationMacroF1ByTrainer,
    SplitReport SeenMerchants,
    SplitReport UnseenMerchants,
    IReadOnlyList<string> Categories);

public sealed record TrainedModel(ITransformer Model, DataViewSchema InputSchema, TrainingReport Report);

public static class CategoryModel
{
    public const string Uncategorised = "Uncategorised";
    public const string ModelFileName = "model.zip";
    public const string MetricsFileName = "metrics.json";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static IEstimator<ITransformer> BuildPipeline(MLContext ml, TrainerKind kind)
    {
        var features = ml.Transforms.Conversion.MapValueToKey("Label")
            // Word n-grams catch "restaurant" or "pharmacy"; character n-grams survive the
            // truncated and squeezed merchant names banks print ("ANJAPPARCHETTIN").
            .Append(ml.Transforms.Text.FeaturizeText("TextFeatures", nameof(ModelInput.Text)))
            .Append(ml.Transforms.Concatenate("Features", "TextFeatures", nameof(ModelInput.IsCredit)))
            .AppendCacheCheckpoint(ml);

        IEstimator<ITransformer> withTrainer = kind switch
        {
            // One thread: multi-threaded SDCA and L-BFGS give slightly different weights on every run,
            // and a quality gate is only worth having if the same seed gives the same score.
            TrainerKind.Sdca => features.Append(ml.MulticlassClassification.Trainers.SdcaMaximumEntropy(
                new SdcaMaximumEntropyMulticlassTrainer.Options { NumberOfThreads = 1 })),
            _ => features.Append(ml.MulticlassClassification.Trainers.LbfgsMaximumEntropy(
                new LbfgsMaximumEntropyMulticlassTrainer.Options { NumberOfThreads = 1 })),
        };
        return withTrainer.Append(ml.Transforms.Conversion.MapKeyToValue("PredictedLabel"));
    }

    public static IReadOnlyList<ModelOutput> Predict(MLContext ml, ITransformer model, IEnumerable<LabelledNarration> rows)
    {
        var view = ml.Data.LoadFromEnumerable(rows.Select(ToInput));
        return [.. ml.Data.CreateEnumerable<ModelOutput>(model.Transform(view), reuseRowObject: false)];
    }

    /// <summary>
    /// Below the threshold the answer is "Uncategorised": a visible gap the user can fix
    /// is better than a confident-looking wrong category.
    /// </summary>
    public static (string Category, float Confidence) Decide(ModelOutput output, float threshold)
    {
        var confidence = output.Score.Length == 0 ? 0f : output.Score.Max();
        return (confidence >= threshold ? output.PredictedLabel : Uncategorised, confidence);
    }

    public static ModelInput ToInput(LabelledNarration row) => ModelInput.From(row.Narration, row.Direction, row.Category);

    public static void Save(MLContext ml, TrainedModel trained, string directory)
    {
        Directory.CreateDirectory(directory);
        ml.Model.Save(trained.Model, trained.InputSchema, Path.Combine(directory, ModelFileName));
        File.WriteAllText(Path.Combine(directory, MetricsFileName), JsonSerializer.Serialize(trained.Report, Json));
    }
}

public static class ModelTrainer
{
    public const float DefaultThreshold = 0.5f;

    /// <summary>
    /// 1. Pick the trainer on validation merchants (never on the test sets).
    /// 2. Score it once on seen-merchant and unseen-merchant test rows, next to the keyword rules.
    /// 3. Refit the chosen trainer on every row for the model that ships; the scores in the
    ///    report come from step 2, so they stay an honest estimate.
    /// </summary>
    public static TrainedModel Train(MLContext ml, int seed, float threshold = DefaultThreshold, int rowsPerMerchant = 60)
    {
        var data = SyntheticData.Build(seed, rowsPerMerchant);
        var labels = SyntheticData.Categories;
        var trainView = ml.Data.LoadFromEnumerable(data.Train.Select(CategoryModel.ToInput));

        var validationScores = new Dictionary<string, double>();
        var candidates = new Dictionary<TrainerKind, ITransformer>();
        foreach (var kind in Enum.GetValues<TrainerKind>())
        {
            var model = CategoryModel.BuildPipeline(ml, kind).Fit(trainView);
            candidates[kind] = model;
            validationScores[kind.ToString()] = Score(ml, model, data.Validation, labels).MacroF1;
        }

        var best = candidates.Keys.OrderByDescending(k => validationScores[k.ToString()]).ThenBy(k => k).First();
        var seen = Report(ml, candidates[best], data.TestSeenMerchants, labels, threshold);
        var unseen = Report(ml, candidates[best], data.TestUnseenMerchants, labels, threshold);

        IReadOnlyList<LabelledNarration> everything = [.. data.Train, .. data.Validation, .. data.TestSeenMerchants, .. data.TestUnseenMerchants];
        var allView = ml.Data.LoadFromEnumerable(everything.Select(CategoryModel.ToInput));
        var shipped = CategoryModel.BuildPipeline(ml, best).Fit(allView);

        var now = DateTimeOffset.UtcNow;
        var report = new TrainingReport(
            ModelVersion: $"{now:yyyyMMdd-HHmm}-{best.ToString().ToLowerInvariant()}",
            TrainedAtUtc: now,
            Trainer: best.ToString(),
            Seed: seed,
            DataSource: "Synthetic Indian bank narrations (generated; no real customer data).",
            TrainRows: data.Train.Count,
            ValidationMacroF1ByTrainer: validationScores,
            SeenMerchants: seen,
            UnseenMerchants: unseen,
            Categories: labels);

        return new TrainedModel(shipped, allView.Schema, report);
    }

    private static EvalResult Score(MLContext ml, ITransformer model, IReadOnlyList<LabelledNarration> rows, IReadOnlyList<string> labels)
    {
        var outputs = CategoryModel.Predict(ml, model, rows);
        return ClassificationMetrics.Evaluate([.. rows.Select((r, i) => (r.Category, outputs[i].PredictedLabel))], labels);
    }

    private static SplitReport Report(MLContext ml, ITransformer model, IReadOnlyList<LabelledNarration> rows, IReadOnlyList<string> labels, float threshold)
    {
        var outputs = CategoryModel.Predict(ml, model, rows);
        var modelResult = ClassificationMetrics.Evaluate([.. rows.Select((r, i) => (r.Category, outputs[i].PredictedLabel))], labels);
        var rulesResult = ClassificationMetrics.Evaluate([.. rows.Select(r => (r.Category, BaselineRules.Guess(r.Narration, r.Direction)))], labels);

        var answered = rows.Select((r, i) => (Row: r, Decision: CategoryModel.Decide(outputs[i], threshold)))
            .Where(x => x.Decision.Category != CategoryModel.Uncategorised).ToList();
        var stats = new ThresholdStats(
            threshold,
            Coverage: rows.Count == 0 ? 0 : Math.Round((double)answered.Count / rows.Count, 4),
            AccuracyWhenAnswered: answered.Count == 0 ? 0 : Math.Round((double)answered.Count(x => x.Decision.Category == x.Row.Category) / answered.Count, 4));

        return new SplitReport(modelResult, rulesResult, stats);
    }
}
