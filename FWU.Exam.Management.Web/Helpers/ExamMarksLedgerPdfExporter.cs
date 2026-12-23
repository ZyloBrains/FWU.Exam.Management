using System.Globalization;
using FWU.Exam.Management.Application.DTOs;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// The exam marks ledger as a PDF: one row per student, the exam's subjects as
/// column groups (TH, IR, PR, T, G), then Total, SGPA and Remark. A mark that
/// has not been entered is a blank cell; a subject the student does not sit is
/// shaded grey. When the subjects do not fit across one page, they are split
/// into panels, each repeating the student columns.
/// </summary>
public static class ExamMarksLedgerPdfExporter
{
    public const string ContentType = "application/pdf";

    private const float PageMargin = 20;
    private const float SnWidth = 18;
    private const float RollWidth = 48;
    private const float RegistrationWidth = 72;
    private const float NameMinWidth = 90;
    private const float MarkWidth = 19;
    private const float GradeWidth = 16;
    private const float TotalWidth = 30;
    private const float SgpaWidth = 24;
    private const float RemarkWidth = 30;

    private const string HeaderBackground = "#E5E7EB";
    private const string NotTakenBackground = "#D1D5DB";
    private const string BrandColor = "#1a5276";

    private static readonly float StudentColumnsWidth = SnWidth + RollWidth + RegistrationWidth + NameMinWidth;
    private static readonly float TrailingColumnsWidth = TotalWidth + SgpaWidth + RemarkWidth;

    public static byte[] Build(ExamMarksLedgerDto ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);

        var subjectsWidth = ledger.Subjects.Sum(SubjectWidth);
        var a4Room = PageSizes.A4.Landscape().Width - 2 * PageMargin;
        var pageSize = StudentColumnsWidth + subjectsWidth + TrailingColumnsWidth <= a4Room
            ? PageSizes.A4.Landscape()
            : PageSizes.A3.Landscape();

        var room = pageSize.Width - 2 * PageMargin - StudentColumnsWidth - TrailingColumnsWidth;
        var panels = SplitIntoPanels(ledger.Subjects, room);

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(pageSize);
                page.Margin(PageMargin);
                page.DefaultTextStyle(x => x.FontSize(7).FontColor(Colors.Grey.Darken4));

                page.Header().Element(header => ComposeHeader(header, ledger));

                page.Content().PaddingTop(6).Column(column =>
                {
                    column.Item().PaddingBottom(4).Text(text =>
                    {
                        text.Span($"Students: {ledger.Students.Count}   ·   Subjects: {ledger.Subjects.Count}   ·   ");
                        text.Span($"Subjects with no marks entered: {ledger.SubjectsWithoutMarks} of {ledger.SubjectEntries}")
                            .SemiBold();
                    });

                    for (var index = 0; index < panels.Count; index++)
                    {
                        var panel = panels[index];
                        var isLast = index == panels.Count - 1;

                        if (index > 0)
                            column.Item().PageBreak();

                        if (panels.Count > 1)
                        {
                            var first = ledger.Subjects.IndexOf(panel[0]) + 1;
                            column.Item().PaddingBottom(3).Text(
                                    $"Part {index + 1} of {panels.Count}: subjects {first}–{first + panel.Count - 1} of {ledger.Subjects.Count}")
                                .Italic().FontColor(Colors.Grey.Darken2);
                        }

                        column.Item().Element(container => ComposeTable(container, ledger, panel, isLast));
                    }
                });

