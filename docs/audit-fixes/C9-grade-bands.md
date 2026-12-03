# C9 · Percentages between two grade bands get the right grade

A percentage that fell between two stored grade bands, such as 89.33% between A (80-89) and A+ (90-100), matched no band and was graded by a built-in pass/fail fallback, usually as C. Grades are now decided by each band's starting percentage, so every percentage gets the highest band it reaches.

## What was wrong

`GradeCalculationService.ResolvePercentage` looked for a band with `percentage >= MinPercentage && percentage <= MaxPercentage` and took the first one by `DisplayOrder`. Two things broke that:

- The bands are stored with whole-number ceilings: 0-39, 40-49 ... 80-89, 90-100.
- The percentage was worked out in `float` (`totalMarks / totalFullMarks * 100f`) and never rounded. 67 out of 75 came out as 89.33333206176758.

Any percentage above one band's ceiling and below the next band's floor (89.33, 79.5, 69.33, 59.5 and so on) matched no band. The code then fell through to the scale meant for programs with no grading scheme: C (grade point 2.0, Pass) at 40% or more, F below. So 67 out of 75 was stored as C instead of A. The audit found 1,627 graded results in these gaps in the dev database, and 1,398 subject offerings with 75 full marks, where most marks give a fractional percentage.

The audit speaks of the overall grade. The theory and practical grades (`CalculateTheoryGrade`, `CalculatePracticalGrade`) go through the same method and had the same gap.

Nothing stopped two bands of one scheme from starting at the same percentage, and `GradingSchemesController` saved whatever bands were posted.

## What changed

**The percentage.** A new private `ToPercentage(obtained, fullMarks)` divides in `decimal` and rounds once, to two places, half away from zero: 67 of 75 is 89.33. Two places is also the precision of the stored `MinPercentage` (`decimal(5,2)`). It throws `InvalidOperationException` when marks or full marks are not finite numbers, when full marks are zero or less, or when either is larger than 1,000,000. `CalculateGrade`, `CalculateTheoryGrade` and `CalculatePracticalGrade` all use it.

**The band.** `ResolvePercentage` now takes the band with the highest `MinPercentage` that the percentage reaches; `DisplayOrder` only breaks ties. `MaxPercentage` no longer takes part in grading. It is still stored and shown on the grading-scheme screens. When a scheme has bands but none starts at or below the percentage (negative marks, or a scheme without a band at 0%), grading throws `InvalidOperationException`: "No grade band covers {p}% in grading scheme {Id} ('{Name}'). Check the marks and the scheme's lowest band."

**The fallback.** Unchanged. When no scheme is found for the program, or the scheme has no bands, grading still gives C at 40% or more and F below.

**The database.** `AppDbContext` declares a unique index on `GradeDefinitions (GradingSchemeId, MinPercentage)`. It reaches the database through the migration in the separate MIG commit, as `IX_GradeDefinitions_GradingSchemeId_MinPercentage` (see [MIG](MIG-database-migration.md)).

**The grading-scheme editor.** `GradingSchemesController.Create` and `Edit` run the posted bands through a new `DescribeBandProblem` before saving. It refuses:

- a minimum used by more than one band (the message lists them, for example "60% (B, C+)");
- a minimum below 0 or above 100;
- bands of which none starts at 0%.

The message shows at the top of the form, and nothing is saved. In `Edit` the bands are now parsed before the save block, so the check runs first. A scheme with no bands still passes.

## Why this way

- It follows the audit's recommendation: round once, take the highest band reached, never guess.
- Matching on the floor alone makes the stored ceilings irrelevant, so the existing bands work as they are stored.
- A percentage that no band covers now raises an error instead of falling back. The code comment calls a scheme without a band for it "a setup error to fix, never something to guess around". The fallback is what turned 89.33% into C without any sign of a problem.
- One rounding in `decimal` keeps float noise such as 89.33333206176758 out of the comparison. The audit calls this rounding the university's rule.
- With floor matching, two bands on the same floor would leave the grade to `DisplayOrder`. The comment in `AppDbContext` says two bands of one scheme "must never share a floor", and the unique index enforces it.
- The editor repeats that rule so an admin gets a message on the form. Neither `Create` nor `Edit` handles a unique-index violation from the save, so without the check it would end in an error page. The editor also enforces the 0% band, which an index cannot express.
- The edit form posts every band as a new row, and `GradingSchemeService.UpdateGradingSchemeAsync` deletes the old rows and inserts the new ones in one save. A test shows that this save still works with the unique index in place.
- The fallback was left as it is; what should happen there is still to be decided.

