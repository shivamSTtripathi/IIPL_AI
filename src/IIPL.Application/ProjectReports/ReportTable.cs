using System.Globalization;
using System.Text;

namespace IIPL.Application.ProjectReports;

/// <summary>How a report column is shown and exported.</summary>
public enum ReportValueKind
{
    Text = 0,
    Count = 1,
    Hours = 2,
    Percent = 3,
    Date = 4,
    YesNo = 5,
}

public sealed record ReportColumn(string Header, ReportValueKind Kind = ReportValueKind.Text);

/// <summary>
/// A report as rows of plain values (string, int, decimal, DateOnly, bool or null), the same for the web page, the JSON endpoint,
/// the Excel workbook and the CSV file.
/// </summary>
public sealed record ReportTable(
    string Title, string Description, IReadOnlyList<string> FilterSummary, IReadOnlyList<ReportColumn> Columns,
    IReadOnlyList<IReadOnlyList<object?>> Rows, IReadOnlyList<string> Notes, DateTime GeneratedAtUtc);

/// <summary>Report value formatting shared by the page and the CSV export.</summary>
public static class ReportFormat
{
    public static string Display(object? value, ReportValueKind kind) => value switch
    {
        null => string.Empty,
        DateOnly d => d.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture),
        bool b => b ? "Yes" : "No",
        decimal m when kind == ReportValueKind.Percent => m.ToString("0.#", CultureInfo.InvariantCulture) + "%",
        int i when kind == ReportValueKind.Percent => i.ToString(CultureInfo.InvariantCulture) + "%",
        decimal m => m.ToString("0.##", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    /// <summary>
    /// RFC 4180 CSV with a UTF-8 BOM so Excel opens Indian names correctly. Text that a spreadsheet would read as a formula
    /// (starting with =, +, -, @, tab or CR) is prefixed with an apostrophe.
    /// </summary>
    public static byte[] ToCsv(ReportTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var sb = new StringBuilder();
        sb.AppendJoin(',', table.Columns.Select(c => Quote(c.Header))).Append("\r\n");
        foreach (var row in table.Rows)
        {
            sb.AppendJoin(',', row.Select((v, i) => Quote(v is string s ? Defuse(s) : Display(v, table.Columns[i].Kind)))).Append("\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private static string Defuse(string s) => s.Length > 0 && s[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + s : s;

    private static string Quote(string s) =>
        s.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + s.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : s;
}
