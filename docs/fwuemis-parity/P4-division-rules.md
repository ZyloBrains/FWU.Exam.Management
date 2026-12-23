# P4 · Division from the CGPA: Distinction, First, Second, Pass

FWUEMIS printed a division on transcripts and convocation lists, read off a table of CGPA bands (`Division`, 26 rows): Distinction, First, Second and Pass, each with a Nepali name, kept per level, per faculty where a faculty had its own bands (Agriculture, Engineering), and in two regimes, OLD and NEW. The new application had no division at all and no cumulative GPA. A grading scheme now owns its CGPA bands, the Grading Schemes pages edit them, the FWUEMIS bands are seeded onto the schemes, and the student's marksheet page shows the program CGPA so far and the division it earns.

This is the fourth item of the rule-parity work (Phase 7 of the roadmap). It sits on top of P1 to P3.

## What changed

- **Domain.** `DivisionRule` (grading scheme, minimum and maximum CGPA, name, Nepali name, display order), owned by `GradingScheme.DivisionRules` and deleted with the scheme. `DivisionRules.Resolve` reads the band for a CGPA rounded to two places (a CGPA above the top band still earns the top band, one below the lowest earns none); `DivisionRules.Cgpa` is the FWUEMIS CGPA, the credit-weighted mean of grade points rounded to two places.
- **Grading Schemes pages** (Exams › Grading Schemes). Create and Edit have a "Division (CGPA bands)" editor under the grade bands: name, Nepali name, minimum and maximum CGPA. Bands must have a name, lie within 0 to 4, have minimum at or below maximum, and must not overlap; touching bands such as 3.00 to 3.49 and 3.50 to 4.00 are fine. Details lists the bands. `GradingSchemeService` loads them and syncs them on save like the grade bands.
- **Student marksheet page.** A "Program summary (published results)" card: exams published, credits counted, CGPA so far, and the division with its Nepali name. Only published results count; per subject the latest published attempt counts; a failed or token-graded subject counts with 0 points as in FWUEMIS, and the card says the division is final only once every subject is passed. When the program's scheme has no bands the card says so. The print layout is unchanged.
- **Seed.** `DivisionRuleSeeder` (development) and `Migrations/Prod_SeedDivisionRules.sql` (production) put the FWUEMIS bands on the schemes by name, only on a scheme that has no bands yet, so edits made on the page are never overwritten. 47 rows across 13 schemes on the local copy of production.
- **Database.** Migration `20261223201819_AddDivisionRules`: the `DivisionRules` table and one index. Nothing else changes.

## The FWUEMIS bands and which scheme gets them

| FWUEMIS bands | Distinction | First | Second | Pass | Schemes |
| --- | --- | --- | --- | --- | --- |
| Undergraduate, OLD | 3.50 to 4.00 | 3.00 to 3.49 | 2.00 to 2.99 | none | UG New, FWU UG Old, FWU UG BA.LLB New, FWU UG New |
| Undergraduate, NEW | 3.60 to 4.00 | 3.00 to 3.59 | 2.40 to 2.99 | 2.00 to 2.39 | FWU UG New (From 2025), FWU BSC MLT (From 2024), FWU BPH (From 2025) |
| Graduate, OLD (Distinction, Very Good, Good, Fair) | 4.00 | 3.70 to 3.99 | 3.30 to 3.69 | 3.00 to 3.29 | FWU Graduate New, FWU Graduate Old |
| Graduate, NEW | 3.60 to 4.00 | 3.20 to 3.59 | 2.80 to 3.19 | 2.20 to 2.79 | FWU Graduate New 2081 (From 2025) |
| Engineering (First Division with Distinction) | 3.60 to 4.00 | 3.00 to 3.59 | 2.00 to 2.99 | 1.00 to 1.99 | FWU UG BE Old |
| Agriculture, OLD | 3.56 to 4.00 | 2.96 to 3.55 | 2.36 to 2.95 | 1.00 to 2.35 | FWU UG AG Old |
| MPhil | 3.60 to 4.00 | 3.30 to 3.59 | 3.00 to 3.29 | none | FWU MPhil |

**To confirm with the office.** FWUEMIS never recorded which batches the OLD and NEW regimes applied to. The mapping above follows the grade groups: the groups marked "From 2025" (and MLT "From 2024") are taken as NEW, everything older as OLD. If the office applies the NEW bands from another year, the fix is one edit per scheme on the Grading Schemes page; the seed never overwrites an edited scheme.

## Why this way

- **Bands on the scheme, not a separate level-and-faculty table.** The scheme is already resolved per program and academic year, so it stands for level, faculty and regime at once, and the office edits one thing. FWUEMIS's `Division.LevelName` even held "Engineering", a faculty, which shows the table was really keyed by scheme.
- **CGPA over published results only.** The student sees nothing from unpublished marks (R1); a CGPA that moved with every marks save would leak them.
- **Latest attempt per subject.** A re-sat subject replaces its earlier grade, as a transcript shows it.
- **Division shown "so far".** FWUEMIS printed the division at completion. Until the transcript (item 5) exists, the marksheet page is where a student can see it; the card says when it is not yet final.

## How it was checked

`DivisionRulesTests`, 10 methods (one with 6 cases): the band at the FWUEMIS boundaries (3.49 First, 3.50 Distinction), rounding before reading, a CGPA above the top band, below the lowest band, no bands; the CGPA as the credit-weighted mean rounded to two places, ignoring subjects without credits and null with none; the service returns the bands and adds, updates and removes them on save, and leaves them alone when the form sends none.

`StudentProgramSummaryTests`, 9 cases: unpublished marksheets ignored; the latest attempt per subject wins; the CGPA is weighted and rounded; a failed subject counts with 0 and flags the card; the division comes from the scheme's bands; no bands means no division; no published exam means no CGPA.

The full suite with the CI filter has 873 tests at this commit, all passing. The solution builds.

Both production scripts were run on a throwaway database holding the 13 scheme names and one unrelated scheme: 47 bands on exactly the 13 schemes, Nepali text intact, a second run added nothing. Then on the local copy of production: 47 bands, every scheme covered.

The work was done by three parallel workers (persistence and seed, admin pages, student page) on shared pieces prepared first; one test had wrong arithmetic in its comment and expectation (25/8 is 3.13, not 3.25) and was corrected.

## Deploying it

Run, in this order, before the new code goes out:

1. `FWU.Exam.Management.Infrastructure/Data/Migrations/20261223201819_AddDivisionRules.sql`: creates the empty table.
2. `Migrations/Prod_SeedDivisionRules.sql`: the 47 bands. Skips any scheme that already has bands or whose name differs from the list; such a scheme gets its bands on the Grading Schemes page.

Both are safe to run twice. No existing row changes. After the deploy, students see the summary card as soon as they have a published result; the office should confirm the OLD/NEW mapping above and adjust bands on the page where needed.

## Left open

- The division belongs on the transcript and the convocation list (items 5 and the convocation work), which do not exist yet; this item gives them the rule and the data.
- FWUEMIS also printed the division per exam form (`ExamRegistration.Division`), but that column is empty on all 259,524 forms, so nothing per form was built.
