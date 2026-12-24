using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FWU.Exam.Management.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLegacyStudentFieldsAndProgramGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StudentAdmissions_Batches_BatchId",
                table: "StudentAdmissions");

            migrationBuilder.AddColumn<bool>(
                name: "HasSubmittedMigration",
                table: "StudentRegistrations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "MigrationIssuedDateBs",
                table: "StudentRegistrations",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OldRegistrationNumber",
                table: "StudentRegistrations",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Remarks",
                table: "StudentRegistrations",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Cgpa",
                table: "StudentAdmissions",
                type: "decimal(4,2)",
                precision: 4,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CompletionYear",
                table: "StudentAdmissions",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LegacyStudentAdmissionId",
                table: "StudentAdmissions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProgramGroupId",
                table: "StudentAdmissions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Specialization",
                table: "StudentAdmissions",
                type: "nvarchar(510)",
                maxLength: 510,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SpecializationNepali",
                table: "StudentAdmissions",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ThesisTitle",
                table: "StudentAdmissions",
                type: "nvarchar(510)",
                maxLength: 510,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VivaDateBs",
                table: "StudentAdmissions",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VivaSubmissionDateBs",
                table: "StudentAdmissions",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ProgramGroups",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProgramId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameNepali = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProgramGroups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProgramGroups_Programs_ProgramId",
                        column: x => x.ProgramId,
                        principalTable: "Programs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StudentAdmissions_LegacyStudentAdmissionId",
                table: "StudentAdmissions",
                column: "LegacyStudentAdmissionId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentAdmissions_ProgramGroupId",
                table: "StudentAdmissions",
                column: "ProgramGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_ProgramGroups_ProgramId_Name",
                table: "ProgramGroups",
                columns: new[] { "ProgramId", "Name" });

            migrationBuilder.AddForeignKey(
                name: "FK_StudentAdmissions_Batches_BatchId",
                table: "StudentAdmissions",
                column: "BatchId",
                principalTable: "Batches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StudentAdmissions_ProgramGroups_ProgramGroupId",
                table: "StudentAdmissions",
                column: "ProgramGroupId",
                principalTable: "ProgramGroups",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StudentAdmissions_Batches_BatchId",
                table: "StudentAdmissions");

            migrationBuilder.DropForeignKey(
                name: "FK_StudentAdmissions_ProgramGroups_ProgramGroupId",
                table: "StudentAdmissions");

            migrationBuilder.DropTable(
                name: "ProgramGroups");

            migrationBuilder.DropIndex(
                name: "IX_StudentAdmissions_LegacyStudentAdmissionId",
                table: "StudentAdmissions");

            migrationBuilder.DropIndex(
                name: "IX_StudentAdmissions_ProgramGroupId",
                table: "StudentAdmissions");

            migrationBuilder.DropColumn(
                name: "HasSubmittedMigration",
                table: "StudentRegistrations");

            migrationBuilder.DropColumn(
                name: "MigrationIssuedDateBs",
                table: "StudentRegistrations");

            migrationBuilder.DropColumn(
                name: "OldRegistrationNumber",
                table: "StudentRegistrations");

            migrationBuilder.DropColumn(
                name: "Remarks",
                table: "StudentRegistrations");

            migrationBuilder.DropColumn(
                name: "Cgpa",
                table: "StudentAdmissions");

            migrationBuilder.DropColumn(
                name: "CompletionYear",
                table: "StudentAdmissions");

            migrationBuilder.DropColumn(
                name: "LegacyStudentAdmissionId",
                table: "StudentAdmissions");

            migrationBuilder.DropColumn(
                name: "ProgramGroupId",
                table: "StudentAdmissions");

            migrationBuilder.DropColumn(
                name: "Specialization",
                table: "StudentAdmissions");

            migrationBuilder.DropColumn(
                name: "SpecializationNepali",
                table: "StudentAdmissions");

            migrationBuilder.DropColumn(
                name: "ThesisTitle",
                table: "StudentAdmissions");

            migrationBuilder.DropColumn(
                name: "VivaDateBs",
                table: "StudentAdmissions");

            migrationBuilder.DropColumn(
                name: "VivaSubmissionDateBs",
                table: "StudentAdmissions");

            migrationBuilder.AddForeignKey(
                name: "FK_StudentAdmissions_Batches_BatchId",
                table: "StudentAdmissions",
                column: "BatchId",
                principalTable: "Batches",
                principalColumn: "Id");
        }
    }
}
