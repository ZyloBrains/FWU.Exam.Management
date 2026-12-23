using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Entities;

/// <summary>
/// A subject-combination group inside a program (FWUEMIS <c>ProgramGroup</c>: "ENG+JMC",
/// "BDS+SOC", "Physics", "Account"). An admission may name the group the student follows;
/// FWUEMIS had 85 groups and 18,319 admissions that reference one.
/// </summary>
public class ProgramGroup
{
    public int Id { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Program")]
    public int ProgramId { get; set; }

    [Required, MaxLength(100)]
    [Display(Name = "Group")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(100)]
    [Display(Name = "Group (Nepali)")]
    public string? NameNepali { get; set; }

    [Display(Name = "Is Active")]
    public bool IsActive { get; set; } = true;

    public virtual Program? Program { get; set; }
}
