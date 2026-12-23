using System.Globalization;
using ClosedXML.Excel;
using FWU.Exam.Management.Application.DTOs;

namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// The Result Summary report as a workbook: a title, the filters in words, one row per exam
/// schedule and college, and a totals row. Numbers stay numbers so the sheet can be summed.
/// </summary>
public static class ResultSummaryExcelExporter
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static readonly string[] Headers =
    [
        "Academic Year", "Level", "Faculty", "Program", "Semester", "Exam Type", "Exam Schedule", "College Code", "College",
        "Forms", "Appeared", "Passed", "Failed", "Pending", "Pass %"
    ];

    public static byte[] Build(ResultSummaryReportDto report, string filterDescription)
    {
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Result Summary");

        ws.Cell(1, 1).Value = "Result Summary";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(2, 1).Value = string.IsNullOrWhiteSpace(filterDescription) ? "All exams" : filterDescription;
        ws.Cell(3, 1).Value = "Generated " + report.GeneratedAtUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";

        const int headerRow = 5;
        for (var c = 0; c < Headers.Length; c++)
        {
            var cell = ws.Cell(headerRow, c + 1);
            cell.Value = Headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.LightGray;
        }

        var row = headerRow + 1;
        foreach (var line in report.Rows)
        {
            ws.Cell(row, 1).Value = line.AcademicYearName;
            ws.Cell(row, 2).Value = line.LevelName;
            ws.Cell(row, 3).Value = line.FacultyName;
            ws.Cell(row, 4).Value = line.ProgramName;
            ws.Cell(row, 5).Value = line.SemesterName;
            ws.Cell(row, 6).Value = line.ExamTypeName;
            ws.Cell(row, 7).Value = line.ExamScheduleName;
            ws.Cell(row, 8).Value = line.CollegeCode;
            ws.Cell(row, 9).Value = line.CollegeName;
            ws.Cell(row, 10).Value = line.Forms;
            ws.Cell(row, 11).Value = line.Appeared;
            ws.Cell(row, 12).Value = line.Passed;
            ws.Cell(row, 13).Value = line.Failed;
            ws.Cell(row, 14).Value = line.Pending;
            if (line.PassPercent.HasValue)
                ws.Cell(row, 15).Value = (double)line.PassPercent.Value;
            row++;
        }

        ws.Cell(row, 1).Value = "Total";
        ws.Cell(row, 10).Value = report.TotalForms;
        ws.Cell(row, 11).Value = report.TotalAppeared;
        ws.Cell(row, 12).Value = report.TotalPassed;
        ws.Cell(row, 13).Value = report.TotalFailed;
        ws.Cell(row, 14).Value = report.TotalPending;
        if (report.TotalPassPercent.HasValue)
            ws.Cell(row, 15).Value = (double)report.TotalPassPercent.Value;
        ws.Range(row, 1, row, Headers.Length).Style.Font.Bold = true;

        ws.Range(headerRow + 1, 15, row, 15).Style.NumberFormat.Format = "0.00";
        ws.SheetView.FreezeRows(headerRow);
        ws.Columns(1, Headers.Length).AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}
