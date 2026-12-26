using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FWU.Exam.Management.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddConvocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Convocations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<int>(type: "int", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ConvocationDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ConvocationDateBs = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    TranscriptsFrom = table.Column<DateTime>(type: "datetime2", nullable: true),
                    TranscriptsTo = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Remarks = table.Column<string>(type: "nvarchar(310)", maxLength: 310, nullable: true),
                    LastGraceNumber = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUsername = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LegacyGraceListId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Convocations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Convocations_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ConvocationGraduates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<int>(type: "int", nullable: false),
                    ConvocationId = table.Column<int>(type: "int", nullable: false),
                    GraceNumber = table.Column<int>(type: "int", nullable: false),
                    StudentRegistrationId = table.Column<int>(type: "int", nullable: false),
                    StudentAdmissionId = table.Column<int>(type: "int", nullable: true),
                    ProgramId = table.Column<int>(type: "int", nullable: true),
                    IssuedDocumentId = table.Column<int>(type: "int", nullable: true),
                    RegistrationNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    StudentName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    StudentNameNepali = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    PassYear = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    PassSymbolNumber = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Cgpa = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    Division = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DivisionNepali = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ThesisSubject = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ThesisSubjectNepali = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    AddedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AddedByUsername = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Remarks = table.Column<string>(type: "nvarchar(310)", maxLength: 310, nullable: true),
                    LegacyGraceListDetailId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConvocationGraduates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConvocationGraduates_Convocations_ConvocationId",
                        column: x => x.ConvocationId,
                        principalTable: "Convocations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ConvocationGraduates_IssuedDocuments_IssuedDocumentId",
                        column: x => x.IssuedDocumentId,
                        principalTable: "IssuedDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ConvocationGraduates_Programs_ProgramId",
                        column: x => x.ProgramId,
                        principalTable: "Programs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ConvocationGraduates_StudentAdmissions_StudentAdmissionId",
                        column: x => x.StudentAdmissionId,
                        principalTable: "StudentAdmissions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ConvocationGraduates_StudentRegistrations_StudentRegistrationId",
                        column: x => x.StudentRegistrationId,
                        principalTable: "StudentRegistrations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ConvocationGraduates_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ConvocationGraduates_ConvocationId_GraceNumber",
                table: "ConvocationGraduates",
                columns: new[] { "ConvocationId", "GraceNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ConvocationGraduates_IssuedDocumentId",
                table: "ConvocationGraduates",
                column: "IssuedDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_ConvocationGraduates_LegacyGraceListDetailId",
                table: "ConvocationGraduates",
                column: "LegacyGraceListDetailId");

            migrationBuilder.CreateIndex(
                name: "IX_ConvocationGraduates_ProgramId",
                table: "ConvocationGraduates",
                column: "ProgramId");

            migrationBuilder.CreateIndex(
                name: "IX_ConvocationGraduates_StudentAdmissionId",
                table: "ConvocationGraduates",
                column: "StudentAdmissionId");

            migrationBuilder.CreateIndex(
                name: "IX_ConvocationGraduates_StudentRegistrationId",
                table: "ConvocationGraduates",
                column: "StudentRegistrationId");

            migrationBuilder.CreateIndex(
                name: "IX_ConvocationGraduates_TenantId",
                table: "ConvocationGraduates",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Convocations_LegacyGraceListId",
                table: "Convocations",
                column: "LegacyGraceListId");

            migrationBuilder.CreateIndex(
                name: "IX_Convocations_TenantId_Number",
                table: "Convocations",
                columns: new[] { "TenantId", "Number" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConvocationGraduates");

            migrationBuilder.DropTable(
                name: "Convocations");
        }
    }
}
