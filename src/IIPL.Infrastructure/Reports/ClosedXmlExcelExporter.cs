using System.Globalization;
using ClosedXML.Excel;
using IIPL.Application.Abstractions;
using IIPL.Application.ProjectReports;
using IIPL.Shared.Time;

namespace IIPL.Infrastructure.Reports;

/// <summary>
/// Writes a <see cref="ReportTable"/> to one worksheet: title, filters and generation time on top, a bold frozen header row with an
/// AutoFilter, typed cells (dates, numbers, Yes/No) and the report notes underneath. Text is always written as text, never as a formula.
/// </summary>
public sealed class ClosedXmlExcelExporter : IExcelExporter
{
    public byte[] Export(ReportTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        using var workbook = new XLWorkbook();
        workbook.Properties.Title = table.Title;
        workbook.Properties.Author = "IIPL Attendance Intelligence";
        var sheet = workbook.Worksheets.Add(SheetName(table.Title));
        var columns = Math.Max(table.Columns.Count, 1);

        var row = 1;
        sheet.Cell(row, 1).SetValue(table.Title);
        sheet.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(14);
        row++;
        sheet.Cell(row, 1).SetValue(table.Description);
        sheet.Cell(row, 1).Style.Font.SetItalic();
        foreach (var line in table.FilterSummary)
        {
            row++;
            sheet.Cell(row, 1).SetValue(line);
        }

        row++;
        sheet.Cell(row, 1).SetValue("Generated " + IndiaTime.Format(table.GeneratedAtUtc, "dd-MMM-yyyy hh:mm tt") + " IST");
        sheet.Cell(row, 1).Style.Font.SetFontColor(XLColor.Gray);
        row += 2;

        var headerRow = row;
        for (var c = 0; c < table.Columns.Count; c++)
        {
            sheet.Cell(headerRow, c + 1).SetValue(table.Columns[c].Header);
        }

        var header = sheet.Range(headerRow, 1, headerRow, columns);
        header.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(XLColor.FromHtml("#1F3A5F"))
            .Alignment.SetWrapText().Alignment.SetVertical(XLAlignmentVerticalValues.Center);

        foreach (var values in table.Rows)
        {
            row++;
            for (var c = 0; c < table.Columns.Count && c < values.Count; c++)
            {
                Write(sheet.Cell(row, c + 1), values[c], table.Columns[c].Kind);
            }
        }

        var lastDataRow = Math.Max(row, headerRow);
        if (table.Rows.Count > 0)
        {
            sheet.Range(headerRow, 1, lastDataRow, columns).SetAutoFilter();
            sheet.Range(headerRow + 1, 1, lastDataRow, columns).Style.Border.SetInsideBorder(XLBorderStyleValues.Hair)
                .Border.SetOutsideBorder(XLBorderStyleValues.Thin);
        }
        else
        {
            sheet.Cell(headerRow + 1, 1).SetValue("No rows match these filters.");
            lastDataRow = headerRow + 1;
        }

        sheet.SheetView.FreezeRows(headerRow);
        for (var c = 1; c <= columns; c++)
        {
            sheet.Column(c).AdjustToContents(headerRow, lastDataRow, 8, 60);
        }

        row = lastDataRow + 2;
        foreach (var note in table.Notes)
        {
            sheet.Cell(row++, 1).SetValue(note);
        }

        sheet.PageSetup.SetPageOrientation(XLPageOrientation.Landscape).SetPagesWide(1).SetPagesTall(0);
        sheet.PageSetup.SetRowsToRepeatAtTop(headerRow, headerRow);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void Write(IXLCell cell, object? value, ReportValueKind kind)
    {
        switch (value)
        {
            case null:
                return;
            case DateOnly d:
                cell.SetValue(d.ToDateTime(TimeOnly.MinValue));
                cell.Style.DateFormat.SetFormat("dd-mmm-yyyy");
                return;
            case bool b:
                cell.SetValue(b ? "Yes" : "No");
                return;
            case int i:
                cell.SetValue(i);
                break;
            case decimal m:
                cell.SetValue(m);
                break;
            case string s:
                cell.SetValue(s);
                return;
            default:
                cell.SetValue(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
        }

        cell.Style.NumberFormat.SetFormat(kind switch
        {
            ReportValueKind.Percent => "0\"%\"",
            ReportValueKind.Hours => "0.00",
            _ => "0",
        });
    }

    /// <summary>Excel sheet names: at most 31 characters, none of : \ / ? * [ ].</summary>
    private static string SheetName(string title)
    {
        var clean = new string([.. title.Where(ch => ch is not (':' or '\\' or '/' or '?' or '*' or '[' or ']'))]).Trim();
        return clean.Length switch { 0 => "Report", > 31 => clean[..31], _ => clean };
    }
}
