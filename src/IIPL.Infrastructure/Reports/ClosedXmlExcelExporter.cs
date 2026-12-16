using System.Globalization;
using System.Reflection;
using ClosedXML.Excel;
using ClosedXML.Excel.Drawings;
using IIPL.Application.Abstractions;
using IIPL.Application.ProjectReports;
using IIPL.Shared.Time;

namespace IIPL.Infrastructure.Reports;

/// <summary>
/// Writes a <see cref="ReportTable"/> to a branded .xlsx workbook with the Innovador Infotech Private Limited logo,
/// report banner, filter/metadata summary card, styled frozen AutoFilter table, typed cells, notes, and footer.
/// Text is always written as text, never as a formula.
/// </summary>
public sealed class ClosedXmlExcelExporter : IExcelExporter
{
    private const string LogoResourceName = "IIPL.Infrastructure.Assets.logo_dark.png";

    private static readonly XLColor BrandNavy = XLColor.FromHtml("#0F1F38");
    private static readonly XLColor HeaderNavy = XLColor.FromHtml("#1E3A5F");
    private static readonly XLColor BrandGold = XLColor.FromHtml("#F5B400");
    private static readonly XLColor BrandCyan = XLColor.FromHtml("#0891B2");
    private static readonly XLColor SubtitleBg = XLColor.FromHtml("#EEF4FA");
    private static readonly XLColor MetaLabelBg = XLColor.FromHtml("#F1F5F9");
    private static readonly XLColor ZebraFill = XLColor.FromHtml("#F8FAFC");
    private static readonly XLColor NotesHeaderBg = XLColor.FromHtml("#F1F5F9");
    private static readonly XLColor BodyText = XLColor.FromHtml("#0F172A");
    private static readonly XLColor MutedText = XLColor.FromHtml("#475569");
    private static readonly XLColor SoftText = XLColor.FromHtml("#64748B");
    private static readonly XLColor BorderLight = XLColor.FromHtml("#E2E8F0");
    private static readonly XLColor BorderMedium = XLColor.FromHtml("#CBD5E1");
    private static readonly XLColor BorderTableOuter = XLColor.FromHtml("#94A3B8");

    private static readonly Lazy<byte[]> LogoBytes = new(LoadEmbeddedLogo);

    public byte[] Export(ReportTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        using var workbook = new XLWorkbook();
        workbook.Style.Font.FontName = "Calibri";
        workbook.Style.Font.FontColor = BodyText;
        workbook.Properties.Title = table.Title;
        workbook.Properties.Author = ReportFormat.ApplicationName;
        workbook.Properties.Company = ReportFormat.CompanyName;
        workbook.Properties.Subject = table.Description;

        var sheet = workbook.Worksheets.Add(SheetName(table.Title));
        var totalCols = Math.Max(table.Columns.Count, 1);

        // Row 1: White brand header banner with company logo + application name and gold accent divider.
        var row = 1;
        var brandRange = sheet.Range(row, 1, row, totalCols).Merge();
        brandRange.Style.Fill.SetBackgroundColor(XLColor.White)
            .Border.SetBottomBorder(XLBorderStyleValues.Medium)
            .Border.SetBottomBorderColor(BrandGold);
        sheet.Row(row).Height = 48;

        if (totalCols >= 3)
        {
            var rt = sheet.Cell(row, 1).GetRichText();
            rt.AddText(ReportFormat.ApplicationName.ToUpperInvariant()).SetBold().SetFontSize(11).SetFontColor(BrandNavy);
            rt.AddNewLine();
            rt.AddText(ReportFormat.CompanyName + "  |  Official Export").SetFontSize(9).SetFontColor(MutedText);
            sheet.Cell(row, 1).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right)
                .Alignment.SetVertical(XLAlignmentVerticalValues.Center)
                .Alignment.SetWrapText();
        }

