using System.IO.Compression;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Extensions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// Builds an admit card as a one-page A4 PDF. The layout follows the print page
/// (Areas/Exams/Views/AdmitCards/PrintAdmitCard.cshtml). That page sizes things in CSS
/// pixels; here they are in points, at 1px = 0.75pt.
/// </summary>
public static class AdmitCardPdfExporter
{
    private const string Navy = "#1a2a4a";
    private const string NavySoft = "#2c3e6b";
    private const string PanelBackground = "#f8fafc";
    private const string PanelBorder = "#d0d7e2";
    private const string RowDivider = "#d5dce6";
    private const string TableBorder = "#b0b8c5";
    private const string Ink = "#111111";

    /// <summary>An em dash: the subject has no theory or no practical paper.</summary>
    private static readonly string NoPaper = ((char)0x2014).ToString();

    private const float BodyFontSize = 9.75f;
    private const float RuleFontSize = 9.4f;

    /// <summary>Width of the logo column and of the photo column, so the title stays centred.</summary>
    private const float HeaderSideWidth = 90;

    /// <summary>The grey head-and-shoulders shape shown when a card has no photo.</summary>
    private const string PhotoPlaceholderSvg =
        "<svg viewBox=\"0 0 100 100\" xmlns=\"http://www.w3.org/2000/svg\">" +
        "<circle cx=\"50\" cy=\"30\" r=\"22\" fill=\"#b0b8c5\"/>" +
        "<path d=\"M12 95 Q12 60 50 60 Q88 60 88 95 Z\" fill=\"#b0b8c5\"/></svg>";

    private static readonly string[] Rules =
    [
        "Students must keep the admit card with them during the entire period of the examination.",
        "Students should take the examination of the subjects mentioned in the admit card.",
        "Students are not allowed to leave the examination hall without the permission of invigilator or superintendent.",
        "Student will not be allowed to leave the examination hall before an hour after the distribution of question paper.",
        "Students will not be allowed to enter the examination hall after half an hour of the distribution of the question paper.",
        "Student must take their seats according to the seat plan.",
        "Students should not take any prohibited materials in examination hall, invigilator/superintendent may take-action against such students who violate the examination rules.",
        "Students should follow the instructions given in the answer sheet.",
        "Students, who are unable to write themselves, must inform the superintendent an hour before the examination so that proper arrangement can be made to facilitate them.",
        "Cell Phones, Laptops, i-pod, iPhone or other electronic devices (excepts calculator without memory) are not allowed to use in the examination hall."
    ];

