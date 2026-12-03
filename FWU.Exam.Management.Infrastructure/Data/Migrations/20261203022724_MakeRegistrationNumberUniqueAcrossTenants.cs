using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FWU.Exam.Management.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class MakeRegistrationNumberUniqueAcrossTenants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The new index cannot be built while one registration number is carried by
            // two registrations (in different tenants; the old index already kept them
            // apart within one). Stop with a message that says what to fix instead of a
            // bare duplicate-key error. To list them:
            //   SELECT RegistrationNumber, COUNT(*) FROM StudentRegistrations
            //   WHERE RegistrationNumber IS NOT NULL
            //   GROUP BY RegistrationNumber HAVING COUNT(*) > 1;
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [StudentRegistrations]
                           WHERE [RegistrationNumber] IS NOT NULL
                           GROUP BY [RegistrationNumber] HAVING COUNT(*) > 1)
                BEGIN
                    THROW 51001, N'A registration number is used by more than one student registration. Decide which registration each number belongs to and correct the others, then apply this migration again.', 1;
                END
                """);

            migrationBuilder.DropIndex(
                name: "IX_StudentRegistrations_TenantId_RegistrationNumber",
                table: "StudentRegistrations");

            migrationBuilder.CreateIndex(
                name: "IX_StudentRegistrations_RegistrationNumber",
                table: "StudentRegistrations",
                column: "RegistrationNumber",
                unique: true,
                filter: "[RegistrationNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StudentRegistrations_TenantId",
                table: "StudentRegistrations",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StudentRegistrations_RegistrationNumber",
                table: "StudentRegistrations");

            migrationBuilder.DropIndex(
                name: "IX_StudentRegistrations_TenantId",
                table: "StudentRegistrations");

            migrationBuilder.CreateIndex(
                name: "IX_StudentRegistrations_TenantId_RegistrationNumber",
                table: "StudentRegistrations",
                columns: new[] { "TenantId", "RegistrationNumber" },
                unique: true,
                filter: "[RegistrationNumber] IS NOT NULL");
        }
    }
}
