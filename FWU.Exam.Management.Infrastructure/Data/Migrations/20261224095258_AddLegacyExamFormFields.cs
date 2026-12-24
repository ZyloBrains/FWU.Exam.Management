using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FWU.Exam.Management.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLegacyExamFormFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsBack",
                table: "ExamRegistrations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsWithHeld",
                table: "ExamRegistrations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "LegacyDivision",
                table: "ExamRegistrations",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LegacyExamRegistrationId",
                table: "ExamRegistrations",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LegacyExamScheduleId",
                table: "ExamRegistrations",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LegacyPart",
                table: "ExamRegistrations",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LegacyResultStatus",
                table: "ExamRegistrations",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LegacyYear",
                table: "ExamRegistrations",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExamRegistrations_LegacyExamRegistrationId",
                table: "ExamRegistrations",
                column: "LegacyExamRegistrationId",
                filter: "[LegacyExamRegistrationId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ExamRegistrations_LegacyExamRegistrationId",
                table: "ExamRegistrations");

            migrationBuilder.DropColumn(
                name: "IsBack",
                table: "ExamRegistrations");

            migrationBuilder.DropColumn(
                name: "IsWithHeld",
                table: "ExamRegistrations");

            migrationBuilder.DropColumn(
                name: "LegacyDivision",
                table: "ExamRegistrations");

            migrationBuilder.DropColumn(
                name: "LegacyExamRegistrationId",
                table: "ExamRegistrations");

            migrationBuilder.DropColumn(
                name: "LegacyExamScheduleId",
                table: "ExamRegistrations");

            migrationBuilder.DropColumn(
                name: "LegacyPart",
                table: "ExamRegistrations");

            migrationBuilder.DropColumn(
                name: "LegacyResultStatus",
                table: "ExamRegistrations");

            migrationBuilder.DropColumn(
                name: "LegacyYear",
                table: "ExamRegistrations");
        }
    }
}
