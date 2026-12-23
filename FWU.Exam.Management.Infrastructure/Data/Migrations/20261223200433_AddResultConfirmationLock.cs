using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FWU.Exam.Management.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddResultConfirmationLock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsResultConfirmed",
                table: "ExamRegistrations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ResultConfirmedByUsername",
                table: "ExamRegistrations",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ResultConfirmedDate",
                table: "ExamRegistrations",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsResultConfirmed",
                table: "ExamRegistrations");

            migrationBuilder.DropColumn(
                name: "ResultConfirmedByUsername",
                table: "ExamRegistrations");

            migrationBuilder.DropColumn(
                name: "ResultConfirmedDate",
                table: "ExamRegistrations");
        }
    }
}
