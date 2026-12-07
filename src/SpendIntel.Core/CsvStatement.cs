using System.Globalization;
using System.Text;

namespace SpendIntel.Core;

public sealed class CsvFormatException(string message, int line) : Exception(line > 0 ? $"Line {line}: {message}" : message)
{
    public int Line { get; } = line;
}

/// <summary>
/// Reads and writes the one statement format the service accepts:
/// <c>date,narration,amount,type</c> with a header row. <c>type</c> is optional (debit by default).
/// </summary>
public static class CsvStatement
{
    public const int MaxNarrationLength = 300;

    private static readonly string[] DateFormats =
        ["yyyy-MM-dd", "dd/MM/yyyy", "dd-MM-yyyy", "d/M/yyyy", "d-M-yyyy", "dd MMM yyyy", "dd-MMM-yyyy"];

    public static IReadOnlyList<Transaction> Parse(string? text, int maxRows)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new CsvFormatException("The file is empty.", 0);

        var rows = ReadRows(text);
        var (headerLine, header) = rows[0];
        int Column(params string[] names) =>
            header.FindIndex(h => names.Contains(h.Trim(), StringComparer.OrdinalIgnoreCase));

        var dateCol = Column("date");
        var narrationCol = Column("narration", "description");
        var amountCol = Column("amount");
        var typeCol = Column("type");
        if (dateCol < 0 || narrationCol < 0 || amountCol < 0)
            throw new CsvFormatException("The header row must contain the columns date, narration and amount.", headerLine);

        if (rows.Count - 1 > maxRows)
            throw new CsvFormatException($"The file has {rows.Count - 1} rows; the limit is {maxRows}.", 0);
        if (rows.Count == 1)
            throw new CsvFormatException("The file has a header but no transactions.", 0);

        var result = new List<Transaction>(rows.Count - 1);
        foreach (var (line, fields) in rows.Skip(1))
        {
            string Field(int index) => index < fields.Count ? fields[index].Trim() : "";

            if (!DateOnly.TryParseExact(Field(dateCol), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                throw new CsvFormatException($"'{Shorten(Field(dateCol))}' is not a date. Use yyyy-MM-dd or dd/MM/yyyy.", line);
            if (date.Year is < 2000 or > 2100)
                throw new CsvFormatException("The date must be between the years 2000 and 2100.", line);

            var narration = Field(narrationCol);
            if (narration.Length == 0) throw new CsvFormatException("The narration is empty.", line);
            if (narration.Length > MaxNarrationLength)
                throw new CsvFormatException($"The narration is longer than {MaxNarrationLength} characters.", line);

            var amountText = Field(amountCol).Replace(",", "").Replace("₹", "").Trim();
            if (!decimal.TryParse(amountText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
                throw new CsvFormatException($"'{Shorten(Field(amountCol))}' is not an amount.", line);
            if (amount <= 0 || amount > 1_000_000_000m)
                throw new CsvFormatException("The amount must be greater than 0. Use the type column for credits.", line);

            var direction = Field(typeCol < 0 ? int.MaxValue : typeCol).ToLowerInvariant() switch
            {
                "" or "debit" or "dr" or "d" => Direction.Debit,
                "credit" or "cr" or "c" => Direction.Credit,
                var other => throw new CsvFormatException($"'{Shorten(other)}' is not a type. Use debit or credit.", line),
            };

            result.Add(new Transaction(date, narration, amount, direction));
        }
        return result;
    }

    public static string Write(IEnumerable<Transaction> transactions)
    {
        var sb = new StringBuilder("date,narration,amount,type\n");
        foreach (var t in transactions)
        {
            sb.Append(t.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',')
              .Append(Quote(t.Narration)).Append(',')
              .Append(t.Amount.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
              .Append(t.Direction == Direction.Credit ? "credit" : "debit").Append('\n');
        }
        return sb.ToString();
    }

    private static string Quote(string value) =>
        value.AsSpan().IndexOfAny(",\"\r\n") < 0 ? value : $"\"{value.Replace("\"", "\"\"")}\"";

    private static string Shorten(string value) => value.Length <= 30 ? value : value[..30] + "…";

    /// <summary>RFC 4180 reader: quoted fields may hold commas, doubled quotes and line breaks. Blank lines are skipped.</summary>
    private static List<(int Line, List<string> Fields)> ReadRows(string text)
    {
        var rows = new List<(int, List<string>)>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var line = 1;
        var rowStartLine = 1;

        void EndRow()
        {
            fields.Add(field.ToString());
            field.Clear();
            if (fields.Count > 1 || fields[0].Trim().Length > 0) rows.Add((rowStartLine, fields));
            fields = [];
        }

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else
                {
                    if (ch == '\n') line++;
                    field.Append(ch);
                }
            }
            else if (ch == '"' && field.Length == 0) inQuotes = true;
            else if (ch == ',') { fields.Add(field.ToString()); field.Clear(); }
            else if (ch == '\n') { EndRow(); line++; rowStartLine = line; }
            else if (ch != '\r' && ch != '﻿') field.Append(ch);
        }

        if (inQuotes) throw new CsvFormatException("A quoted field is never closed.", rowStartLine);
        if (field.Length > 0 || fields.Count > 0) EndRow();
        if (rows.Count == 0) throw new CsvFormatException("The file is empty.", 0);
        return rows;
    }
}
