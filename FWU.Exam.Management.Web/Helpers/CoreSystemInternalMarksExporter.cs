using System.Globalization;
using System.Text.RegularExpressions;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Enums;
using NPOI.HSSF.UserModel;

namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// The internal marks of one exam, at one or more colleges, as the file the core system
/// (EMIS) reads in Marks Import (Multiple Subject): an .xls workbook whose sheet is named
/// Sheet1, one row per student, the subject codes in SUB1..SUB12 and the internal mark of
/// each subject beside it in IR1..IR12. Every cell is text, because the driver EMIS reads
/// with drops the values of a column that mixes numbers and text.
///
/// final1..12 and PR1..12 are not internal marks and stay blank. This application's ids are
/// left out: the core system numbers its forms, exams and colleges differently.
/// </summary>
public static partial class CoreSystemInternalMarksExporter
{
    public const string ContentType = "application/vnd.ms-excel";
    public const string SheetName = "Sheet1";

    /// <summary>The number of subjects the layout has room for.</summary>
    public const int SubjectSlots = 12;

    /// <summary>The columns of the sheet, in the core system's order.</summary>
    public static readonly string[] Columns =
    [
        "RegNo", "SymbolNo", "Name", "CollegeCode", "Gender", "ExamType", "ProgramCode", "ProgramName", "CenterCode",
        .. Enumerable.Range(1, SubjectSlots).SelectMany(n => new[] { $"SUB{n}", $"IR{n}" }),
        .. Enumerable.Range(1, SubjectSlots).Select(n => $"final{n}"),
        .. Enumerable.Range(1, SubjectSlots).Select(n => $"PR{n}"),
        "Batch"
    ];

    private static readonly Dictionary<string, int> ColumnIndexes =
        Columns.Select((name, index) => (name, index)).ToDictionary(c => c.name, c => c.index);

    /// <summary>The Engineering programs, whose older subjects the core system codes differently (Civil, Computer, Architecture).</summary>
    private static readonly HashSet<string> EngineeringPrograms = new(StringComparer.OrdinalIgnoreCase) { "L092", "L117", "L118" };

