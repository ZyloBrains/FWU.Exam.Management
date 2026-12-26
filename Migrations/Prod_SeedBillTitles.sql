-- G3 (fee catalogue): the Office of the Controller of Examinations' fee schedule, read from
-- FWUEMIS FeeName and FeeDetail (FUExamsDb legacy.FeeName / legacy.FeeDetail staging) on
-- 24 December 2026, inserted as bill titles of tenant 1 (Office of the Controller of
-- Examinations). Inserts only: a row is added when no bill title of tenant 1 carries its fee
-- code ([Code]), so a second run changes nothing and titles the office has since edited,
-- renamed or deactivated are never touched. Updates and deletes nothing; touches no other table.
--
-- Category is the FWUEMIS fee name, except that the transcript, provisional, migration and
-- original certificate fees and the duplicate marksheet fee are grouped as 'Certificate': the
-- category the application prices certificate issues from (by type name and level in the title
-- name). FWUEMIS held no Active flag on any FeeDetail row (all NULL): every row is seeded
-- active. Amounts are the FWUEMIS FeeAmount values. Spacing inside parentheses was tidied and
-- one FWUEMIS typo ("Udergraduate") corrected; codes are verbatim.
--
-- Run AFTER the migration script that adds the columns
-- (Data/Migrations/<id>_AddBillTitleCodeAndScheduleFeeLinks.sql), which creates
-- BillTitle.Code and the three ExamSchedule.*BillTitleId links. Nothing is linked to a
-- schedule by this script: the office links titles on the Exam Schedule form.
--
-- Statements: 29 guarded INSERTs. See the G1-G3-retotal-portal-fees write-up (removed from the repo 27 Dec 2026; in git history).
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM [Tenants] WHERE [Id] = 1)
    THROW 50000, N'Tenant 1 (Office of the Controller of Examinations) does not exist; nothing seeded.', 1;

IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/007.1')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Examination Fee (Undergraduate - Semester)', N'03/007.1', N'Examination Fee', 1, 800.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/007.2')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Examination Fee (Undergraduate - Yearly)', N'03/007.2', N'Examination Fee', 1, 900.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/007.3')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Examination Fee (Graduate)', N'03/007.3', N'Examination Fee', 1, 1200.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/004.1')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Registration Fee (National Board)', N'03/004.1', N'Registration Fee', 1, 1000.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/004.2')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Registration Fee (Foreign Board)', N'03/004.2', N'Registration Fee', 1, 1500.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/019.1')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Late Fee (Registration - National Board)', N'03/019.1', N'Late Fee', 1, 1000.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/019.2')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Late Fee (Registration - Foreign Board)', N'03/019.2', N'Late Fee', 1, 1500.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/019.3')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Late Fee (Undergraduate Examination - Semester)', N'03/019.3', N'Late Fee', 1, 800.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/019.4')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Late Fee (Undergraduate Examination - Yearly)', N'03/019.4', N'Late Fee', 1, 900.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/019.5')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Late Fee (Graduate Examination)', N'03/019.5', N'Late Fee', 1, 1200.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/008.1')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Practical Fee (Undergraduate)', N'03/008.1', N'Practical Fee', 1, 200.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/008.2')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Practical Fee (Graduate)', N'03/008.2', N'Practical Fee', 1, 300.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/018')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Retotaling Fee', N'03/018', N'Retotaling Fee', 1, 500.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/015.1')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Transcript Fee (Undergraduate)', N'03/015.1', N'Certificate', 1, 1000.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/015.2')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Transcript Fee (Graduate)', N'03/015.2', N'Certificate', 1, 1500.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/015.3')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Provisional Certificate Fee (Undergraduate)', N'03/015.3', N'Certificate', 1, 500.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/015.4')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Provisional Certificate Fee (Graduate)', N'03/015.4', N'Certificate', 1, 750.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/015.5')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Migration Certificate Fee', N'03/015.5', N'Certificate', 1, 500.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/015.6')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Original Certificate Fee (Undergraduate)', N'03/015.6', N'Certificate', 1, 1500.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/015.7')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Original Certificate Fee (Graduate)', N'03/015.7', N'Certificate', 1, 2000.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/024.1')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Duplicate Mark Sheet Fee', N'03/024.1', N'Certificate', 1, 200.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/024.2')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Duplicate Registration Card', N'03/024.2', N'Duplicate Registration Card Fee', 1, 125.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/024.3')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Certification Fee', N'03/024.3', N'Miscellaneous', 1, 200.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'05/001')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Convocation Deposit', N'05/001', N'Convocation Deposit', 1, 4000.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/017.1')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Convocation Fee (Undergraduate)', N'03/017.1', N'Convocation Fee', 1, 1500.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/017.2')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Convocation Fee (Graduate)', N'03/017.2', N'Convocation Fee', 1, 2000.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/017.3')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Convocation Application Fee', N'03/017.3', N'Convocation Fee', 1, 50.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'03/017.4')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Convocation Fee (Guardian)', N'03/017.4', N'Convocation Fee', 1, 250.00);
IF NOT EXISTS (SELECT 1 FROM [BillTitle] WHERE [TenantId] = 1 AND [Code] = N'10')
    INSERT INTO [BillTitle] ([TenantId], [BillTitleName], [Code], [Category], [IsActive], [Amount])
    VALUES (1, N'Miscellaneous', N'10', N'Miscellaneous', 1, 0.00);

COMMIT;
GO
