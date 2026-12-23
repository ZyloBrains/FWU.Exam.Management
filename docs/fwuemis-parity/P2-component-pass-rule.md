# P2 · Every component must pass: theory, practical and internal marks each against their own pass mark

FWUEMIS failed a subject whenever one of its components fell short of that component's pass mark, whatever the total came to. The new application graded by the total percentage alone, so a student with 20 of 60 in theory and 38 of 40 in internal marks got a C and a pass. The grading service now judges theory, practical and internal marks each against their own pass mark; a subject with any component short is failed with the scheme's fail grade and 0 grade points, in marks entry, in the result import's check and in publishing.

This is the second item of the rule-parity work (Phase 7 of the roadmap). It builds on P1 and sits on top of it.

## What FWUEMIS did

The last three updates of `prUpdateThreshold` fail a subject whose theory mark is below `TheoryPassMark`, whose internal mark is below `InternalPassMark`, or whose practical mark is below `PracticalPassMark`, each only when the component's full mark is above 0: the grade letter becomes the failing component's grade and the grade point `0.00`. In the data (read on 24 December 2026): of the subject rows with a numeric theory mark under the theory pass mark, 280,614 have grade point 0 and 24,417 do not (the latter are the office's later threshold and marginal updates, which Phase 7 keeps as history). Of the rows with an internal mark under the internal pass mark, all 34 have grade point 0. 2,091 active subjects carry an internal pass mark.

## What changed

- **`GradeCalculationService.IsStudentPassing`** has an overload that takes the internal marks: a theory, practical or internal mark that has been entered and is under its component's pass mark fails the subject. A component not yet entered is not judged, as before. The two-mark overload is kept and ignores internal marks; the overload that takes the result row now judges all three.
- **`FailingGrade(scheme)`** is the grade a failed subject gets: the scheme's lowest failing band (for example F, 0 points), or F with 0 points when the scheme has no failing band.
- **`AssignGrades`** (every marks save and the import) grades by the total only when every component passes; otherwise the subject gets the failing grade and the remark Fail. Supplementary rows follow the same rule, and now also get the fail letter rather than a pass letter next to a Fail remark.
- **Publishing** applies the same rule per subject: the failing grade with 0 points goes into the GPA with the subject's credits, and the student's result is Fail. Regular and supplementary forms are judged alike.

Nothing stored changes until a row is saved, imported or its schedule republished.

## Why this way

- **Judge only what is entered.** Marks entry is spread over weeks and over different people (college internal marks, office theory marks). A missing component must not fail a student before it is typed, so the rule mirrors the existing theory and practical checks.
- **The scheme's fail band, not a fixed letter.** Schemes differ (UG, Graduate, MPhil, BPH), and some name their fail band differently; the lowest failing band is what the total would have reached anyway.
- **The import keeps its strictness.** A workbook row whose grade is a pass letter while a component is under its pass mark is now reported as not matching the calculated grade, as any other mismatch is. The remaining FWUEMIS data goes in through the Phase 5 SQL import, which carries the legacy grades verbatim and reports differences instead of rejecting rows.

## DNS: not implemented, decision needed

FWUEMIS has a third result status, `DNS`, on 1,250 exam forms. The roadmap listed it with this item. It is not implemented, because the data does not support the reading "did not sit":

- Only 1 of the 1,250 forms has every subject absent; 1,249 have graded subjects. Conversely, 16,013 forms with every subject absent are marked Fail or Pass, not DNS.
- 1,017 of the 1,250 forms have a subject marked `INC` (incomplete), typically a project, internship or thesis paper with no marks next to passed papers, and most are final semesters of Master programs (M.Ed., MBS, MA Sociology).
- No FWUEMIS procedure or view sets or reads `DNS`; it was typed by the office.

So `DNS` most likely means "did not submit" (a project, thesis or internship still outstanding) and marks a result the office holds back rather than one the rules decide. The office should confirm the meaning and the rule. The likely implementation afterwards is a per-form result status the office sets, together with the result confirmation lock (item 3), rather than a value computed from marks.

## How it was checked

`ComponentPassRuleTests`, 8 cases: internal marks judged against their pass mark and not judged when missing or when the subject has none; the two-mark overload unchanged; a theory short of its pass mark fails although the total is a C; an internal short fails although the total is a B; every component at its pass mark grades by the total; a supplementary row with a short internal gets the fail grade; the failing grade is the scheme's lowest fail band, or F; publishing fails the student with 0 points for a subject whose theory is short while its total would pass.

One existing test changed: `SavePractical_OnPartialSchedule_UpdatesPinnedRowInPlaceWithBatchScheme` saved 10 of 40 practical marks against a pass mark of 16 and expected the batch scheme's pass letter; under the FWUEMIS rule that is a fail, so the test now saves 20 and still proves the batch scheme is used.

The full suite with the CI filter has 839 tests at this commit, all passing. The solution builds.

## Deploying it

- No database change, no settings, no permission.
- After the deploy, a marks save, import commit or republish applies the rule to the rows it touches. Already published results are untouched until republished; the publish preview shows the stored and the recalculated grade side by side, with an asterisk where they differ.