    /// <summary>Computer (L117) subjects the core system keeps with a space although they are not a practical part.</summary>
    private static readonly HashSet<string> SpacedComputerCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "CE482", "CT126", "CT233", "ME111", "ME111N", "SH112", "SH112N", "SH231", "SH241", "SH246", "SH351"
    };

    public static string FileBaseName(IReadOnlyList<ExamMarksLedgerDto> ledgers) => ledgers.Count == 1
        ? $"Internal{ledgers[0].FileBaseName}"
        : $"InternalMarks_{ledgers.FirstOrDefault()?.ExamScheduleName}_AllColleges";

    /// <param name="ledgers">The exam's marks, one ledger per college.</param>
    /// <exception cref="InvalidOperationException">There is no college to list, or a student has more subjects than the layout holds.</exception>
    public static byte[] Build(IReadOnlyList<ExamMarksLedgerDto> ledgers)
    {
        if (ledgers.Count == 0)
            throw new InvalidOperationException("No college has exam forms for this exam.");

        using var workbook = new HSSFWorkbook();
        var sheet = workbook.CreateSheet(SheetName);
        var header = sheet.CreateRow(0);
        for (var i = 0; i < Columns.Length; i++)
            header.CreateCell(i).SetCellValue(Columns[i]);

        var rowIndex = 0;
        foreach (var (ledger, student) in ledgers.SelectMany(l => l.Students.Select(s => (l, s))))
        {
            var subjects = student.Subjects.SelectMany(s => SubjectCells(ledger, s)).ToList();
            if (subjects.Count > SubjectSlots)
            {
                throw new InvalidOperationException(
                    $"{student.FullName} ({student.RegistrationNo}) has {subjects.Count} subjects; the core system layout has room for {SubjectSlots}.");
            }

            var row = sheet.CreateRow(++rowIndex);
            Text("RegNo", student.RegistrationNo);
            Text("SymbolNo", student.ExamRollNo);
            Text("Name", student.FullName);
            Text("CollegeCode", ledger.CollegeCode);
            Text("Gender", student.Gender);
            Text("ExamType", ledger.ExamTypeName);
            Text("ProgramCode", ledger.ProgramCode);
            Text("ProgramName", ledger.ProgramName);
            Text("CenterCode", student.CenterCode ?? ledger.CollegeCode);
            Text("Batch", Batch(ledger, student));

            for (var i = 0; i < subjects.Count; i++)
            {
                Text($"SUB{i + 1}", subjects[i].Code);
                Text($"IR{i + 1}", subjects[i].Internal);
            }

            void Text(string column, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    row.CreateCell(ColumnIndexes[column]).SetCellValue(value.Trim());
            }
        }

        using var stream = new MemoryStream();
        workbook.Write(stream, leaveOpen: true);
        return stream.ToArray();
    }

    /// <summary>
    /// The codes the core system holds a subject under. This application has one entry for a
    /// subject; for the older Engineering subjects (three digits, such as EX242N) the core
    /// system has EX242N for theory and internal, and EX 242N, with a space, for the
    /// practical part. All other subjects, the new four digit ones included, have one code.
    /// </summary>
    public static IReadOnlyList<string> CoreSystemCodes(string? programCode, string subjectCode, bool hasMainPart, bool hasPractical)
    {
        var code = subjectCode.Trim();
        var match = OldCode().Match(code);
        if (!hasMainPart || !match.Success || !EngineeringPrograms.Contains(programCode?.Trim() ?? ""))
            return [code];

        var joined = match.Groups[1].Value + match.Groups[2].Value;
        var spaced = $"{match.Groups[1].Value} {match.Groups[2].Value}";
        if (string.Equals(programCode!.Trim(), "L117", StringComparison.OrdinalIgnoreCase) && SpacedComputerCodes.Contains(joined))
            return [spaced];

        return hasPractical ? [joined, spaced] : [joined];
    }

    private static IEnumerable<(string Code, string? Internal)> SubjectCells(ExamMarksLedgerDto ledger, ExamMarksLedgerMarksDto marks)
    {
        var subject = ledger.Subjects.FirstOrDefault(s => string.Equals(s.SubjectCode, marks.SubjectCode, StringComparison.OrdinalIgnoreCase));
        var codes = CoreSystemCodes(ledger.ProgramCode, marks.SubjectCode,
            subject is null || subject.HasTheory || subject.HasInternal, subject?.HasPractical == true);

        // The internal mark belongs to the first code; the practical part has none.
        return codes.Select((code, index) => (code, index == 0 ? InternalText(marks) : null));
    }

    /// <summary>The mark as the core system writes it: two digits at least (05, 00); blank when not entered, never 0.</summary>
    private static string? InternalText(ExamMarksLedgerMarksDto marks)
    {
        if (marks.InternalStatus != MarkStatus.Normal)
            return MarkStatusRules.Token(marks.InternalStatus);
        if (!marks.Internal.HasValue)
            return null;

        var value = Math.Round((decimal)marks.Internal.Value, 2, MidpointRounding.AwayFromZero);
        return value.ToString(value == decimal.Truncate(value) ? "00" : "0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The Engineering office's batch is the student's intake year; the other office's
    /// workbook has the year of the exam session there.
    /// </summary>
    private static string Batch(ExamMarksLedgerDto ledger, ExamMarksLedgerStudentDto student)
    {
        var examYear = ledger.ExamStartDate?.Year.ToString(CultureInfo.InvariantCulture) ?? ledger.AcademicYearName;
        return EngineeringPrograms.Contains(ledger.ProgramCode ?? "")
            ? student.IntakeYearName ?? ledger.AcademicYearName
            : examYear;
    }

    [GeneratedRegex(@"^([A-Za-z]+)\s*(\d{3}[Nn]?)$")]
    private static partial Regex OldCode();
}
