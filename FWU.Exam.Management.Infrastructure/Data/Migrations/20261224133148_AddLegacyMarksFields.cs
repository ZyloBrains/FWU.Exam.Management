using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FWU.Exam.Management.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLegacyMarksFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GradeLetterInternal",
                table: "ExamSubjectResults",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<float>(
                name: "InternalMarksDeviated",
                table: "ExamSubjectResults",
                type: "real",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LedgerRowIndex",
                table: "ExamSubjectResults",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LegacyExamSubjectMarksId",
                table: "ExamSubjectResults",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LegacyGradePoint",
                table: "ExamSubjectResults",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LegacyRemark",
                table: "ExamSubjectResults",
                type: "nvarchar(6)",
                maxLength: 6,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LegacyThreshold",
                table: "ExamSubjectResults",
                type: "decimal(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExamSubjectResults_LegacyExamSubjectMarksId",
                table: "ExamSubjectResults",
                column: "LegacyExamSubjectMarksId",
                filter: "[LegacyExamSubjectMarksId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ExamSubjectResults_LegacyExamSubjectMarksId",
                table: "ExamSubjectResults");

            migrationBuilder.DropColumn(
                name: "GradeLetterInternal",
                table: "ExamSubjectResults");

            migrationBuilder.DropColumn(
                name: "InternalMarksDeviated",
                table: "ExamSubjectResults");

            migrationBuilder.DropColumn(
                name: "LedgerRowIndex",
                table: "ExamSubjectResults");

            migrationBuilder.DropColumn(
                name: "LegacyExamSubjectMarksId",
                table: "ExamSubjectResults");

            migrationBuilder.DropColumn(
                name: "LegacyGradePoint",
                table: "ExamSubjectResults");

            migrationBuilder.DropColumn(
                name: "LegacyRemark",
                table: "ExamSubjectResults");

            migrationBuilder.DropColumn(
                name: "LegacyThreshold",
                table: "ExamSubjectResults");
        }
    }
}
