using System.Text.RegularExpressions;

namespace SpendIntel.Core;

/// <summary>
/// The keyword rules the Khazana app uses today, ported one-to-one. They are the baseline
/// the model has to beat: same test rows, same metric.
/// </summary>
public static partial class BaselineRules
{
    private static readonly (Regex Pattern, string Category)[] Hints =
    [
        (Rx(@"\bdiv(idend)?\b|\bint\.?\s?(cr|credit)\b|interest credit|\bipo refund\b|buyback|\bbonus\b"), "Investment"),
        (Rx(@"salary|payroll|stipend|wages|neft.*sal"), "Salary"),
        (Rx(@"swiggy|zomato|restaurant|cafe|coffee|pizza|dominos|mcdonald|food|bakery|hotel"), "Food"),
        (Rx(@"uber|ola|rapido|irctc|petrol|fuel|hpcl|iocl|bpcl|metro|toll|fastag|parking"), "Transport"),
        (Rx(@"rent|lease|landlord|maintenance charge"), "Rent"),
        (Rx(@"electricity|water bill|gas bill|broadband|airtel|jio|vodafone|bsnl|recharge|dth|tneb|bescom"), "Utilities"),
        (Rx(@"amazon|flipkart|myntra|ajio|meesho|nykaa|shopping|mall|store|mart|bigbasket|blinkit|zepto|dmart"), "Shopping"),
        (Rx(@"pharmacy|apollo|hospital|clinic|medical|doctor|diagnostic|health|medplus"), "Health"),
        (Rx(@"netflix|spotify|prime video|hotstar|bookmyshow|cinema|pvr|inox|gaming|steam"), "Entertainment"),
        (Rx(@"emi|loan repay|instal?ment|home loan|car loan"), "EMI"),
        (Rx(@"sip|mutual fund|zerodha|groww|upstox|coin|nps|ppf|invest|broker|demat"), "Investment"),
    ];

    private static Regex Rx(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));

    /// <summary>Best-guess category, or "" when no rule matches.</summary>
    public static string Guess(string narration, Direction direction)
    {
        foreach (var (pattern, category) in Hints)
        {
            if (!pattern.IsMatch(narration)) continue;
            // A salary rule must not label an outgoing payment as income.
            if (category == "Salary" && direction != Direction.Credit) continue;
            return category;
        }
        return "";
    }
}
