using System.Globalization;

namespace SaigonBite.Core.Reports;

/// <summary>
/// Writes CSV text (RFC 4180) for report downloads. Pure code with no framework reference, so it is unit-tested directly.
/// Two protections matter for a file that a person opens in a spreadsheet:
///   - a text cell that starts with = + - @ (or a tab / carriage return) is run as a formula by Excel and Sheets, so the cell is
///     prefixed with an apostrophe (CSV injection). Numbers are written as numbers and are never prefixed;
///   - numbers use the invariant culture (a dot as decimal separator, no thousands separator), so the file reads the same on any machine.
/// </summary>
public static class CsvWriter
{
    public const string NewLine = "\r\n";

    /// <summary>One text cell: formula-guarded, then quoted when it holds a comma, quote or line break.</summary>
    public static string Text(string? value)
    {
        var text = value ?? "";
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            text = "'" + text;
        return text.IndexOfAny(Special) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }

    /// <summary>One row. string -> <see cref="Text"/>; decimal / int / long -> plain number; DateOnly -> yyyy-MM-dd; null -> empty cell.</summary>
    public static string Row(params object?[] cells) => string.Join(",", cells.Select(Cell));

    private static readonly char[] Special = { ',', '"', '\r', '\n' };

    private static string Cell(object? cell) => cell switch
    {
        null => "",
        string s => Text(s),
        decimal d => d.ToString("0.##", CultureInfo.InvariantCulture),
        int i => i.ToString(CultureInfo.InvariantCulture),
        long l => l.ToString(CultureInfo.InvariantCulture),
        DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => Text(Convert.ToString(cell, CultureInfo.InvariantCulture))
    };
}
