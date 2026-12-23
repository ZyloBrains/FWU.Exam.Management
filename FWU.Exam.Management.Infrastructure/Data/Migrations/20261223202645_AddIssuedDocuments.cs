using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FWU.Exam.Management.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIssuedDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IssuedDocuments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<int>(type: "int", nullable: false),
                    DocumentType = table.Column<int>(type: "int", nullable: false),
                    IssueNumber = table.Column<int>(type: "int", nullable: false),
                    DocumentNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DocumentNumber2 = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DocumentNumber3 = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    StudentRegistrationId = table.Column<int>(type: "int", nullable: false),
                    StudentAdmissionId = table.Column<int>(type: "int", nullable: true),
                    ProgramId = table.Column<int>(type: "int", nullable: true),
                    CompletionYear = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Cgpa = table.Column<decimal>(type: "decimal(4,2)", precision: 4, scale: 2, nullable: true),
                    Division = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DivisionNepali = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    PreparedDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IssuedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IssuedDateBs = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    IssuedByUsername = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IsPrinted = table.Column<bool>(type: "bit", nullable: false),
                    PrintedDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReprintCount = table.Column<int>(type: "int", nullable: false),
                    LastReprintedDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsReturned = table.Column<bool>(type: "bit", nullable: false),
                    ReturnedDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReturnedByUsername = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ReturnRemarks = table.Column<string>(type: "nvarchar(310)", maxLength: 310, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CancelledDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CancelledByUsername = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Remarks = table.Column<string>(type: "nvarchar(310)", maxLength: 310, nullable: true),
                    LegacyPrintedDocumentId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IssuedDocuments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IssuedDocuments_Programs_ProgramId",
                        column: x => x.ProgramId,
                        principalTable: "Programs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_IssuedDocuments_StudentAdmissions_StudentAdmissionId",
                        column: x => x.StudentAdmissionId,
                        principalTable: "StudentAdmissions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_IssuedDocuments_StudentRegistrations_StudentRegistrationId",
                        column: x => x.StudentRegistrationId,
                        principalTable: "StudentRegistrations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_IssuedDocuments_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IssuedDocuments_IssuedDate",
                table: "IssuedDocuments",
                column: "IssuedDate");

            migrationBuilder.CreateIndex(
                name: "IX_IssuedDocuments_LegacyPrintedDocumentId",
                table: "IssuedDocuments",
                column: "LegacyPrintedDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_IssuedDocuments_ProgramId",
                table: "IssuedDocuments",
                column: "ProgramId");

            migrationBuilder.CreateIndex(
                name: "IX_IssuedDocuments_StudentAdmissionId",
                table: "IssuedDocuments",
                column: "StudentAdmissionId");

            migrationBuilder.CreateIndex(
                name: "IX_IssuedDocuments_StudentRegistrationId_DocumentType",
                table: "IssuedDocuments",
                columns: new[] { "StudentRegistrationId", "DocumentType" });

            migrationBuilder.CreateIndex(
                name: "IX_IssuedDocuments_TenantId_DocumentType_IssueNumber",
                table: "IssuedDocuments",
                columns: new[] { "TenantId", "DocumentType", "IssueNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IssuedDocuments");
        }
    }
}
