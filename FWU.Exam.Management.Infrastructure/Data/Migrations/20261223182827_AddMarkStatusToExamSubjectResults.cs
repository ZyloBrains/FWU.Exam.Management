using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FWU.Exam.Management.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMarkStatusToExamSubjectResults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "InternalMarkStatus",
                table: "ExamSubjectResults",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "MarkStatus",
                table: "ExamSubjectResults",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PracticalMarkStatus",
                table: "ExamSubjectResults",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TheoryMarkStatus",
                table: "ExamSubjectResults",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "InternalMarkStatus",
                table: "ExamSubjectResults");

            migrationBuilder.DropColumn(
                name: "MarkStatus",
                table: "ExamSubjectResults");

            migrationBuilder.DropColumn(
                name: "PracticalMarkStatus",
                table: "ExamSubjectResults");

            migrationBuilder.DropColumn(
                name: "TheoryMarkStatus",
                table: "ExamSubjectResults");
        }
    }
}
