using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FWU.Exam.Management.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddExamRollCodings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExamRollCodings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<int>(type: "int", nullable: false),
                    AcademicYearId = table.Column<int>(type: "int", nullable: false),
                    ExamTypeId = table.Column<int>(type: "int", nullable: false),
                    SubjectOfferingId = table.Column<int>(type: "int", nullable: false),
                    ExamScheduleId = table.Column<int>(type: "int", nullable: true),
                    CodeRollNumber = table.Column<int>(type: "int", nullable: false),
                    DecodedSymbolNumber = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    ExamRegistrationId = table.Column<int>(type: "int", nullable: true),
                    ExamSubjectResultId = table.Column<int>(type: "int", nullable: true),
                    EnteredMark = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: true),
                    ObtainedMark = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: true),
                    IsVerified = table.Column<bool>(type: "bit", nullable: false),
                    CodedByUsername = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CodedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    MarkEnteredByUsername = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    MarkEnteredDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LegacyYear = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: true),
                    LegacyPart = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: true),
                    LegacyExamRollNoCodingId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamRollCodings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExamRollCodings_AcademicYears_AcademicYearId",
                        column: x => x.AcademicYearId,
                        principalTable: "AcademicYears",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExamRollCodings_ExamRegistrations_ExamRegistrationId",
                        column: x => x.ExamRegistrationId,
                        principalTable: "ExamRegistrations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExamRollCodings_ExamSchedules_ExamScheduleId",
                        column: x => x.ExamScheduleId,
                        principalTable: "ExamSchedules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExamRollCodings_ExamSubjectResults_ExamSubjectResultId",
                        column: x => x.ExamSubjectResultId,
                        principalTable: "ExamSubjectResults",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExamRollCodings_ExamTypes_ExamTypeId",
                        column: x => x.ExamTypeId,
                        principalTable: "ExamTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExamRollCodings_SubjectOfferings_SubjectOfferingId",
                        column: x => x.SubjectOfferingId,
                        principalTable: "SubjectOfferings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExamRollCodings_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExamRollCodings_AcademicYearId",
                table: "ExamRollCodings",
                column: "AcademicYearId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamRollCodings_ExamRegistrationId",
                table: "ExamRollCodings",
                column: "ExamRegistrationId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamRollCodings_ExamScheduleId",
                table: "ExamRollCodings",
                column: "ExamScheduleId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamRollCodings_ExamSubjectResultId",
                table: "ExamRollCodings",
                column: "ExamSubjectResultId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamRollCodings_ExamTypeId",
                table: "ExamRollCodings",
                column: "ExamTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamRollCodings_LegacyExamRollNoCodingId",
                table: "ExamRollCodings",
                column: "LegacyExamRollNoCodingId",
                filter: "[LegacyExamRollNoCodingId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ExamRollCodings_SubjectOfferingId",
                table: "ExamRollCodings",
                column: "SubjectOfferingId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamRollCodings_TenantId_AcademicYearId_ExamTypeId_SubjectOfferingId_CodeRollNumber",
                table: "ExamRollCodings",
                columns: new[] { "TenantId", "AcademicYearId", "ExamTypeId", "SubjectOfferingId", "CodeRollNumber" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExamRollCodings");
        }
    }
}
