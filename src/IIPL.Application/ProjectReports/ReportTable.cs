using System.Globalization;
using System.Text;
using IIPL.Shared.Time;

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
    public const string CompanyName = "Innovador Infotech Private Limited";
    public const string ApplicationName = "IIPL Attendance Intelligence";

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
    /// Branded RFC 4180 CSV with a UTF-8 BOM so Excel opens Indian names correctly. Includes the company and system header block,
    /// applied filters, generation timestamp in IST, record count, data table, notes, and footer. Text that a spreadsheet would read
    /// as a formula (starting with =, +, -, @, tab or CR) is prefixed with an apostrophe.
    /// </summary>
    public static byte[] ToCsv(ReportTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var sb = new StringBuilder();

        void AppendRow(params string[] cells) =>
            sb.AppendJoin(',', cells.Select(c => Quote(Defuse(c)))).Append("\r\n");

        AppendRow(CompanyName, ApplicationName);
        AppendRow("Report", table.Title);
        if (!string.IsNullOrWhiteSpace(table.Description))
        {
            AppendRow("Description", table.Description);
        }

        var filters = table.FilterSummary.Count > 0
            ? string.Join(" | ", table.FilterSummary)
            : "All records (default scope)";
        AppendRow("Filters / Scope", filters);
        AppendRow("Generated On", IndiaTime.Format(table.GeneratedAtUtc, "dd-MMM-yyyy hh:mm tt") + " IST");
        AppendRow("Total Records", table.Rows.Count.ToString(CultureInfo.InvariantCulture));
        sb.Append("\r\n");

        sb.AppendJoin(',', table.Columns.Select(c => Quote(Defuse(c.Header)))).Append("\r\n");
        foreach (var row in table.Rows)
        {
            sb.AppendJoin(',', table.Columns.Select((col, i) =>
            {
                var v = i < row.Count ? row[i] : null;
                return Quote(Defuse(v is string s ? s : Display(v, col.Kind)));
            })).Append("\r\n");
        }

        if (table.Notes.Count > 0)
        {
            sb.Append("\r\n");
            AppendRow("Notes");
            foreach (var note in table.Notes)
            {
                AppendRow("• " + note);
            }
        }

        sb.Append("\r\n");
        AppendRow(CompanyName, ApplicationName, "Confidential — Internal Use Only");

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private static string Defuse(string s) => s.Length > 0 && s[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + s : s;

    private static string Quote(string s) =>
        s.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + s.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : s;
}