## How it was checked

`GradeCalculationServiceTests` gains 14 test cases. They run on the SQLite in-memory `TestDb`, which is built from the EF model, so the unique index exists there too.

- `CalculateGrade_PercentageBetweenBands_TakesTheHighestBandReached` (Theory, 9 cases), on a copy of the university's scheme with whole-number ceilings (A+ 90-100 down to F 0-39): 67/75 (89.33%) gives A, 59.5/100 gives B-, 52/75 (69.33%) gives B, 37/75 (49.33%) gives C, 29.5/75 (39.33%) gives F, and 90, 89.99, 40 and 0 out of 100 give A+, A, C and F. Each case checks the letter, the grade point and the pass flag.
- `CalculateGrade_RoundsToTwoPlaces_HalfAwayFromZero`: 79.996 of 200 (39.998%) rounds to 40.00 and gets C; 79.98 of 200 (39.99%) gets F.
- `AssignGrades_SixtySevenOfSeventyFive_IsGradedA_NotC`: the audit's example through `AssignGrades`; the theory and overall grades are A and the remark is Pass.
- `CalculateGrade_MarksNoBandCovers_Throws_InsteadOfGuessing`: -5 marks and NaN throw `InvalidOperationException`.
- `GradeDefinitions_CannotShareAMinimumWithinOneScheme`: the EF model has the unique index.
- `UpdateGradingScheme_ReplacingBandsThatKeepTheirMinimums_Succeeds`: replacing all of a scheme's bands with new rows that keep the same minimums saves under the index; minimums and letters are kept and every row is new.

`DescribeBandProblem` in the controller has no automated test.

At this commit the full suite has 358 tests, and all pass except the three `StudentDashboardServiceTests` cases that already failed on `develop` (the H19 commit marks them `Category=KnownFailure`). Every test in `GradeCalculationServiceTests` passes.

## Deploying it

- **Database script first.** The index comes with `FWU.Exam.Management.Infrastructure/Data/Migrations/20261202122204_AddSettlementKeyStudentLinkAndResultIndexes.sql`, which runs before this code is deployed. If two bands of one scheme start at the same percentage, the script stops with error 51000 and changes nothing; correct the bands under Exams > Grading Schemes and run it again. The [MIG](MIG-database-migration.md) document has a query that lists them.
- **Check that every grading scheme has a band starting at 0%.** The script does not check this. Where a scheme lacks one, marks below its lowest band can no longer be graded: marks entry and marks import list an error for that student or row and save the marks without a grade, and Publish Results fails for the whole schedule and college. To find such schemes:

  ```sql
  SELECT GradingSchemeId, MIN(MinPercentage) AS LowestMinimum
  FROM GradeDefinitions
  GROUP BY GradingSchemeId
  HAVING MIN(MinPercentage) > 0;
  ```

- **What users will notice.** A percentage between two bands now gets the band it reaches, usually a higher grade than before. Percentages are rounded to two places, so 39.998% counts as 40%. The grading-scheme editor refuses the band problems listed above.
- **After the deploy.** Results graded while the bug was live need regrading and republishing; there is no tool for that yet. Publish Results works grades and GPA out again from the marks each time it runs, so republishing corrects what it publishes. The grade letters stored on each `ExamSubjectResults` row (written by `AssignGrades` when marks are saved) stay as they are until those rows are regraded.

## Left open

- No tool to regrade and republish the affected results.
- The fallback is unchanged. It applies when no scheme is mapped to the program, and also to a scheme with no bands, which the editor still accepts. What it should do is still to be decided.
- Existing schemes are checked only for repeated minimums, by the migration. A missing 0% band or a minimum outside 0-100 is caught only when the scheme is next saved.
- There is no upper bound. A percentage above 100 (marks above full marks, or an offering whose full marks are all zero, which `CalculateGrade` treats as 1) now gets the top band; before, it fell to the fallback C.
- The editor still asks for a maximum percentage, which no longer affects grading.
- When the editor refuses the bands, the Edit form comes back with no programs selected; the form already did this after any validation error. Saving again without re-selecting them removes the scheme from all its programs, because `UpdateGradingSchemeAsync` drops assignments that are not posted, and those programs then fall back to the built-in scale unless another scheme is mapped to them.