        // Row 2: Deep navy report title bar.
        row++;
        var titleRange = sheet.Range(row, 1, row, totalCols).Merge();
        sheet.Cell(row, 1).SetValue(table.Title);
        titleRange.Style.Font.SetBold().Font.SetFontSize(13.5).Font.SetFontColor(XLColor.White)
            .Fill.SetBackgroundColor(BrandNavy)
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Left)
            .Alignment.SetVertical(XLAlignmentVerticalValues.Center)
            .Alignment.SetIndent(1)
            .Alignment.SetWrapText();
        sheet.Row(row).Height = 30;

        // Row 3: Soft slate description bar.
        if (!string.IsNullOrWhiteSpace(table.Description))
        {
            row++;
            var descRange = sheet.Range(row, 1, row, totalCols).Merge();
            sheet.Cell(row, 1).SetValue(table.Description);
            descRange.Style.Font.SetItalic().Font.SetFontSize(10).Font.SetFontColor(MutedText)
                .Fill.SetBackgroundColor(SubtitleBg)
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Left)
                .Alignment.SetVertical(XLAlignmentVerticalValues.Center)
                .Alignment.SetIndent(1)
                .Alignment.SetWrapText()
                .Border.SetBottomBorder(XLBorderStyleValues.Thin)
                .Border.SetBottomBorderColor(BorderMedium);
            sheet.Row(row).Height = 24;
        }

        // Metadata info card (Organization/System for narrow sheets, Filters & Scope, Generated On, Total Records).
        var metaStartRow = row + 1;
        var filterText = table.FilterSummary.Count > 0
            ? string.Join("  |  ", table.FilterSummary)
            : "All records (default scope)";
        var generatedText = IndiaTime.Format(table.GeneratedAtUtc, "dd-MMM-yyyy hh:mm tt") + " IST";
        var recordCountText = table.Rows.Count.ToString("#,##0", CultureInfo.InvariantCulture) + " record(s)";

        if (totalCols < 3)
        {
            row = WriteMetadataRow(sheet, row + 1, totalCols, "Organization", $"{ReportFormat.CompanyName} — {ReportFormat.ApplicationName}");
        }

        var filterRow = row + 1;
        row = WriteMetadataRow(sheet, filterRow, totalCols, "Filters & Scope", filterText);
        row = WriteMetadataRow(sheet, row + 1, totalCols, "Generated On", generatedText);
        row = WriteMetadataRow(sheet, row + 1, totalCols, "Total Records", recordCountText);

        var metaBox = sheet.Range(metaStartRow, 1, row, totalCols);
        metaBox.Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin)
            .Border.SetOutsideBorderColor(BorderMedium);

        // Spacer row before data table (merged white band so no empty grid boxes appear).
        row = WriteSpacerRow(sheet, row + 1, totalCols, 8);

        // Data table header row.
        row++;
        var headerRow = row;
        sheet.Row(headerRow).Height = 26;
        for (var c = 0; c < table.Columns.Count; c++)
        {
            var col = table.Columns[c];
            var cell = sheet.Cell(headerRow, c + 1);
            cell.SetValue(col.Header);
            cell.Style.Alignment.SetHorizontal(HorizontalAlignmentFor(col.Kind));
        }

        var header = sheet.Range(headerRow, 1, headerRow, totalCols);
        header.Style.Font.SetBold().Font.SetFontSize(10).Font.SetFontColor(XLColor.White)
            .Fill.SetBackgroundColor(HeaderNavy)
            .Alignment.SetWrapText()
            .Alignment.SetVertical(XLAlignmentVerticalValues.Center)
            .Border.SetBottomBorder(XLBorderStyleValues.Medium)
            .Border.SetBottomBorderColor(BrandCyan);

        // Data rows with zebra striping, borders, and column-kind alignments.
        for (var r = 0; r < table.Rows.Count; r++)
        {
            row++;
            sheet.Row(row).Height = 21;
            var values = table.Rows[r];
            var rowBg = r % 2 == 1 ? ZebraFill : XLColor.White;

            for (var c = 0; c < totalCols; c++)
            {
                var cell = sheet.Cell(row, c + 1);
                var kind = c < table.Columns.Count ? table.Columns[c].Kind : ReportValueKind.Text;
                if (c < table.Columns.Count && c < values.Count)
                {
                    Write(cell, values[c], kind);
                }

                cell.Style.Fill.SetBackgroundColor(rowBg)
                    .Font.SetFontSize(10)
                    .Alignment.SetHorizontal(HorizontalAlignmentFor(kind))
                    .Alignment.SetVertical(XLAlignmentVerticalValues.Center);
                if (kind == ReportValueKind.Text)
                {
                    cell.Style.Alignment.SetWrapText();
                }
            }
        }

        var lastDataRow = Math.Max(row, headerRow);
        if (table.Rows.Count > 0)
        {
            sheet.Range(headerRow, 1, lastDataRow, totalCols).SetAutoFilter();
            var dataRange = sheet.Range(headerRow + 1, 1, lastDataRow, totalCols);
            dataRange.Style.Border.SetInsideBorder(XLBorderStyleValues.Thin)
                .Border.SetInsideBorderColor(BorderLight)
                .Border.SetOutsideBorder(XLBorderStyleValues.Thin)
                .Border.SetOutsideBorderColor(BorderTableOuter);
        }
        else
        {
            lastDataRow = headerRow + 1;
            var emptyRange = sheet.Range(lastDataRow, 1, lastDataRow, totalCols).Merge();
            sheet.Cell(lastDataRow, 1).SetValue("No records match the selected filters.");
            emptyRange.Style.Font.SetItalic().Font.SetFontColor(SoftText)
                .Fill.SetBackgroundColor(ZebraFill)
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center)
                .Alignment.SetVertical(XLAlignmentVerticalValues.Center)
                .Border.SetOutsideBorder(XLBorderStyleValues.Thin)
                .Border.SetOutsideBorderColor(BorderTableOuter);
            sheet.Row(lastDataRow).Height = 26;
        }

        sheet.SheetView.FreezeRows(headerRow);

        // Adjust column widths from the table area, then pad for bold headers + AutoFilter arrows & minimum banner width.
        double totalSheetWidth = 0;
        for (var c = 1; c <= totalCols; c++)
        {
            var column = sheet.Column(c);
            column.AdjustToContents(headerRow, lastDataRow, 12, 55);
            var headerText = c <= table.Columns.Count ? table.Columns[c - 1].Header : string.Empty;
            var minForHeaderAndArrow = headerText.Length * 1.18 + 6.0;
            column.Width = Math.Min(Math.Max(column.Width + 4.5, minForHeaderAndArrow), 58);
            if (c == 1 && totalCols >= 2)
            {
                column.Width = Math.Max(column.Width, 18);
            }

            totalSheetWidth += column.Width;
        }

        const double minBannerWidth = 82;
        if (totalSheetWidth < minBannerWidth)
        {
            var extraPerCol = (minBannerWidth - totalSheetWidth) / totalCols;
            for (var c = 1; c <= totalCols; c++)
            {
                sheet.Column(c).Width += extraPerCol;
            }

            totalSheetWidth = minBannerWidth;
        }

        // Size wrapped metadata rows based on actual sheet width so long filters/descriptions do not clip.
        if (!string.IsNullOrWhiteSpace(table.Description))
        {
            sheet.Row(3).Height = WrappedHeight(table.Description, totalSheetWidth, 24);
        }

        var filterValueWidth = totalCols >= 2 ? Math.Max(totalSheetWidth - sheet.Column(1).Width, 20) : totalSheetWidth;
        sheet.Row(filterRow).Height = WrappedHeight(filterText, filterValueWidth, 20);

        // Notes & Branded Footer section.
        row = WriteSpacerRow(sheet, lastDataRow + 1, totalCols, 8);

        if (table.Notes.Count > 0)
        {
            row++;
            var notesHeader = sheet.Range(row, 1, row, totalCols).Merge();
            sheet.Cell(row, 1).SetValue("Notes & Disclaimers");
            notesHeader.Style.Font.SetBold().Font.SetFontSize(9.5).Font.SetFontColor(HeaderNavy)
                .Fill.SetBackgroundColor(NotesHeaderBg)
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Left)
                .Alignment.SetVertical(XLAlignmentVerticalValues.Center)
                .Alignment.SetIndent(1)
                .Border.SetTopBorder(XLBorderStyleValues.Thin)
                .Border.SetTopBorderColor(BorderMedium)
                .Border.SetBottomBorder(XLBorderStyleValues.Thin)
                .Border.SetBottomBorderColor(BorderLight);
            sheet.Row(row).Height = 20;

            foreach (var note in table.Notes)
            {
                row++;
                var noteRange = sheet.Range(row, 1, row, totalCols).Merge();
                var text = "• " + note;
                sheet.Cell(row, 1).SetValue(text);
                noteRange.Style.Font.SetFontSize(9).Font.SetFontColor(MutedText)
                    .Fill.SetBackgroundColor(XLColor.White)
                    .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Left)
                    .Alignment.SetVertical(XLAlignmentVerticalValues.Center)
                    .Alignment.SetIndent(1)
                    .Alignment.SetWrapText();
                sheet.Row(row).Height = WrappedHeight(text, totalSheetWidth, 18);
            }

            row = WriteSpacerRow(sheet, row + 1, totalCols, 6);
        }

        row++;
        var footerRange = sheet.Range(row, 1, row, totalCols).Merge();
        sheet.Cell(row, 1).SetValue($"{ReportFormat.CompanyName}  •  {ReportFormat.ApplicationName}  •  Confidential — Internal Use Only");
        footerRange.Style.Font.SetItalic().Font.SetFontSize(8.5).Font.SetFontColor(SoftText)
            .Fill.SetBackgroundColor(XLColor.White)
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center)
            .Alignment.SetVertical(XLAlignmentVerticalValues.Center)
            .Border.SetTopBorder(XLBorderStyleValues.Thin)
            .Border.SetTopBorderColor(BorderMedium);
        sheet.Row(row).Height = 20;

        // Place logo AFTER final column widths and row heights with Move placement so aspect ratio is never distorted.
        using (var logoStream = new MemoryStream(LogoBytes.Value, writable: false))
        {
            var picture = sheet.AddPicture(logoStream, "IIPLLogo");
            picture.MoveTo(sheet.Cell(1, 1), 8, 8);
            picture.WithSize(153, 44);
            picture.Placement = XLPicturePlacement.Move;
        }

        sheet.PageSetup.SetPageOrientation(XLPageOrientation.Landscape).SetPagesWide(1).SetPagesTall(0);
        sheet.PageSetup.SetRowsToRepeatAtTop(headerRow, headerRow);
        sheet.PageSetup.Margins.SetTop(0.4).SetBottom(0.5).SetLeft(0.4).SetRight(0.4);
        sheet.PageSetup.Footer.Left.AddText($"{ReportFormat.CompanyName} — {ReportFormat.ApplicationName}");
        var rightFooter = sheet.PageSetup.Footer.Right;
        rightFooter.AddText("Page ");
        rightFooter.AddText(XLHFPredefinedText.PageNumber);
        rightFooter.AddText(" of ");
        rightFooter.AddText(XLHFPredefinedText.NumberOfPages);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static int WriteSpacerRow(IXLWorksheet sheet, int row, int totalCols, double height)
    {
        var spacer = sheet.Range(row, 1, row, totalCols).Merge();
        spacer.Style.Fill.SetBackgroundColor(XLColor.White);
        sheet.Row(row).Height = height;
        return row;
    }

    private static int WriteMetadataRow(IXLWorksheet sheet, int row, int totalCols, string label, string value)
    {
        sheet.Row(row).Height = 20;
        if (totalCols >= 2)
        {
            var labelCell = sheet.Cell(row, 1);
            labelCell.SetValue(label);
            labelCell.Style.Font.SetBold().Font.SetFontSize(9.5).Font.SetFontColor(HeaderNavy)
                .Fill.SetBackgroundColor(MetaLabelBg)
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Left)
                .Alignment.SetVertical(XLAlignmentVerticalValues.Center)
                .Alignment.SetIndent(1)
                .Border.SetBottomBorder(XLBorderStyleValues.Thin)
                .Border.SetBottomBorderColor(BorderLight)
                .Border.SetRightBorder(XLBorderStyleValues.Thin)
                .Border.SetRightBorderColor(BorderLight);

            var valueRange = sheet.Range(row, 2, row, totalCols).Merge();
            sheet.Cell(row, 2).SetValue(value);
            valueRange.Style.Font.SetFontSize(9.5).Font.SetFontColor(BodyText)
                .Fill.SetBackgroundColor(XLColor.White)
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Left)
                .Alignment.SetVertical(XLAlignmentVerticalValues.Center)
                .Alignment.SetIndent(1)
                .Alignment.SetWrapText()
                .Border.SetBottomBorder(XLBorderStyleValues.Thin)
                .Border.SetBottomBorderColor(BorderLight);
        }
        else
        {
            var cell = sheet.Cell(row, 1);
            cell.SetValue($"{label}: {value}");
            cell.Style.Font.SetFontSize(9.5).Font.SetFontColor(BodyText)
                .Fill.SetBackgroundColor(MetaLabelBg)
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Left)
                .Alignment.SetVertical(XLAlignmentVerticalValues.Center)
                .Alignment.SetWrapText()
                .Border.SetBottomBorder(XLBorderStyleValues.Thin)
                .Border.SetBottomBorderColor(BorderLight);
        }

        return row;
    }

    private static XLAlignmentHorizontalValues HorizontalAlignmentFor(ReportValueKind kind) => kind switch
    {
        ReportValueKind.Count or ReportValueKind.Hours or ReportValueKind.Percent => XLAlignmentHorizontalValues.Right,
        ReportValueKind.Date or ReportValueKind.YesNo => XLAlignmentHorizontalValues.Center,
        _ => XLAlignmentHorizontalValues.Left,
    };

    private static double WrappedHeight(string text, double widthChars, double minHeight)
    {
        var usableChars = Math.Max((int)(widthChars * 0.92), 20);
        var lines = Math.Max(1, (int)Math.Ceiling(text.Length / (double)usableChars));
        return Math.Max(minHeight, lines * 14.5 + 6);
    }

    private static byte[] LoadEmbeddedLogo()
    {
        using var stream = typeof(ClosedXmlExcelExporter).Assembly.GetManifestResourceStream(LogoResourceName)
            ?? throw new InvalidOperationException($"Embedded logo resource '{LogoResourceName}' was not found.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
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
                cell.Style.NumberFormat.SetFormat(kind == ReportValueKind.Percent ? "0\"%\"" : "#,##0");
                return;
            case decimal m:
                cell.SetValue(m);
                cell.Style.NumberFormat.SetFormat(kind switch
                {
                    ReportValueKind.Percent => m == decimal.Truncate(m) ? "0\"%\"" : "0.0\"%\"",
                    ReportValueKind.Hours => "0.00",
                    _ => "#,##0.##",
                });
                return;
            case string s:
                cell.SetValue(s);
                return;
            default:
                cell.SetValue(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
        }
    }

    /// <summary>Excel sheet names: at most 31 characters, none of : \ / ? * [ ].</summary>
    private static string SheetName(string title)
    {
        var clean = new string([.. title.Where(ch => ch is not (':' or '\\' or '/' or '?' or '*' or '[' or ']'))]).Trim();
        return clean.Length switch { 0 => "Report", > 31 => clean[..31], _ => clean };
    }
}
