using ClosedXML.Excel;
using IIPL.Application.ProjectReports;
using IIPL.Infrastructure.Reports;

namespace IIPL.Web.Tests;

public sealed class ExcelExporterTests
{
    private readonly ClosedXmlExcelExporter _exporter = new();

    [Fact]
    public void Export_creates_branded_workbook_with_logo_metadata_typed_cells_notes_and_footer()
    {
        var table = new ReportTable(
            "Task completion report",
            "Tasks completed in the period, with assignees and whether they were finished by their due date.",
            ["Project: DMS", "Period: 16-Nov-2026 to 16-Dec-2026"],
            [
                new("Employee", ReportValueKind.Text),
                new("Tasks", ReportValueKind.Count),
                new("Hours", ReportValueKind.Hours),
                new("Progress", ReportValueKind.Percent),
                new("Due Date", ReportValueKind.Date),
                new("On Time", ReportValueKind.YesNo),
            ],
            [
                ["Sharma, Ravi", 12, 34.5m, 85, new DateOnly(2026, 12, 5), true],
                ["=HYPERLINK(\"https://evil.example\")", 0, 0m, 12.5m, null, false],
            ],
            ["Hours come from estimates, never attendance."],
            new DateTime(2026, 12, 16, 7, 15, 0, DateTimeKind.Utc));

        var bytes = _exporter.Export(table);
        using var workbook = new XLWorkbook(new MemoryStream(bytes));

        Assert.Equal(ReportFormat.CompanyName, workbook.Properties.Company);
        Assert.Equal(ReportFormat.ApplicationName, workbook.Properties.Author);
        Assert.Equal(table.Title, workbook.Properties.Title);

        var sheet = workbook.Worksheet(1);

        // Logo picture & brand header banner
        var logo = Assert.Single(sheet.Pictures);
        Assert.Equal("IIPLLogo", logo.Name);
        Assert.Contains(ReportFormat.CompanyName, sheet.Cell(1, 1).GetString(), StringComparison.Ordinal);
        Assert.Contains(ReportFormat.ApplicationName.ToUpperInvariant(), sheet.Cell(1, 1).GetString(), StringComparison.Ordinal);

        // Title & description
        Assert.Equal("Task completion report", sheet.Cell(2, 1).GetString());
        Assert.Equal(table.Description, sheet.Cell(3, 1).GetString());

        // Metadata card
        Assert.Equal("Filters & Scope", sheet.Cell(4, 1).GetString());
        Assert.Equal("Project: DMS  |  Period: 16-Nov-2026 to 16-Dec-2026", sheet.Cell(4, 2).GetString());
        Assert.Equal("Generated On", sheet.Cell(5, 1).GetString());
        Assert.Equal("16-Dec-2026 12:45 PM IST", sheet.Cell(5, 2).GetString());
        Assert.Equal("Total Records", sheet.Cell(6, 1).GetString());
        Assert.Equal("2 record(s)", sheet.Cell(6, 2).GetString());

        // Merged spacer row (row 7) with no unmerged empty grid boxes
        Assert.True(sheet.Cell(7, 1).IsMerged());
        Assert.Equal(table.Columns.Count, sheet.Cell(7, 1).MergedRange().ColumnCount());

        // Frozen AutoFilter header row (row 8) and padded widths for filter arrows
        var headerRow = 8;
        Assert.Equal("Employee", sheet.Cell(headerRow, 1).GetString());
        Assert.True(sheet.Cell(headerRow, 1).Style.Font.Bold);
        Assert.Equal(headerRow, sheet.SheetView.SplitRow);
        Assert.True(sheet.AutoFilter.IsEnabled);
        Assert.True(sheet.Column(6).Width >= "On Time".Length * 1.18 + 6.0 - 0.01);

        // Typed cells & formula safety
        Assert.Equal("Sharma, Ravi", sheet.Cell(headerRow + 1, 1).GetString());
        Assert.Equal(12, sheet.Cell(headerRow + 1, 2).GetValue<int>());
        Assert.Equal(34.5m, sheet.Cell(headerRow + 1, 3).GetValue<decimal>());
        Assert.Equal(85, sheet.Cell(headerRow + 1, 4).GetValue<int>());
        Assert.Equal(new DateTime(2026, 12, 5), sheet.Cell(headerRow + 1, 5).GetDateTime());
        Assert.Equal("Yes", sheet.Cell(headerRow + 1, 6).GetString());

        var dangerousCell = sheet.Cell(headerRow + 2, 1);
        Assert.False(dangerousCell.HasFormula);
        Assert.Equal(XLDataType.Text, dangerousCell.DataType);
        Assert.Equal("=HYPERLINK(\"https://evil.example\")", dangerousCell.GetString());
        Assert.Equal("No", sheet.Cell(headerRow + 2, 6).GetString());

        // Notes & Footer
        Assert.Contains(sheet.CellsUsed(), c => c.GetString() == "Notes & Disclaimers");
        Assert.Contains(sheet.CellsUsed(), c => c.GetString() == "• Hours come from estimates, never attendance.");
        Assert.Contains(sheet.CellsUsed(), c => c.GetString().Contains(ReportFormat.CompanyName, StringComparison.Ordinal)
            && c.GetString().Contains("Confidential", StringComparison.Ordinal));
    }

    [Fact]
    public void Export_handles_empty_rows_and_narrow_two_column_tables()
    {
        var table = new ReportTable(
            "Narrow empty report",
            string.Empty,
            [],
            [new("Code"), new("Count", ReportValueKind.Count)],
            [],
            [],
            new DateTime(2026, 12, 16, 7, 15, 0, DateTimeKind.Utc));

        var bytes = _exporter.Export(table);
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var sheet = workbook.Worksheet(1);

        Assert.Single(sheet.Pictures);
        Assert.Equal("Narrow empty report", sheet.Cell(2, 1).GetString());
        Assert.Contains(sheet.CellsUsed(), c => c.GetString() == $"{ReportFormat.CompanyName} — {ReportFormat.ApplicationName}");
        Assert.Contains(sheet.CellsUsed(), c => c.GetString() == "All records (default scope)");
        Assert.Contains(sheet.CellsUsed(), c => c.GetString() == "No records match the selected filters.");
    }
}
