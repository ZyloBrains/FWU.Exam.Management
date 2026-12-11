using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FWU.Exam.Management.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddExamResultImportTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExamResultImportBatches",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<int>(type: "int", nullable: false),
                    BatchReference = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: true),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: true),
                    AutoResolved = table.Column<bool>(type: "bit", nullable: false),
                    AllowUpdate = table.Column<bool>(type: "bit", nullable: false),
                    ExamScheduleId = table.Column<int>(type: "int", nullable: true),
                    SubjectOfferingId = table.Column<int>(type: "int", nullable: true),
                    CollegeId = table.Column<int>(type: "int", nullable: true),
                    ExamScheduleName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    SubjectCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SubjectName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    RowCount = table.Column<int>(type: "int", nullable: false),
                    CreatedCount = table.Column<int>(type: "int", nullable: false),
                    UpdatedCount = table.Column<int>(type: "int", nullable: false),
                    FormsCreatedCount = table.Column<int>(type: "int", nullable: false),
                    FormsLinkedCount = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ImportedByUserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ImportedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedDate = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamResultImportBatches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExamResultImportBatches_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExamResultImportRows",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<int>(type: "int", nullable: false),
                    ExamResultImportBatchId = table.Column<int>(type: "int", nullable: false),
                    ExamSubjectResultId = table.Column<int>(type: "int", nullable: true),
                    ExamRegistrationId = table.Column<int>(type: "int", nullable: false),
                    StudentRegistrationId = table.Column<int>(type: "int", nullable: true),
                    CreatedExamForm = table.Column<bool>(type: "bit", nullable: false),
                    ExamScheduleId = table.Column<int>(type: "int", nullable: false),
                    SubjectOfferingId = table.Column<int>(type: "int", nullable: false),
                    ExamTypeId = table.Column<int>(type: "int", nullable: true),
                    RegistrationNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    StudentName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    ExamRollNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SubjectCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SubjectName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    TheoryMarks = table.Column<float>(type: "real", nullable: true),
                    PracticalMarks = table.Column<float>(type: "real", nullable: true),
                    InternalMarks = table.Column<float>(type: "real", nullable: true),
                    GradeLetter = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: true),
                    GradePoint = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    Sgpa = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    ResultStatus = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    WasUpdate = table.Column<bool>(type: "bit", nullable: false),
                    ExcelRow = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamResultImportRows", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExamResultImportRows_ExamResultImportBatches_ExamResultImportBatchId",
                        column: x => x.ExamResultImportBatchId,
                        principalTable: "ExamResultImportBatches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ExamResultImportRows_ExamSubjectResults_ExamSubjectResultId",
                        column: x => x.ExamSubjectResultId,
                        principalTable: "ExamSubjectResults",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ExamResultImportRows_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExamResultImportBatches_BatchReference",
                table: "ExamResultImportBatches",
                column: "BatchReference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExamResultImportBatches_ExamScheduleId_SubjectOfferingId",
                table: "ExamResultImportBatches",
                columns: new[] { "ExamScheduleId", "SubjectOfferingId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExamResultImportBatches_ImportedAtUtc",
                table: "ExamResultImportBatches",
                column: "ImportedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ExamResultImportBatches_TenantId",
                table: "ExamResultImportBatches",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamResultImportRows_ExamRegistrationId",
                table: "ExamResultImportRows",
                column: "ExamRegistrationId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamResultImportRows_ExamResultImportBatchId",
                table: "ExamResultImportRows",
                column: "ExamResultImportBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamResultImportRows_ExamScheduleId_SubjectOfferingId",
                table: "ExamResultImportRows",
                columns: new[] { "ExamScheduleId", "SubjectOfferingId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExamResultImportRows_ExamSubjectResultId",
                table: "ExamResultImportRows",
                column: "ExamSubjectResultId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamResultImportRows_StudentRegistrationId",
                table: "ExamResultImportRows",
                column: "StudentRegistrationId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamResultImportRows_TenantId",
                table: "ExamResultImportRows",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExamResultImportRows");

            migrationBuilder.DropTable(
                name: "ExamResultImportBatches");
        }
    }
}
