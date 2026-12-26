-- P7 (FWUEMIS parity): the Nepali names FWUEMIS held for programs, degrees, levels, faculties and
-- subjects, read from its Program, Level, Faculty and SubjectDetail tables on 24 December 2026.
-- Updates only the new Nepali columns (Programs.ProgramNameNepali, Programs.DegreeNameNepali,
-- Levels.LevelNameNepali, Faculties.NameNepali, SubjectCatalogs.SubjectNameNepali), and only
-- rows whose Nepali column is still NULL, so a name the office has typed is never overwritten.
-- Changes no other column, inserts and deletes nothing. Safe to run twice: a second run
-- changes nothing. Rows matched by ProgramCode, LevelName, OfficeCode and SubjectCode; a row
-- that does not exist in production is simply skipped.
--
-- Run AFTER the migration script that adds the columns
-- (Data/Migrations/20261223210755_AddNepaliNamesAndTenantSettings.sql).
--
-- Statements: 15 program names, 26 degree names, 4 levels, 7 faculties, 7 subjects
-- (59 in all). Runs of spaces and line breaks inside the FWUEMIS values were collapsed
-- to single spaces. FWUEMIS held Nepali names for only 7 subject codes; the rest are typed
-- on the Subject Catalogs page. See the P7-nepali-names-and-office-settings write-up (removed from the repo 27 Dec 2026; in git history).
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

-- Programs and degrees, matched by program code.
UPDATE p SET DegreeNameNepali = N'व्यवसाय अध्ययनशास्त्री' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L004' AND p.DegreeNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'व्यापार प्रशासनशास्त्री' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L005' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'कम्प्युटर विज्ञान तथा सूचना प्रविधि' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L008' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'विज्ञानशास्त्री' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L008' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'ग्रामीण विकास अध्ययन' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L009' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'कलाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L009' AND p.DegreeNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'कलाशास्त्री' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L011' AND p.DegreeNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'शिक्षाशास्त्राचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L012' AND p.DegreeNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'शिक्षाशास्त्री' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L013' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'सिभिल इन्जिनियरिङ्ग' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L092' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'इन्जिनियरिङ्गशास्त्री' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L092' AND p.DegreeNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'व्यवसाय व्यवस्थापनाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L093' AND p.DegreeNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'विज्ञानशास्त्री' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L094' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'समाजशास्त्र' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L096' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'कलाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L096' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'अंग्रेजी' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L097' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'कलाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L097' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'नेपाली' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L098' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'कृषिशास्त्री' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L104' AND p.DegreeNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'व्यवसाय अध्ययनशास्त्री' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L113' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'कम्प्युटर इन्जिनियरिङ्ग' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L117' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'इन्जिनियरिङ्गशास्त्री' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L117' AND p.DegreeNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'व्यवसाय प्रशासनाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L119' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'विकास अध्ययन' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L124' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'कलाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L124' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'अर्थशास्त्र' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L126' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'कलाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L126' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'कन्सट्रक्सन प्रोजेक्ट म्यानेजमेन्ट' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L131' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'विज्ञानाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L131' AND p.DegreeNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'व्यापार प्रशासनाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L134' AND p.DegreeNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'दर्शनाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L143' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'नेपाली शिक्षा' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L144' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'दर्शनाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L144' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'अन्य भाषिका लागि अंग्रेजी शिक्षण' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L149' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'दर्शनाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L149' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'पाठ्यक्रम, योजना तथा नेतृत्व' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L150' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'दर्शनाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L150' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'नेपाली' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L151' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'दर्शनाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L151' AND p.DegreeNameNepali IS NULL;
UPDATE p SET ProgramNameNepali = N'अंग्रेजी' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L152' AND p.ProgramNameNepali IS NULL;
UPDATE p SET DegreeNameNepali = N'दर्शनाचार्य' FROM [dbo].[Programs] p WHERE p.ProgramCode = N'L152' AND p.DegreeNameNepali IS NULL;

