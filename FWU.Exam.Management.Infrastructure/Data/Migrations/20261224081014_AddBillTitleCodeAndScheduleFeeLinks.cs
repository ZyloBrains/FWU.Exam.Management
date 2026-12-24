using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FWU.Exam.Management.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBillTitleCodeAndScheduleFeeLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExamFeeBillTitleId",
                table: "ExamSchedules",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LateFeeBillTitleId",
                table: "ExamSchedules",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PracticalFeeBillTitleId",
                table: "ExamSchedules",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Code",
                table: "BillTitle",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExamSchedules_ExamFeeBillTitleId",
                table: "ExamSchedules",
                column: "ExamFeeBillTitleId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamSchedules_LateFeeBillTitleId",
                table: "ExamSchedules",
                column: "LateFeeBillTitleId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamSchedules_PracticalFeeBillTitleId",
                table: "ExamSchedules",
                column: "PracticalFeeBillTitleId");

            migrationBuilder.AddForeignKey(
                name: "FK_ExamSchedules_BillTitle_ExamFeeBillTitleId",
                table: "ExamSchedules",
                column: "ExamFeeBillTitleId",
                principalTable: "BillTitle",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ExamSchedules_BillTitle_LateFeeBillTitleId",
                table: "ExamSchedules",
                column: "LateFeeBillTitleId",
                principalTable: "BillTitle",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ExamSchedules_BillTitle_PracticalFeeBillTitleId",
                table: "ExamSchedules",
                column: "PracticalFeeBillTitleId",
                principalTable: "BillTitle",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ExamSchedules_BillTitle_ExamFeeBillTitleId",
                table: "ExamSchedules");

            migrationBuilder.DropForeignKey(
                name: "FK_ExamSchedules_BillTitle_LateFeeBillTitleId",
                table: "ExamSchedules");

            migrationBuilder.DropForeignKey(
                name: "FK_ExamSchedules_BillTitle_PracticalFeeBillTitleId",
                table: "ExamSchedules");

            migrationBuilder.DropIndex(
                name: "IX_ExamSchedules_ExamFeeBillTitleId",
                table: "ExamSchedules");

            migrationBuilder.DropIndex(
                name: "IX_ExamSchedules_LateFeeBillTitleId",
                table: "ExamSchedules");

            migrationBuilder.DropIndex(
                name: "IX_ExamSchedules_PracticalFeeBillTitleId",
                table: "ExamSchedules");

            migrationBuilder.DropColumn(
                name: "ExamFeeBillTitleId",
                table: "ExamSchedules");

            migrationBuilder.DropColumn(
                name: "LateFeeBillTitleId",
                table: "ExamSchedules");

            migrationBuilder.DropColumn(
                name: "PracticalFeeBillTitleId",
                table: "ExamSchedules");

            migrationBuilder.DropColumn(
                name: "Code",
                table: "BillTitle");
        }
    }
}
