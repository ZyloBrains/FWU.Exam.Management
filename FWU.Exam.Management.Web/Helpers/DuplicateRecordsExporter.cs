using ClosedXML.Excel;
using FWU.Exam.Management.Application.DTOs;

namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// The Duplicate Records report as a workbook: one sheet per kind of record, one row per
/// duplicate row, with the shared key in the first column so a sheet can be sorted or
/// filtered by it.
/// </summary>
public static class DuplicateRecordsExporter
{
    public static byte[] BuildExcel(DuplicateRecordsReportDto report)
    {
        using var workbook = new XLWorkbook();

        WriteSheet(workbook, "Exam Forms",
            ["Key (student/exam)", "Form Id", "Registration No.", "Student", "Exam Schedule", "College", "Status", "Symbol No.", "Created", "Has Admit Card", "Active Results"],
            report.ExamForms.Select(r => new object?[]
            {
                r.GroupKey, r.Id, r.RegistrationNumber, r.StudentName, r.ExamScheduleName, r.CollegeName,
                RegistrationStatusOptions.Label(r.Status), r.SymbolNumber, r.RegistrationDate?.ToString("yyyy-MM-dd"),
                r.HasAdmitCard ? "Yes" : "No", r.ResultCount
            }));

        WriteSheet(workbook, "Subject Results",
            ["Key (form/subject)", "Result Id", "Form Id", "Symbol No.", "Exam Schedule", "Subject Code", "Subject", "Theory", "Practical", "Grade", "Submitted"],
            report.SubjectResults.Select(r => new object?[]
            {
                r.GroupKey, r.Id, r.ExamRegistrationId, r.SymbolNumber, r.ExamScheduleName, r.SubjectCode, r.SubjectName,
                r.TheoryMarks, r.PracticalMarks, r.GradeLetter, r.IsSubmitted ? "Yes" : "No"
            }));

        WriteSheet(workbook, "Admit Cards",
            ["Key (form)", "Card Id", "Form Id", "Card No.", "Exam Schedule", "Registration No.", "Symbol No.", "Generated", "Downloaded"],
            report.AdmitCards.Select(r => new object?[]
            {
                r.GroupKey, r.Id, r.ExamRegistrationId, r.AdmitCardNumber, r.ExamScheduleName, r.RegistrationNumber,
                r.ExamRollNo, r.GeneratedDate.ToString("yyyy-MM-dd"), r.IsDownloaded ? "Yes" : "No"
            }));

        WriteSheet(workbook, "Enrolments",
            ["Key (admission/semester)", "Enrolment Id", "Admission Id", "Student", "Registration No.", "Program", "Semester", "Academic Year", "Status", "Enrolled"],
            report.Enrollments.Select(r => new object?[]
            {
                r.GroupKey, r.Id, r.StudentAdmissionId, r.StudentName, r.RegistrationNumber, r.ProgramName,
                r.SemesterName, r.AcademicYearName, r.EnrollmentStatus, r.EnrolledDate.ToString("yyyy-MM-dd")
            }));

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void WriteSheet(XLWorkbook workbook, string name, string[] headers, IEnumerable<object?[]> rows)
    {
        var ws = workbook.Worksheets.Add(name);
        for (var c = 0; c < headers.Length; c++)
        {
            ws.Cell(1, c + 1).Value = headers[c];
            ws.Cell(1, c + 1).Style.Font.Bold = true;
            ws.Cell(1, c + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#F3F4F6");
        }

        var rowNumber = 2;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++)
            {
                var cell = ws.Cell(rowNumber, c + 1);
                switch (row[c])
                {
                    case null: break;
                    case int i: cell.Value = i; break;
                    case float f: cell.Value = f; break;
                    default: cell.Value = row[c]!.ToString(); break;
                }
            }
            rowNumber++;
        }

        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, 1, headers.Length).SetAutoFilter();
        // The sheets are small (a few thousand rows at most), so sizing the columns is cheap.
        ws.Columns(1, headers.Length).AdjustToContents();
    }
}
