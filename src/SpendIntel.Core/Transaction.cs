namespace SpendIntel.Core;

public enum Direction { Debit, Credit }

/// <summary>One line of a bank statement.</summary>
public sealed record Transaction(DateOnly Date, string Narration, decimal Amount, Direction Direction);

/// <summary>A narration with its true category; <see cref="Merchant"/> is kept so data can be split by merchant.</summary>
public sealed record LabelledNarration(string Narration, decimal Amount, Direction Direction, string Category, string Merchant);

/// <summary>The row the ML.NET pipeline is trained on and scores.</summary>
public sealed class ModelInput
{
    public string Text { get; set; } = "";
    public float IsCredit { get; set; }
    public string Label { get; set; } = "";

    /// <summary>
    /// The single place raw values become model features, used by training and serving alike,
    /// so the two can never drift apart.
    /// <para>
    /// The amount is deliberately not a feature. It scored about 3 points higher on unseen
    /// merchants, but it made the model unsure about any spend of an unusual size, and those
    /// are exactly the transactions the anomaly detector needs categorised correctly.
    /// </para>
    /// </summary>
    public static ModelInput From(string narration, Direction direction, string label = "") => new()
    {
        Text = NarrationCleaner.Clean(narration),
        IsCredit = direction == Direction.Credit ? 1f : 0f,
        Label = label,
    };
}

public sealed class ModelOutput
{
    public string PredictedLabel { get; set; } = "";
    public float[] Score { get; set; } = [];
}

public static class NarrationCleaner
{
    /// <summary>
    /// Lower-cases and keeps letters only. Reference numbers, card digits and separators carry
    /// no category signal and would otherwise explode the vocabulary.
    /// </summary>
    public static string Clean(string? narration)
    {
        if (string.IsNullOrWhiteSpace(narration)) return "";
        var buffer = new char[narration.Length];
        var n = 0;
        var lastWasSpace = true;
        foreach (var ch in narration)
        {
            if (char.IsAsciiLetter(ch))
            {
                buffer[n++] = char.ToLowerInvariant(ch);
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                buffer[n++] = ' ';
                lastWasSpace = true;
            }
        }
        return new string(buffer, 0, n).TrimEnd();
    }
}