                page.Footer().Column(footer =>
                {
                    footer.Item().Text(
                            "Blank cell: mark not entered.   Grey cell: subject not taken by the student.   "
                            + "TH theory · IR internal · PR practical · T total · G grade. Full marks in brackets.")
                        .FontSize(6.5f).FontColor(Colors.Grey.Darken2);
                    footer.Item().PaddingTop(2).Row(row =>
                    {
                        row.RelativeItem().Text(
                                $"Generated {ledger.GeneratedAtUtc.AddMinutes(345).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} (Nepal time) · Far Western University - System Generated Report")
                            .FontSize(6.5f).FontColor(Colors.Grey.Darken2);
                        row.ConstantItem(80).AlignRight().Text(text =>
                        {
                            text.DefaultTextStyle(x => x.FontSize(6.5f).FontColor(Colors.Grey.Darken2));
                            text.Span("Page ");
                            text.CurrentPageNumber();
                            text.Span(" / ");
                            text.TotalPages();
                        });
                    });
                });
            });
        });

        return document.GeneratePdf();
    }

    private static void ComposeHeader(IContainer container, ExamMarksLedgerDto ledger)
    {
        container.Column(header =>
        {
            header.Item().AlignCenter().Text("Far Western University").FontSize(14).Bold().FontColor(BrandColor);
            header.Item().AlignCenter().Text("Exam Marks Ledger").FontSize(10).SemiBold();

            var exam = string.Join("  ·  ", new[]
            {
                ledger.ExamScheduleName,
                ledger.AcademicYearName,
                ledger.ProgramName,
                ledger.SemesterName,
                ledger.ExamTypeName
            }.Where(part => !string.IsNullOrWhiteSpace(part)));

            header.Item().AlignCenter().Text(exam).FontSize(8);

            var college = string.IsNullOrWhiteSpace(ledger.CollegeCode)
                ? ledger.CollegeName
                : $"{ledger.CollegeName} ({ledger.CollegeCode})";
            header.Item().AlignCenter().Text($"College: {college}").FontSize(8).SemiBold();
            header.Item().PaddingTop(4).LineHorizontal(0.8f).LineColor(BrandColor);
        });
    }

    private static void ComposeTable(
        IContainer container,
        ExamMarksLedgerDto ledger,
        IReadOnlyList<ExamMarksLedgerSubjectDto> subjects,
        bool withTrailingColumns)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(SnWidth);
                columns.ConstantColumn(RollWidth);
                columns.ConstantColumn(RegistrationWidth);
                columns.RelativeColumn();

                foreach (var subject in subjects)
                {
                    foreach (var _ in Components(subject))
                        columns.ConstantColumn(MarkWidth);
                    columns.ConstantColumn(MarkWidth);
                    columns.ConstantColumn(GradeWidth);
                }

                if (withTrailingColumns)
                {
                    columns.ConstantColumn(TotalWidth);
                    columns.ConstantColumn(SgpaWidth);
                    columns.ConstantColumn(RemarkWidth);
                }
            });

            table.Header(header =>
            {
                header.Cell().RowSpan(2).Element(HeaderCell).Text("SN");
                header.Cell().RowSpan(2).Element(HeaderCell).Text("Exam Roll No");
                header.Cell().RowSpan(2).Element(HeaderCell).Text("Registration No");
                header.Cell().RowSpan(2).Element(HeaderCell).Text("Student Name");

                foreach (var subject in subjects)
                {
                    header.Cell().ColumnSpan((uint)(Components(subject).Count + 2)).Element(HeaderCell).Column(cell =>
                    {
                        cell.Item().AlignCenter().Text(subject.SubjectCode).Bold();
                        if (!string.IsNullOrWhiteSpace(subject.SubjectName))
                            cell.Item().AlignCenter().Text(subject.SubjectName).FontSize(5.5f).ClampLines(2);
                    });
                }

                if (withTrailingColumns)
                {
                    header.Cell().RowSpan(2).Element(HeaderCell).Text("Total");
                    header.Cell().RowSpan(2).Element(HeaderCell).Text("SGPA");
                    header.Cell().RowSpan(2).Element(HeaderCell).Text("Remark");
                }

                foreach (var subject in subjects)
                {
                    foreach (var (label, fullMark) in Components(subject))
                    {
                        header.Cell().Element(HeaderCell).Column(cell =>
                        {
                            cell.Item().AlignCenter().Text(label);
                            if (fullMark.HasValue)
                                cell.Item().AlignCenter().Text($"({FormatMark(fullMark)})").FontSize(5.5f);
                        });
                    }

                    header.Cell().Element(HeaderCell).Text("T");
                    header.Cell().Element(HeaderCell).Text("G");
                }
            });

            var serial = 0;
            foreach (var student in ledger.Students)
            {
                serial++;

                table.Cell().Element(c => BodyCell(c)).AlignCenter().Text(serial.ToString(CultureInfo.InvariantCulture));
                table.Cell().Element(c => BodyCell(c)).Text(student.ExamRollNo ?? "");
                table.Cell().Element(c => BodyCell(c)).Text(student.RegistrationNo);
                table.Cell().Element(c => BodyCell(c)).Text(student.FullName);

                foreach (var subject in subjects)
                {
                    var marks = student.For(subject.SubjectCode);
                    var notTaken = marks == null;

                    foreach (var (label, _) in Components(subject))
                    {
                        // The number, or the FWUEMIS token (Abs, Exp, NQ, WH) when the component has a status.
                        var text = label switch
                        {
                            "TH" => marks?.TheoryText,
                            "IR" => marks?.InternalText,
                            _ => marks?.PracticalText
                        };
                        table.Cell().Element(c => BodyCell(c, notTaken)).AlignRight().Text(text ?? "");
                    }

                    table.Cell().Element(c => BodyCell(c, notTaken)).AlignRight().Text(FormatMark(marks?.Total)).SemiBold();
                    table.Cell().Element(c => BodyCell(c, notTaken)).AlignCenter().Text(marks?.Grade ?? "");
                }

                if (withTrailingColumns)
                {
                    table.Cell().Element(c => BodyCell(c)).AlignRight().Text(FormatMark(student.Total)).SemiBold();
                    table.Cell().Element(c => BodyCell(c)).AlignRight().Text(
                        student.Sgpa?.ToString("0.00", CultureInfo.InvariantCulture) ?? "");
                    table.Cell().Element(c => BodyCell(c)).AlignCenter().Text(student.Remark ?? "");
                }
            }
        });
    }

    /// <summary>The mark components a subject shows, in the import's PR, IR, TH order.</summary>
    private static List<(string Label, float? FullMark)> Components(ExamMarksLedgerSubjectDto subject)
    {
        var components = new List<(string, float?)>(3);
        if (subject.HasPractical) components.Add(("PR", subject.PracticalFullMark));
        if (subject.HasInternal) components.Add(("IR", subject.InternalFullMark));
        if (subject.HasTheory) components.Add(("TH", subject.TheoryFullMark));
        return components;
    }

    private static float SubjectWidth(ExamMarksLedgerSubjectDto subject) =>
        (Components(subject).Count + 1) * MarkWidth + GradeWidth;

    /// <summary>
    /// Splits the subjects, in order, into groups that each fit in <paramref name="room"/>
    /// points across the page. A subject wider than the room still gets a group of its own.
    /// </summary>
    public static List<List<ExamMarksLedgerSubjectDto>> SplitIntoPanels(
        IReadOnlyList<ExamMarksLedgerSubjectDto> subjects,
        float room)
    {
        var panels = new List<List<ExamMarksLedgerSubjectDto>>();
        var current = new List<ExamMarksLedgerSubjectDto>();
        var used = 0f;

        foreach (var subject in subjects)
        {
            var width = SubjectWidth(subject);
            if (current.Count > 0 && used + width > room)
            {
                panels.Add(current);
                current = [];
                used = 0;
            }

            current.Add(subject);
            used += width;
        }

        // An exam with no subjects still prints its students.
        panels.Add(current);
        return panels;
    }

    private static IContainer HeaderCell(IContainer container) =>
        container
            .Border(0.5f)
            .BorderColor(Colors.Grey.Darken1)
            .Background(HeaderBackground)
            .PaddingVertical(2)
            .PaddingHorizontal(1.5f)
            .AlignCenter()
            .AlignMiddle()
            .DefaultTextStyle(x => x.FontSize(6.5f).SemiBold());

    private static IContainer BodyCell(IContainer container, bool notTaken = false) =>
        container
            .Border(0.4f)
            .BorderColor(Colors.Grey.Medium)
            .Background(notTaken ? NotTakenBackground : Colors.White)
            .PaddingVertical(2)
            .PaddingHorizontal(1.5f)
            .AlignMiddle();

    private static string FormatMark(float? value) =>
        value.HasValue ? value.Value.ToString("0.##", CultureInfo.InvariantCulture) : "";
}
