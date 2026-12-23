using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FWU.Exam.Management.Infrastructure.Data.Migrations
{
    /// <summary>
    /// H10: unique indexes that stop a second active exam form for the same student and
    /// exam, a second active result for the same form and subject, a second active admit
    /// card for a form, and a second enrolment for the same admission and semester.
    ///
    /// Existing rows stay exactly as they are. Each index is filtered to rows whose Id is
    /// above the highest Id in the table when the index is created, so the duplicates the
    /// table already holds neither block the index nor need removing. A table with no
    /// duplicates under the key gets the index on all its rows (threshold 0).
    ///
    /// The indexes are created with dynamic SQL, because the threshold is read from the
    /// database at that moment, so they are not part of the EF model. Later migrations
    /// leave them alone. The tests run on SQLite without them; the create paths check for
    /// an existing row themselves and give the same answer.
    /// </summary>
    public partial class AddUniqueIndexesForNewRows : Migration
    {
        private static readonly (string Index, string Table, string Columns, string Filter, string DuplicateKey, string DuplicateFilter)[] Indexes =
        [
            ("UX_ExamRegistrations_Student_Schedule_NewRows", "ExamRegistrations",
                "[StudentRegistrationId], [ExamScheduleId]",
                "[IsActive] = 1 AND [StudentRegistrationId] IS NOT NULL",
                "[StudentRegistrationId], [ExamScheduleId]",
                "[IsActive] = 1 AND [StudentRegistrationId] IS NOT NULL"),
            ("UX_ExamSubjectResults_Form_Offering_NewRows", "ExamSubjectResults",
                "[ExamRegistrationId], [SubjectOfferingId]",
                "[IsActive] = 1",
                "[ExamRegistrationId], [SubjectOfferingId]",
                "[IsActive] = 1"),
            ("UX_HallTickets_ExamRegistration_NewRows", "HallTickets",
                "[ExamRegistrationId]",
                "[IsActive] = 1",
                "[ExamRegistrationId]",
                "[IsActive] = 1"),
            ("UX_SemesterEnrollments_Admission_Instance_NewRows", "SemesterEnrollments",
                "[StudentAdmissionId], [SemesterInstanceId]",
                "",
                "[StudentAdmissionId], [SemesterInstanceId]",
                "1 = 1"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (index, table, columns, filter, duplicateKey, duplicateFilter) in Indexes)
            {
                // A filtered index accepts column tests only, so a key with no other
                // condition is filtered on Id alone.
                var indexFilter = filter.Length == 0 ? "" : filter + " AND ";
                migrationBuilder.Sql($@"
SET QUOTED_IDENTIFIER ON;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'{index}' AND object_id = OBJECT_ID(N'[{table}]'))
BEGIN
    DECLARE @threshold_{table} int = 0;
    IF EXISTS (SELECT 1 FROM [{table}] WHERE {duplicateFilter} GROUP BY {duplicateKey} HAVING COUNT(*) > 1)
        SELECT @threshold_{table} = ISNULL(MAX([Id]), 0) FROM [{table}];
    DECLARE @sql_{table} nvarchar(max) = N'CREATE UNIQUE INDEX [{index}] ON [{table}] ({columns}) WHERE {indexFilter}[Id] > ' + CAST(@threshold_{table} AS nvarchar(20)) + N';';
    EXEC sys.sp_executesql @sql_{table};
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'{index}' AND object_id = OBJECT_ID(N'[{table}]'))
        THROW 51010, N'The index {index} was not created; the script stops here and rolls back.', 1;
    PRINT N'Created {index} for rows with Id above ' + CAST(@threshold_{table} AS nvarchar(20));
END;
ELSE
    PRINT N'Already there: {index}';");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (index, table, _, _, _, _) in Indexes)
            {
                migrationBuilder.Sql($"DROP INDEX IF EXISTS [{index}] ON [{table}];");
            }
        }
    }
}
