namespace SpendIntel.Core;

public sealed record ClassMetric(string Category, double Precision, double Recall, double F1, int Support);

public sealed record EvalResult(int Rows, double Accuracy, double MacroF1, IReadOnlyList<ClassMetric> PerClass);

/// <summary>
/// One scorer for the model and the keyword baseline, so both are measured the same way.
/// A prediction outside <paramref name="labels"/> (the baseline's "no match") counts as a miss.
/// </summary>
public static class ClassificationMetrics
{
    public static EvalResult Evaluate(IReadOnlyList<(string Actual, string Predicted)> pairs, IReadOnlyList<string> labels)
    {
        var perClass = new List<ClassMetric>(labels.Count);
        foreach (var label in labels)
        {
            var truePositive = pairs.Count(p => p.Actual == label && p.Predicted == label);
            var predicted = pairs.Count(p => p.Predicted == label);
            var actual = pairs.Count(p => p.Actual == label);
            var precision = predicted == 0 ? 0 : (double)truePositive / predicted;
            var recall = actual == 0 ? 0 : (double)truePositive / actual;
            var f1 = precision + recall == 0 ? 0 : 2 * precision * recall / (precision + recall);
            perClass.Add(new ClassMetric(label, Round(precision), Round(recall), Round(f1), actual));
        }

        // Macro-F1 averages over classes that actually occur, so an absent class cannot drag it to zero.
        var present = perClass.Where(c => c.Support > 0).ToList();
        var macroF1 = present.Count == 0 ? 0 : present.Average(c => c.F1);
        var accuracy = pairs.Count == 0 ? 0 : (double)pairs.Count(p => p.Actual == p.Predicted) / pairs.Count;
        return new EvalResult(pairs.Count, Round(accuracy), Round(macroF1), perClass);
    }

    private static double Round(double value) => Math.Round(value, 4);
}
