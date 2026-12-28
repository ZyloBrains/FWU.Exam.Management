using System.Globalization;
using ClosedXML.Excel;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Enums;

namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// The marks of one exam at one college as a workbook for the office's core system: the
/// EMIS the exam offices keep beside this application (FWUEMIS at the Controller Office,
/// FOEEMIS at the Engineering office; both have the same tables). One sheet per EMIS table
/// the file feeds, under that table's column names: ExamRegistration (one row per exam
/// form) and ExamSubjectAndMarksRegistration (one row per form and subject).
///
/// The two systems number their rows independently, so nothing is referred to by id: a
/// student is the registration number, a form the symbol number with the academic year,
/// year, part and exam type, a subject its code. Every cell is text, as the EMIS columns
/// are, so a column that holds both numbers and tokens (45, Abs) reads the same through
/// any Excel import. The application only writes the file; loading it is done on the core
/// system's side.
/// </summary>
public static class CoreSystemMarksExporter
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public const string FormsSheetName = "ExamRegistration";
    public const string MarksSheetName = "ExamSubjectAndMarksRegistration";
    public const string NotesSheetName = "Notes";

    /// <summary>Columns of the ExamRegistration sheet, in order.</summary>
    public static readonly string[] FormColumns =
    [
        "SourceFormId", "RegistrationNo", "StudentName", "ProgramCode", "CollegeCode",
        "AcademicYear", "Year", "Part", "ExamTypeID", "ExamType", "ExamRollNo",
        "IsBack", "IsWithHeld", "RegistrationDate", "SGPA", "ResultStatus",
        "IsResultConfirm", "ResultConfirmDate", "Remarks", "SubjectCount"
    ];

    /// <summary>Columns of the ExamSubjectAndMarksRegistration sheet, in order.</summary>
    public static readonly string[] MarksColumns =
    [
        "SourceFormId", "RegistrationNo", "ExamRollNo", "AcademicYear", "Year", "Part",
        "ExamTypeID", "ProgramCode", "CollegeCode", "SubjectCode", "SubjectName",
        "PracticalMarks", "InternalMarks", "ObtainedMarks", "GradeLetter", "GradePoint"
    ];

    private static readonly string[] Roman = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X"];

    /// <summary>Nepal has one fixed offset from UTC and no daylight saving.</summary>
    private static readonly TimeSpan NepalOffset = new(5, 45, 0);

    /// <summary>The exam marks file name with the layout named in it; the caller still cleans it.</summary>
    public static string FileBaseName(ExamMarksLedgerDto ledger)
    {
        const string marksPrefix = "Marks_";
        var name = ledger.FileBaseName;
        return name.StartsWith(marksPrefix, StringComparison.Ordinal)
            ? $"CoreSystemMarks_{name[marksPrefix.Length..]}"
            : $"CoreSystemMarks_{name}";
    }

    /// <summary>
    /// The EMIS year and part of a semester: semester 1 is year I part I, semester 2 year I
    /// part II, semester 3 year II part I, and so on (the rule the FWUEMIS import reads the
    /// other way). Blank when the exam names no semester.
    /// </summary>
    public static (string Year, string Part) YearPart(int? semesterNumber)
    {
        if (semesterNumber is not > 0) return ("", "");

        var year = (semesterNumber.Value + 1) / 2;
        return (year <= Roman.Length ? Roman[year - 1] : year.ToString(CultureInfo.InvariantCulture),
                semesterNumber.Value % 2 == 1 ? "I" : "II");
    }

    public static byte[] Build(ExamMarksLedgerDto ledger)
    {
        using var workbook = new XLWorkbook();

        var forms = workbook.Worksheets.Add(FormsSheetName);
        var marks = workbook.Worksheets.Add(MarksSheetName);
        WriteHeader(forms, FormColumns);
        WriteHeader(marks, MarksColumns);

        var subjectNames = ledger.Subjects
            .GroupBy(s => s.SubjectCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().SubjectName, StringComparer.OrdinalIgnoreCase);
        var examTypeId = ledger.ExamTypeId > 0 ? ledger.ExamTypeId.ToString(CultureInfo.InvariantCulture) : "";

        var formRow = 1;
        var marksRow = 1;
        foreach (var student in ledger.Students)
        {
            var formId = student.ExamRegistrationId.ToString(CultureInfo.InvariantCulture);
            var (year, part) = YearPartOf(student, ledger.SemesterNumber);

            WriteRow(forms, ++formRow,
            [
                formId,
                student.RegistrationNo,
                student.FullName,
                ledger.ProgramCode,
                ledger.CollegeCode,
                ledger.AcademicYearName,
                year,
                part,
                examTypeId,
                ledger.ExamTypeName,
                student.ExamRollNo,
                Bit(IsBack(student, ledger.ExamTypeId)),
                Bit(student.IsWithHeld),
                LocalTime(student.RegistrationDate, student.IsLegacyForm)?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                Sgpa(student),
                ResultStatus(student),
                Bit(student.IsResultConfirmed),
                LocalTime(student.ResultConfirmedDate, student.IsLegacyForm)?.ToString("MM/dd/yyyy h:mm:ss tt", CultureInfo.InvariantCulture),
                student.FormRemarks,
                student.Subjects.Count.ToString(CultureInfo.InvariantCulture)
            ]);

            foreach (var subject in student.Subjects)
            {
                WriteRow(marks, ++marksRow,
                [
                    formId,
                    student.RegistrationNo,
                    student.ExamRollNo,
                    ledger.AcademicYearName,
                    year,
                    part,
                    examTypeId,
                    ledger.ProgramCode,
                    ledger.CollegeCode,
                    subject.SubjectCode,
                    subjectNames.GetValueOrDefault(subject.SubjectCode),
                    MarkText(subject.Practical, subject.PracticalStatus),
                    MarkText(subject.Internal, subject.InternalStatus),
                    MarkText(subject.Theory, subject.TheoryStatus),
                    subject.Grade,
                    (subject.LegacyGradePoint ?? subject.GradePoint)?.ToString("0.00", CultureInfo.InvariantCulture)
                ]);
            }
        }

        Finish(forms, FormColumns.Length, formRow);
        Finish(marks, MarksColumns.Length, marksRow);
        WriteNotes(workbook.Worksheets.Add(NotesSheetName), ledger, formRow - 1, marksRow - 1);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    /// <summary>A form carried over from the EMIS keeps the year and part it had there.</summary>
    private static (string Year, string Part) YearPartOf(ExamMarksLedgerStudentDto student, int? semesterNumber) =>
        !string.IsNullOrWhiteSpace(student.LegacyYear) && !string.IsNullOrWhiteSpace(student.LegacyPart)
            ? (student.LegacyYear.Trim(), student.LegacyPart.Trim())
            : YearPart(semesterNumber);

    /// <summary>
    /// The EMIS now marks every form of a back paper exam (any type but Regular, id 1) as
    /// IsBack; its older forms are mixed, so one carried over from it keeps the flag it had.
    /// </summary>
    private static bool IsBack(ExamMarksLedgerStudentDto student, int examTypeId) =>
        student.IsLegacyForm ? student.IsBack : student.IsBack || examTypeId > 1;

    /// <summary>
    /// A mark as the EMIS stores it: the status token (Abs, Exp, NQ, WH), or the number
    /// with a whole mark under 10 as two digits (07), or nothing when it was not entered.
    /// </summary>
    private static string? MarkText(float? value, MarkStatus status)
    {
        if (status != MarkStatus.Normal) return MarkStatusRules.Token(status);
        if (!value.HasValue) return null;

        var mark = Math.Round((decimal)value.Value, 2, MidpointRounding.AwayFromZero);
        return mark == decimal.Truncate(mark)
            ? mark.ToString("00", CultureInfo.InvariantCulture)
            : mark.ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>The published SGPA, else the one stored on the form; two places, as the EMIS writes it.</summary>
    private static string? Sgpa(ExamMarksLedgerStudentDto student)
    {
        if (!string.IsNullOrWhiteSpace(student.PublishedSgpa))
        {
            return decimal.TryParse(student.PublishedSgpa, NumberStyles.Float, CultureInfo.InvariantCulture, out var published)
                ? published.ToString("0.00", CultureInfo.InvariantCulture)
                : student.PublishedSgpa.Trim();
        }

        return student.Sgpa?.ToString("0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Pass or Fail of the published result; before publishing, what the EMIS itself had
    /// recorded on a form carried over from it, else blank: marks alone are not a result.
    /// </summary>
    private static string? ResultStatus(ExamMarksLedgerStudentDto student) =>
        student.HasPublishedResult ? student.StudentResult : student.LegacyResultStatus;

    /// <summary>
    /// The application stores UTC; the EMIS stores Nepal time. A form carried over from
    /// the EMIS still holds the Nepal time it came with.
    /// </summary>
    private static DateTime? LocalTime(DateTime? value, bool isLegacyForm) =>
        value.HasValue && !isLegacyForm ? value.Value.Add(NepalOffset) : value;

    private static string Bit(bool value) => value ? "1" : "0";

    private static void WriteHeader(IXLWorksheet ws, string[] columns)
    {
        for (var i = 0; i < columns.Length; i++)
            ws.Cell(1, i + 1).Value = columns[i];

        var header = ws.Range(1, 1, 1, columns.Length);
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#e5e7eb");
    }

    private static void WriteRow(IXLWorksheet ws, int row, string?[] values)
    {
        for (var i = 0; i < values.Length; i++)
        {
            var cell = ws.Cell(row, i + 1);
            cell.Style.NumberFormat.Format = "@";
            if (!string.IsNullOrEmpty(values[i]))
                cell.Value = values[i];
        }
    }

    private static void Finish(IXLWorksheet ws, int columns, int lastRow)
    {
        ws.SheetView.FreezeRows(1);
        ws.Columns(1, columns).AdjustToContents(1, Math.Max(lastRow, 1));
    }

    private static void WriteNotes(IXLWorksheet ws, ExamMarksLedgerDto ledger, int formCount, int marksCount)
    {
        var (year, part) = YearPart(ledger.SemesterNumber);
        var dates = ledger.ExamStartDate.HasValue
            ? ledger.ExamEndDate.HasValue && ledger.ExamEndDate != ledger.ExamStartDate
                ? $"{ledger.ExamStartDate:yyyy-MM-dd} to {ledger.ExamEndDate:yyyy-MM-dd}"
                : $"{ledger.ExamStartDate:yyyy-MM-dd}"
            : "";

        (string Label, string Value)[] facts =
        [
            ("Exam", ledger.ExamScheduleName),
            ("Exam id in the application", ledger.ExamScheduleId.ToString(CultureInfo.InvariantCulture)),
            ("Exam dates (AD)", dates),
            ("Program", $"{ledger.ProgramName} ({ledger.ProgramCode})"),
            ("Semester", $"{ledger.SemesterName}: Year {year}, Part {part}"),
            ("Academic year", ledger.AcademicYearName),
            ("Exam type", $"{ledger.ExamTypeName} (ExamTypeID {ledger.ExamTypeId.ToString(CultureInfo.InvariantCulture)})"),
            ("College", $"{ledger.CollegeName} ({ledger.CollegeCode})"),
            ("Exam forms", formCount.ToString(CultureInfo.InvariantCulture)),
            ("Subject rows", marksCount.ToString(CultureInfo.InvariantCulture)),
            ("Subject rows without any mark", ledger.SubjectsWithoutMarks.ToString(CultureInfo.InvariantCulture)),
            ("Generated", $"{ledger.GeneratedAtUtc.Add(NepalOffset):yyyy-MM-dd HH:mm} Nepal time")
        ];

        string[] notes =
        [
            $"The sheets {FormsSheetName} and {MarksSheetName} are named after the EMIS tables they feed and use those tables' column names. Row 1 is the header. Every cell is text.",
            "Ids differ between the application and the EMIS, so each reference is a code: RegistrationNo is StudentRegistration.RegistrationNo, ProgramCode is Program.ProgramCode, CollegeCode is College.CollegeCode, AcademicYear is AcademicYear.AcademicYearName, SubjectCode is SubjectDetail.SubjectCode within the program, year and part.",
            "ExamTypeID is the same number in both systems: 1 Regular, 2 Partial, 3 Supplementary, 4 Chance. 5 (Special Chance) exists only in the application.",
            "A form is identified by RegistrationNo, AcademicYear, Year, Part, ExamTypeID and ExamRollNo (the symbol number). SourceFormId is the application's own id of the form: store it to recognise the same form when the exam is exported again.",
            "Each subject row repeats its form's key columns, so the marks sheet can be loaded on its own.",
            "PracticalMarks, InternalMarks and ObtainedMarks (theory) are written as the EMIS writes them: a number (a whole mark under 10 as two digits, 07), or Abs (absent), Exp (expelled), NQ (not qualified), WH (withheld). Blank means no mark has been entered, or the subject has no such component.",
            "GradeLetter and GradePoint are the application's, under the grading scheme of the exam: one point per grade letter. The EMIS grades by the mark, so its own point for the same letter can differ. A row that was first imported from the EMIS keeps the point it had there. SGPA and ResultStatus are filled once the result is published in the application.",
            "AcademicYear is the academic year the application holds for the exam's semester. For an exam set up in the application this can be the students' batch year, not the year of the exam session: check it against the exam name and dates above before choosing the AcademicYearID.",
            "Year and Part come from the semester number (semester 3 is Year II, Part I). A form that was first imported from the EMIS keeps the Year and Part it had there.",
            "IsBack is 1 on a form of an exam that is not Regular; a form that was first imported from the EMIS keeps the flag it had there. RegistrationDate and ResultConfirmDate are Nepal time.",
            "Not in the file: the second-entry (Confirm) columns, Rem, deviation and threshold values, and the exam centre. The marks are the ones entered and checked in the application."
        ];

        ws.Cell(1, 1).Value = "Exam marks for the core system (EMIS)";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 13;

        var row = 3;
        foreach (var (label, value) in facts)
        {
            ws.Cell(row, 1).Value = label;
            ws.Cell(row, 1).Style.Font.Bold = true;
            ws.Cell(row, 2).Style.NumberFormat.Format = "@";
            ws.Cell(row, 2).Value = value;
            row++;
        }

        row++;
        ws.Cell(row, 1).Value = "How to read the file";
        ws.Cell(row, 1).Style.Font.Bold = true;
        row++;
        foreach (var note in notes)
        {
            ws.Cell(row, 1).Value = note;
            ws.Range(row, 1, row, 2).Merge();
            ws.Cell(row, 1).Style.Alignment.WrapText = true;
            ws.Cell(row, 1).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            ws.Row(row).Height = 15 * Math.Max(1, (int)Math.Ceiling(note.Length / 120d));
            row++;
        }

        ws.Column(1).Width = 32;
        ws.Column(2).Width = 90;
    }
}