-- Levels, matched by English name (the new Levels table carries the FWUEMIS names).
UPDATE l SET LevelNameNepali = N'स्नातक' FROM [dbo].[Levels] l WHERE l.LevelName = N'Undergraduate' AND l.LevelNameNepali IS NULL;
UPDATE l SET LevelNameNepali = N'स्नातकोत्तर' FROM [dbo].[Levels] l WHERE l.LevelName = N'Graduate' AND l.LevelNameNepali IS NULL;
UPDATE l SET LevelNameNepali = N'एम.फिल.' FROM [dbo].[Levels] l WHERE l.LevelName = N'MPhil Leading to Ph.D' AND l.LevelNameNepali IS NULL;
UPDATE l SET LevelNameNepali = N'विद्यावारिधी' FROM [dbo].[Levels] l WHERE l.LevelName = N'Ph.D.' AND l.LevelNameNepali IS NULL;

-- Faculties, matched by office code (FWUEMIS FacultyCode = Faculties.OfficeCode).
UPDATE f SET NameNepali = N'कृषि विज्ञान' FROM [dbo].[Faculties] f WHERE f.OfficeCode = N'L103' AND f.NameNepali IS NULL;
UPDATE f SET NameNepali = N'शिक्षाशास्त्र' FROM [dbo].[Faculties] f WHERE f.OfficeCode = N'L006' AND f.NameNepali IS NULL;
UPDATE f SET NameNepali = N'इन्जिनियरिङ्ग' FROM [dbo].[Faculties] f WHERE f.OfficeCode = N'L091' AND f.NameNepali IS NULL;
UPDATE f SET NameNepali = N'मानविकी तथा सामाजिकशास्त्र' FROM [dbo].[Faculties] f WHERE f.OfficeCode = N'L003' AND f.NameNepali IS NULL;
UPDATE f SET NameNepali = N'कानून' FROM [dbo].[Faculties] f WHERE f.OfficeCode = N'L140' AND f.NameNepali IS NULL;
UPDATE f SET NameNepali = N'व्यवस्थापन' FROM [dbo].[Faculties] f WHERE f.OfficeCode = N'L001' AND f.NameNepali IS NULL;
UPDATE f SET NameNepali = N'विज्ञान तथा प्रविधि' FROM [dbo].[Faculties] f WHERE f.OfficeCode = N'L002' AND f.NameNepali IS NULL;

-- Subjects, matched by subject code (every catalog row with the code, in every office).
UPDATE c SET SubjectNameNepali = N'अनिवार्य नेपाली १' FROM [dbo].[SubjectCatalogs] c WHERE c.SubjectCode = N'C.Nep.110' AND c.SubjectNameNepali IS NULL;
UPDATE c SET SubjectNameNepali = N'अनिवार्य नेपाली १' FROM [dbo].[SubjectCatalogs] c WHERE c.SubjectCode = N'C.Nep.110N' AND c.SubjectNameNepali IS NULL;
UPDATE c SET SubjectNameNepali = N'नेपाली नाटक र एकाङ्की' FROM [dbo].[SubjectCatalogs] c WHERE c.SubjectCode = N'Nep.Ed.233' AND c.SubjectNameNepali IS NULL;
UPDATE c SET SubjectNameNepali = N'नेपाली नाटक र एकाङ्की' FROM [dbo].[SubjectCatalogs] c WHERE c.SubjectCode = N'Nep.Ed.233N' AND c.SubjectNameNepali IS NULL;
UPDATE c SET SubjectNameNepali = N'नेपाली कवि र कविता' FROM [dbo].[SubjectCatalogs] c WHERE c.SubjectCode = N'Nep.Ed.234' AND c.SubjectNameNepali IS NULL;
UPDATE c SET SubjectNameNepali = N'नेपाली कवि र कविता' FROM [dbo].[SubjectCatalogs] c WHERE c.SubjectCode = N'Nep.Ed.234N' AND c.SubjectNameNepali IS NULL;
UPDATE c SET SubjectNameNepali = N'0' FROM [dbo].[SubjectCatalogs] c WHERE c.SubjectCode = N'PHY 484' AND c.SubjectNameNepali IS NULL;

COMMIT;
