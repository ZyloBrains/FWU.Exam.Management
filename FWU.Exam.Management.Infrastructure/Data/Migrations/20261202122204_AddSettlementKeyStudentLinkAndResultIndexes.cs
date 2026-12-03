using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FWU.Exam.Management.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSettlementKeyStudentLinkAndResultIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The unique index below cannot be built while two bands of one grading
            // scheme start at the same percentage. Stop with a message that says what
            // to fix instead of a bare duplicate-key error. To list the offending bands:
            //   SELECT GradingSchemeId, MinPercentage, COUNT(*) FROM GradeDefinitions
            //   GROUP BY GradingSchemeId, MinPercentage HAVING COUNT(*) > 1;
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [GradeDefinitions]
                           GROUP BY [GradingSchemeId], [MinPercentage] HAVING COUNT(*) > 1)
                BEGIN
                    THROW 51000, N'Two grade bands in the same grading scheme start at the same minimum percentage. Correct them under Exams > Grading Schemes, then apply this migration again.', 1;
                END;
                """);

            // Production's indexes do not match the migrations (audit H18): indexes on
            // existing columns may be missing, or may have been created by hand. Drop an old
            // index only if it is there, and create one on an existing column only if it is
            // not there yet.
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_GradeDefinitions_GradingSchemeId' AND object_id = OBJECT_ID(N'[GradeDefinitions]'))
                    DROP INDEX [IX_GradeDefinitions_GradingSchemeId] ON [GradeDefinitions];
                """);

            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ExamSubjectResults_ExamRegistrationId_ExamScheduleId_IsActive' AND object_id = OBJECT_ID(N'[ExamSubjectResults]'))
                    DROP INDEX [IX_ExamSubjectResults_ExamRegistrationId_ExamScheduleId_IsActive] ON [ExamSubjectResults];
                """);

            migrationBuilder.AddColumn<string>(
                name: "GatewaySettlementKey",
                table: "PaymentRequestLogs",
                type: "nvarchar(260)",
                maxLength: 260,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StudentRegistrationId",
                table: "ExamRegistrations",
                type: "int",
                nullable: true);

            // Give existing exam forms their student where it is known for certain: the
            // voucher the student paid with. The semester enrolment is deliberately not
            // used, because older forms could be attached to a classmate's enrolment.
            // EXEC keeps the new column out of this batch's compile step.
            migrationBuilder.Sql(
                """
                EXEC(N'
                    UPDATE er
                    SET er.[StudentRegistrationId] = av.[StudentRegistrationId]
                    FROM [ExamRegistrations] er
                    INNER JOIN [ApplicationVouchers] av ON av.[Id] = er.[ApplicationVoucherId]
                    INNER JOIN [StudentRegistrations] sr ON sr.[Id] = av.[StudentRegistrationId]
                    WHERE er.[StudentRegistrationId] IS NULL;
                ');
                """);

            migrationBuilder.Sql(
                """
                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ResultRecords_RegistrationNumber' AND object_id = OBJECT_ID(N'[ResultRecords]'))
                    CREATE INDEX [IX_ResultRecords_RegistrationNumber] ON [ResultRecords] ([RegistrationNumber]);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentRequestLogs_GatewaySettlementKey",
                table: "PaymentRequestLogs",
                column: "GatewaySettlementKey",
                unique: true,
                filter: "[GatewaySettlementKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_GradeDefinitions_GradingSchemeId_MinPercentage",
                table: "GradeDefinitions",
                columns: new[] { "GradingSchemeId", "MinPercentage" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExamSubjectResults_ExamRegistrationId_ExamScheduleId_IsActive",
                table: "ExamSubjectResults",
                columns: new[] { "ExamRegistrationId", "ExamScheduleId", "IsActive" })
                .Annotation("SqlServer:Include", new[] { "SubjectOfferingId", "TenantId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExamRegistrations_StudentRegistrationId_IsActive",
                table: "ExamRegistrations",
                columns: new[] { "StudentRegistrationId", "IsActive" },
                filter: "[StudentRegistrationId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_ExamRegistrations_StudentRegistrations_StudentRegistrationId",
                table: "ExamRegistrations",
                column: "StudentRegistrationId",
                principalTable: "StudentRegistrations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ExamRegistrations_StudentRegistrations_StudentRegistrationId",
                table: "ExamRegistrations");

            migrationBuilder.DropIndex(
                name: "IX_ResultRecords_RegistrationNumber",
                table: "ResultRecords");

            migrationBuilder.DropIndex(
                name: "IX_PaymentRequestLogs_GatewaySettlementKey",
                table: "PaymentRequestLogs");

            migrationBuilder.DropIndex(
                name: "IX_GradeDefinitions_GradingSchemeId_MinPercentage",
                table: "GradeDefinitions");

            migrationBuilder.DropIndex(
                name: "IX_ExamSubjectResults_ExamRegistrationId_ExamScheduleId_IsActive",
                table: "ExamSubjectResults");

            migrationBuilder.DropIndex(
                name: "IX_ExamRegistrations_StudentRegistrationId_IsActive",
                table: "ExamRegistrations");

            migrationBuilder.DropColumn(
                name: "GatewaySettlementKey",
                table: "PaymentRequestLogs");

            migrationBuilder.DropColumn(
                name: "StudentRegistrationId",
                table: "ExamRegistrations");

            migrationBuilder.CreateIndex(
                name: "IX_GradeDefinitions_GradingSchemeId",
                table: "GradeDefinitions",
                column: "GradingSchemeId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamSubjectResults_ExamRegistrationId_ExamScheduleId_IsActive",
                table: "ExamSubjectResults",
                columns: new[] { "ExamRegistrationId", "ExamScheduleId", "IsActive" },
                filter: "[ExamScheduleId] IS NOT NULL");
        }
    }
}
