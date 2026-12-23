using System.Globalization;
using ClosedXML.Excel;
using FWU.Exam.Management.Application.DTOs;

namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// The marks ledger as an Excel workbook in the FWUEMIS layout (VwLedgerDetail): title
/// rows, a two-row header with each subject over PR, IR, TH, T, G, GP, CHr and GV, one row
/// per student with S.N., symbol number, registration number and name, then Total, Credits,
/// Grade Value, SGPA and Result. A mark not entered is a blank cell; a mark status shows
/// its token. This is not the result import layout: see ExamResultImportService for that.
/// </summary>
public static class MarksLedgerExcelExporter
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static readonly string[] BlockColumns = ["PR", "IR", "TH", "T", "G", "GP", "CHr", "GV"];
    private const int LeadColumns = 4;
    private const int TrailColumns = 5;

    public static byte[] Build(ExamMarksLedgerDto ledger)
    {
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Ledger");

        var subjects = ledger.Subjects;
        var totalColumns = LeadColumns + subjects.Count * BlockColumns.Length + TrailColumns;

        ws.Cell(1, 1).Value = "Far Western University";
        ws.Cell(2, 1).Value = $"Marks Ledger: {ledger.ExamScheduleName}";
        ws.Cell(3, 1).Value = string.Join("   ", new[]
        {
            $"Program: {ledger.ProgramName}",
            $"Level: {ledger.LevelName}",
            $"Semester: {ledger.SemesterName}",
            $"Academic Year: {ledger.AcademicYearName}",
            $"Exam Type: {ledger.ExamTypeName}"
        });
        ws.Cell(4, 1).Value = string.IsNullOrWhiteSpace(ledger.CollegeCode)
            ? $"College: {ledger.CollegeName}"
            : $"College: {ledger.CollegeName} ({ledger.CollegeCode})";
        ws.Cell(5, 1).Value = $"Generated {ledger.GeneratedAtUtc:yyyy-MM-dd HH:mm} UTC. Students: {ledger.Students.Count}. Subjects without marks: {ledger.SubjectsWithoutMarks}.";
        for (var row = 1; row <= 5; row++)
        {
            ws.Range(row, 1, row, Math.Max(totalColumns, 8)).Merge();
            ws.Cell(row, 1).Style.Font.Bold = row <= 2;
            ws.Cell(row, 1).Style.Font.FontSize = row == 1 ? 14 : row == 2 ? 12 : 10;
        }

        const int header1 = 7;
        const int header2 = 8;

        string[] lead = ["S.N.", "Symbol No.", "Registration No.", "Student Name"];
        for (var i = 0; i < lead.Length; i++)
        {
            ws.Cell(header1, i + 1).Value = lead[i];
            ws.Range(header1, i + 1, header2, i + 1).Merge();
        }

        var column = LeadColumns + 1;
        foreach (var subject in subjects)
        {
            ws.Cell(header1, column).Value = subject.SubjectCode;
            ws.Cell(header1, column).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            var sub = ws.Range(header1, column, header1, column + BlockColumns.Length - 1).Merge();
            sub.Style.Fill.BackgroundColor = XLColor.FromHtml("#dbeafe");
            for (var i = 0; i < BlockColumns.Length; i++)
                ws.Cell(header2, column + i).Value = BlockColumns[i];
            column += BlockColumns.Length;
        }

        string[] trail = ["Total", "Credits", "Grade Value", "SGPA", "Result"];
        for (var i = 0; i < trail.Length; i++)
        {
            ws.Cell(header1, column + i).Value = trail[i];
            ws.Range(header1, column + i, header2, column + i).Merge();
        }

        var headerRange = ws.Range(header1, 1, header2, totalColumns);
        headerRange.Style.Font.Bold = true;
        headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        headerRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        headerRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        ws.Range(header1, 1, header2, LeadColumns).Style.Fill.BackgroundColor = XLColor.FromHtml("#e5e7eb");
        ws.Range(header1, column, header2, totalColumns).Style.Fill.BackgroundColor = XLColor.FromHtml("#e5e7eb");

        var excelRow = header2 + 1;
        var serial = 0;
        foreach (var student in ledger.Students)
        {
            serial++;
            ws.Cell(excelRow, 1).Value = serial;
            SetText(ws.Cell(excelRow, 2), student.ExamRollNo);
            SetText(ws.Cell(excelRow, 3), student.RegistrationNo);
            SetText(ws.Cell(excelRow, 4), student.FullName);

            var col = LeadColumns + 1;
            foreach (var subject in subjects)
            {
                var marks = student.For(subject.SubjectCode);
                if (marks == null)
                {
                    ws.Range(excelRow, col, excelRow, col + BlockColumns.Length - 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#f3f4f6");
                }
                else
                {
                    SetMark(ws.Cell(excelRow, col), marks.Practical, marks.PracticalText);
                    SetMark(ws.Cell(excelRow, col + 1), marks.Internal, marks.InternalText);
                    SetMark(ws.Cell(excelRow, col + 2), marks.Theory, marks.TheoryText);
                    SetNumber(ws.Cell(excelRow, col + 3), marks.Total);
                    SetText(ws.Cell(excelRow, col + 4), marks.Grade);
                    SetNumber(ws.Cell(excelRow, col + 5), marks.GradePoint);
                    SetNumber(ws.Cell(excelRow, col + 6), marks.CreditHours);
                    SetNumber(ws.Cell(excelRow, col + 7), marks.GradeValue);
                }
                col += BlockColumns.Length;
            }

            SetNumber(ws.Cell(excelRow, col), student.Total);
            SetNumber(ws.Cell(excelRow, col + 1), student.TotalCredits);
            SetNumber(ws.Cell(excelRow, col + 2), student.TotalGradeValue);
            var sgpa = student.PublishedSgpa ?? student.ComputedSgpa?.ToString("0.00", CultureInfo.InvariantCulture);
            SetText(ws.Cell(excelRow, col + 3), sgpa);
            SetText(ws.Cell(excelRow, col + 4), student.StudentResult);

            excelRow++;
        }

        if (ledger.Students.Count > 0)
        {
            var body = ws.Range(header2 + 1, 1, excelRow - 1, totalColumns);
            body.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            body.Style.Border.InsideBorder = XLBorderStyleValues.Hair;
            body.Style.Font.FontSize = 9;
        }

        ws.SheetView.FreezeRows(header2);
        ws.SheetView.FreezeColumns(LeadColumns);
        ws.Columns(1, totalColumns).AdjustToContents(header2, Math.Max(header2 + 1, excelRow - 1));
        ws.Column(4).Width = Math.Max(ws.Column(4).Width, 24);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void SetText(IXLCell cell, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        cell.Style.NumberFormat.Format = "@";
        cell.Value = value;
    }

    /// <summary>A mark cell: the number, or the mark status token (Abs, Exp, NQ, WH), or blank.</summary>
    private static void SetMark(IXLCell cell, float? number, string text)
    {
        if (number.HasValue) cell.Value = Math.Round((double)number.Value, 2);
        else if (!string.IsNullOrEmpty(text)) SetText(cell, text);
    }

    private static void SetNumber(IXLCell cell, float? value)
    {
        if (value.HasValue) cell.Value = Math.Round((double)value.Value, 2);
    }

    private static void SetNumber(IXLCell cell, decimal? value)
    {
        if (value.HasValue) cell.Value = Math.Round((double)value.Value, 2);
    }
}
