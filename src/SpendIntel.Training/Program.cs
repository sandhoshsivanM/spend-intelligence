using Microsoft.ML;
using SpendIntel.Core;

// Usage: dotnet run --project src/SpendIntel.Training [-- <output-directory>] [--seed N]
var output = args.FirstOrDefault(a => !a.StartsWith("--")) ?? Path.Combine("src", "SpendIntel.Api", "model");
var seedIndex = Array.IndexOf(args, "--seed");
var seed = seedIndex >= 0 && seedIndex + 1 < args.Length && int.TryParse(args[seedIndex + 1], out var parsed) ? parsed : 42;

var ml = new MLContext(seed);
var trained = ModelTrainer.Train(ml, seed);
CategoryModel.Save(ml, trained, output);

var report = trained.Report;
Console.WriteLine($"Trainer: {report.Trainer}   (validation macro-F1: {string.Join(", ", report.ValidationMacroF1ByTrainer.Select(kv => $"{kv.Key} {kv.Value:P1}"))})");
Console.WriteLine($"Train rows: {report.TrainRows}");
Print("Seen merchants", report.SeenMerchants);
Print("Unseen merchants", report.UnseenMerchants);
Console.WriteLine($"Saved {CategoryModel.ModelFileName} and {CategoryModel.MetricsFileName} to {Path.GetFullPath(output)}");

static void Print(string title, SplitReport split)
{
    Console.WriteLine($"\n{title} ({split.Model.Rows} rows)");
    Console.WriteLine($"  model          accuracy {split.Model.Accuracy:P1}   macro-F1 {split.Model.MacroF1:P1}");
    Console.WriteLine($"  keyword rules  accuracy {split.KeywordRules.Accuracy:P1}   macro-F1 {split.KeywordRules.MacroF1:P1}");
    Console.WriteLine($"  at confidence >= {split.AtThreshold.Threshold:0.00}: answers {split.AtThreshold.Coverage:P1} of rows, {split.AtThreshold.AccuracyWhenAnswered:P1} of those correct");
    foreach (var c in split.Model.PerClass)
        Console.WriteLine($"    {c.Category,-14} precision {c.Precision:P0}  recall {c.Recall:P0}  f1 {c.F1:P0}  (n={c.Support})");
}