    public static byte[] BuildPdf(AdmitCard card, string webRootPath)
    {
        var logo = LoadImage("images/download.png", webRootPath);
        var photo = LoadImage(card.PhotoPath, webRootPath);
        var applicantSignature = LoadImage(card.SignaturePath, webRootPath);
        var controllerSignature = LoadImage(card.ControllerSignaturePath, webRootPath);

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(20);
                page.DefaultTextStyle(x => x.FontSize(BodyFontSize).FontColor(Ink));

                // The frame is as tall as the card, not the page.
                page.Content().AlignTop().Border(1).BorderColor(Navy).Padding(14).Column(column =>
                {
                    column.Item().Element(c => ComposeHeader(c, logo, photo));
                    column.Item().PaddingTop(9).Element(c => ComposeStudentInfo(c, card));
                    column.Item().PaddingTop(8).Element(c => ComposeSubjects(c, card.Subjects ?? []));
                    column.Item().PaddingTop(8).Element(ComposeRules);
                    column.Item().PaddingTop(6).ShowEntire()
                        .Element(c => ComposeSignatures(c, applicantSignature, controllerSignature));
                });
            });
        });

        return document.GeneratePdf();
    }

    public static byte[] BuildZip(List<AdmitCard> admitCards, string webRootPath)
    {
        using var memoryStream = new MemoryStream();
        using (var archive = new ZipArchive(memoryStream, ZipArchiveMode.Create, true))
        {
            foreach (var card in admitCards)
            {
                var pdfBytes = BuildPdf(card, webRootPath);
                var entryName = SanitizeFileName($"{card.AdmitCardNumber ?? $"Card_{card.Id}"}.pdf");
                var entry = archive.CreateEntry(entryName, CompressionLevel.Fastest);
                using var entryStream = entry.Open();
                entryStream.Write(pdfBytes, 0, pdfBytes.Length);
            }
        }
        return memoryStream.ToArray();
    }

    /// <summary>
    /// The download name for one admit card, e.g. "AdmitCard-2081-01-0001.pdf": the
    /// registration number, else the symbol number, else the card number or id.
    /// </summary>
    public static string FileName(AdmitCard card)
    {
        var key = FirstNonBlank(
            card.RegistrationNumber,
            card.StudentRegistration?.RegistrationNumber,
            card.ExamRegistration?.SymbolNumber,
            card.AdmitCardNumber) ?? card.Id.ToString();
        return SanitizeFileName($"AdmitCard-{key}.pdf");
    }

    // ---- Header: logo, university name, photo ---------------------------------

    private static void ComposeHeader(IContainer container, Image? logo, Image? photo)
    {
        container.Column(header =>
        {
            header.Item().MinHeight(84).Row(row =>
            {
                row.ConstantItem(HeaderSideWidth).AlignMiddle().AlignLeft().Width(HeaderSideWidth).Height(76)
                    .AlignMiddle().AlignLeft().Element(c =>
                    {
                        if (logo != null) c.Image(logo).FitArea();
                    });

                row.RelativeItem().AlignMiddle().Column(center =>
                {
                    center.Item().Text("FAR WESTERN UNIVERSITY").AlignCenter()
                        .FontSize(19.5f).Bold().FontColor(Navy).LetterSpacing(0.05f);
                    center.Item().Text("Office of the Controller of Examinations").AlignCenter()
                        .FontSize(11.25f).SemiBold().FontColor(NavySoft);
                    center.Item().Text("Mahendranagar, Kanchanpur").AlignCenter()
                        .FontSize(10.5f).FontColor("#444444");
                    center.Item().PaddingTop(4).AlignCenter()
                        .BorderTop(0.75f).BorderColor("#cccccc").PaddingTop(2).PaddingHorizontal(10)
                        .Text("ADMIT CARD").FontSize(16.5f).Bold().FontColor(Navy).LetterSpacing(0.09f);
                });

                row.ConstantItem(HeaderSideWidth).AlignMiddle().AlignRight().Width(68).Height(80)
                    .Border(1.5f).BorderColor(Navy).Background(PanelBackground).Padding(1.5f)
                    .Element(c => ComposePhoto(c, photo));
            });

            // A double rule under the header.
            header.Item().PaddingTop(8).LineHorizontal(0.9f).LineColor(Navy);
            header.Item().PaddingTop(1.3f).LineHorizontal(0.9f).LineColor(Navy);
        });
    }

    private static void ComposePhoto(IContainer container, Image? photo)
    {
        if (photo != null)
        {
            container.AlignCenter().AlignMiddle().Image(photo).FitArea();
            return;
        }

        container.AlignMiddle().Column(col =>
        {
            col.Item().AlignCenter().Width(36).Height(36).Svg(PhotoPlaceholderSvg).FitArea();
            col.Item().PaddingTop(2).Text("Photo").AlignCenter().FontSize(8.25f).SemiBold().FontColor(Navy);
        });
    }

    // ---- Student details -------------------------------------------------------

    private static void ComposeStudentInfo(IContainer container, AdmitCard card)
    {
        var schedule = card.ExamSchedule;

        var left = new (string Label, string Value)[]
        {
            ("Symbol No", Show(card.ExamRegistration?.SymbolNumber)),
            ("Full Name", GetStudentName(card)),
            ("Campus", Show(card.Campus, card.ExamRegistration?.College?.Name)),
            ("Level", Show(schedule?.Level?.LevelName, schedule?.Program?.Level?.LevelName, card.Level)),
            ("Program", Show(schedule?.Program?.ProgramName, card.Program, card.ExamRegistration?.Program?.ProgramName))
        };

        var right = new (string Label, string Value)[]
        {
            ("Regd. No", Show(card.RegistrationNumber, card.StudentRegistration?.RegistrationNumber)),
            ("Semester", Show(schedule?.SemesterInstance?.Semester?.Name, card.Semester)),
            ("Exam Type", Show(schedule?.ExamType?.Name, card.ExamType)),
            ("Year", Show(schedule?.SemesterInstance?.AcademicYear?.AcademicYearCode, card.Year))
        };

        container.Background(PanelBackground).Border(0.75f).BorderColor(PanelBorder)
            .PaddingVertical(5).PaddingHorizontal(11).Row(row =>
            {
                row.Spacing(20);
                row.RelativeItem().Element(c => ComposeInfoColumn(c, left));
                row.RelativeItem().Element(c => ComposeInfoColumn(c, right));
            });
    }

    private static void ComposeInfoColumn(IContainer container, (string Label, string Value)[] items)
    {
        container.Column(col =>
        {
            for (var i = 0; i < items.Length; i++)
            {
                var (label, value) = items[i];

                col.Item().PaddingVertical(2.5f).Row(row =>
                {
                    row.ConstantItem(72).Text(label).SemiBold().FontColor(Navy);
                    row.RelativeItem().Text(value).Medium();
                });

                if (i < items.Length - 1)
                    col.Item().LineHorizontal(0.6f).LineColor(RowDivider).LineDashPattern([2.5f, 2f]);
            }
        });
    }

    // ---- Subjects --------------------------------------------------------------

    private static void ComposeSubjects(IContainer container, List<Subject> subjects)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(34);
                columns.RelativeColumn(1.3f);
                columns.RelativeColumn(3.4f);
                columns.ConstantColumn(54);
                columns.ConstantColumn(58);
                columns.RelativeColumn(1.3f);
            });

            table.Header(header =>
            {
                HeadCell(header.Cell(), "S.N.");
                HeadCell(header.Cell(), "Subject Code");
                HeadCell(header.Cell(), "Subject Name", alignLeft: true);
                HeadCell(header.Cell(), "Theory");
                HeadCell(header.Cell(), "Practical");
                HeadCell(header.Cell(), "Remarks");
            });

            if (subjects.Count == 0)
            {
                BodyCell(table.Cell().ColumnSpan(6), "No subjects are listed on this admit card.");
                return;
            }

            for (var i = 0; i < subjects.Count; i++)
            {
                var subject = subjects[i];
                BodyCell(table.Cell(), (i + 1).ToString(), bold: true);
                BodyCell(table.Cell(), Show(subject.Code));
                BodyCell(table.Cell(), Show(subject.Name), alignLeft: true);
                BodyCell(table.Cell(), subject.Theory ? "Y" : NoPaper);
                BodyCell(table.Cell(), subject.Practical ? "Y" : NoPaper);
                BodyCell(table.Cell(), subject.Remarks ?? "");
            }
        });
    }

    private static void HeadCell(IContainer cell, string text, bool alignLeft = false)
    {
        var block = cell.Border(0.75f).BorderColor(Navy).Background(Navy)
            .PaddingVertical(4).PaddingHorizontal(7).AlignMiddle()
            .Text(text).FontSize(9).SemiBold().FontColor(Colors.White);

        if (!alignLeft) block.AlignCenter();
    }

    private static void BodyCell(IContainer cell, string text, bool alignLeft = false, bool bold = false)
    {
        var block = cell.Border(0.75f).BorderColor(TableBorder)
            .PaddingVertical(3.5f).PaddingHorizontal(7).AlignMiddle()
            .Text(text);

        if (bold) block.SemiBold();
        if (!alignLeft) block.AlignCenter();
    }

    // ---- Instructions ------------------------------------------------------------

    private static void ComposeRules(IContainer container)
    {
        container.BorderTop(1.5f).BorderColor(Navy).PaddingTop(5).Column(col =>
        {
            col.Item().Text("IMPORTANT INSTRUCTIONS").AlignCenter()
                .FontSize(11.25f).Bold().FontColor(Navy).LetterSpacing(0.04f);

            col.Item().PaddingTop(4).Column(list =>
            {
                list.Spacing(1.5f);

                for (var i = 0; i < Rules.Length; i++)
                {
                    var number = i + 1;
                    var rule = Rules[i];

                    list.Item().Row(row =>
                    {
                        row.ConstantItem(17).Text($"{number}.")
                            .FontSize(RuleFontSize).LineHeight(1.3f).SemiBold().FontColor(Navy);
                        row.RelativeItem().Text(rule).Justify()
                            .FontSize(RuleFontSize).LineHeight(1.3f).FontColor("#222222");
                    });
                }
            });
        });
    }

    // ---- Signatures ----------------------------------------------------------------

    private static void ComposeSignatures(IContainer container, Image? applicant, Image? controller)
    {
        container.BorderTop(1.5f).BorderColor(Navy).PaddingTop(6).Row(row =>
        {
            row.RelativeItem().Element(c => ComposeSignature(c, applicant, "Full Signature of Applicant"));
            row.RelativeItem().Element(c => ComposeSignature(c, controller, "Signature of Controller"));
        });
    }

    private static void ComposeSignature(IContainer container, Image? signature, string caption)
    {
        container.Column(col =>
        {
            // The space is kept when there is no image, so the card can be signed by hand.
            col.Item().Height(40).AlignCenter().AlignBottom().MaxWidth(150).Element(c =>
            {
                if (signature != null) c.Image(signature).FitArea();
            });

            col.Item().PaddingTop(3).Row(line =>
            {
                line.RelativeItem(15);
                line.RelativeItem(70).LineHorizontal(0.75f).LineColor("#333333");
                line.RelativeItem(15);
            });

            col.Item().PaddingTop(3).Text(caption).AlignCenter().Medium().FontColor(Navy);
        });
    }

    // ---- Helpers ---------------------------------------------------------------------

    private static string? FirstNonBlank(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    /// <summary>The first value that is not blank, or a dash when there is none.</summary>
    private static string Show(params string?[] values) => FirstNonBlank(values) ?? "-";

    private static string GetStudentName(AdmitCard card)
    {
        if (card.StudentRegistration == null) return "-";
        var name = card.StudentRegistration.FirstName.GetFullName(
            card.StudentRegistration.MiddleName, card.StudentRegistration.LastName);
        return string.IsNullOrWhiteSpace(name) ? "-" : name;
    }

    /// <summary>
    /// Loads an image stored under wwwroot, e.g. "/uploads/photos/x.jpg". Returns null
    /// when there is no path, no file, or the file is not an image the PDF can use: a
    /// bad upload leaves a gap on the card instead of failing the download.
    /// </summary>
    private static Image? LoadImage(string? storedPath, string webRootPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath)) return null;

        var relativePath = storedPath.Trim().TrimStart('~', '/').Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.Combine(webRootPath, relativePath);
        if (!File.Exists(fullPath)) return null;

        try
        {
            return Image.FromBinaryData(File.ReadAllBytes(fullPath));
        }
        catch (Exception)
        {
            return null;
        }
    }

    // What Windows refuses in a file name. Path.GetInvalidFileNameChars() gives this list only on
    // a Windows server (on Linux it gives just '/' and '\0'), but the file is saved on the
    // student's device, so the name must be safe there whatever the server runs on.
    private static readonly char[] CharsAFileNameCannotHold =
        ['"', '<', '>', '|', ':', '*', '?', '\\', '/', .. Enumerable.Range(0, 32).Select(i => (char)i)];

    private static string SanitizeFileName(string fileName)
    {
        foreach (var c in CharsAFileNameCannotHold)
            fileName = fileName.Replace(c, '_');
        return fileName;
    }
}
