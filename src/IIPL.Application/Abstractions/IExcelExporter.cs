using IIPL.Application.ProjectReports;

namespace IIPL.Application.Abstractions;

/// <summary>Writes a report table to an .xlsx workbook (Phase 2, Step 9). Implemented in Infrastructure with ClosedXML.</summary>
public interface IExcelExporter
{
    byte[] Export(ReportTable table);
}
