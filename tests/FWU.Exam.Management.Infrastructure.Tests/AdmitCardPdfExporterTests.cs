using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Web.Helpers;
using QuestPDF.Infrastructure;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// The student "Download" button returns the admit card as a PDF file instead of a page
/// that opens the browser's print dialog.
/// </summary>
public class AdmitCardPdfExporterTests
{
    static AdmitCardPdfExporterTests() => QuestPDF.Settings.License = LicenseType.Community;

    private static AdmitCard Card() => new()
    {
        Id = 20,
        AdmitCardNumber = "AC-20",
        RegistrationNumber = "2081-01-0001",
        StudentRegistration = new StudentRegistration { FirstName = "Sita", LastName = "Bhatta", RegistrationNumber = "2081-01-0001" },
        ExamRegistration = new ExamRegistration { SymbolNumber = "8102000001" },
        Subjects = [new Subject { Code = "MGT101", Name = "Principles of Management", Theory = true }]
    };

    [Fact]
    public void BuildPdf_ReturnsAPdfDocument_WithoutPhotoOrSignatureFiles()
    {
        var pdf = AdmitCardPdfExporter.BuildPdf(Card(), Path.GetTempPath());

        Assert.True(pdf.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void BuildPdf_ReturnsAPdfDocument_WhenTheCardHasNoSubjects()
    {
        var card = Card();
        card.Subjects = null;

        var pdf = AdmitCardPdfExporter.BuildPdf(card, Path.GetTempPath());

        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    /// <summary>
    /// An uploaded photo or signature that is not a readable image leaves a gap on the
    /// card; it must not fail the student's download.
    /// </summary>
    [Fact]
    public void BuildPdf_ReturnsAPdfDocument_WhenAnImageFileIsNotAnImage()
    {
        var webRoot = Directory.CreateTempSubdirectory("admitcard-test-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(webRoot, "images"));
            Directory.CreateDirectory(Path.Combine(webRoot, "uploads"));
            File.WriteAllText(Path.Combine(webRoot, "images", "download.png"), "not an image");
            File.WriteAllText(Path.Combine(webRoot, "uploads", "photo.jpg"), "not an image");
            File.WriteAllBytes(Path.Combine(webRoot, "uploads", "empty.png"), []);

            var card = Card();
            card.PhotoPath = "/uploads/photo.jpg";
            card.SignaturePath = "~/uploads/empty.png";
            card.ControllerSignaturePath = "/uploads/missing.png";

            var pdf = AdmitCardPdfExporter.BuildPdf(card, webRoot);

            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    [Fact]
    public void FileName_UsesTheRegistrationNumber()
    {
        Assert.Equal("AdmitCard-2081-01-0001.pdf", AdmitCardPdfExporter.FileName(Card()));
    }

    [Fact]
    public void FileName_FallsBackToSymbolNumber_ThenCardNumber_ThenId()
    {
        var card = Card();
        card.RegistrationNumber = null;
        card.StudentRegistration!.RegistrationNumber = " ";
        Assert.Equal("AdmitCard-8102000001.pdf", AdmitCardPdfExporter.FileName(card));

        card.ExamRegistration!.SymbolNumber = null;
        Assert.Equal("AdmitCard-AC-20.pdf", AdmitCardPdfExporter.FileName(card));

        card.AdmitCardNumber = null;
        Assert.Equal("AdmitCard-20.pdf", AdmitCardPdfExporter.FileName(card));
    }

    [Fact]
    public void FileName_ReplacesCharactersAFileNameCannotHold()
    {
        var card = Card();
        card.RegistrationNumber = "2081/01:0001";

        Assert.Equal("AdmitCard-2081_01_0001.pdf", AdmitCardPdfExporter.FileName(card));
    }
}
