# R10 · Publishing no longer replaces results it did not publish

Publishing an exam for a college deletes every result stored for that schedule and college and writes new ones from the marks entered in this system. Every result in production came from outside the system, so publishing would have deleted them. Publishing now refuses while such results are there, and says why.

R items come from the product review of 3 December 2026; this one was found the same day, in the production checks for R9. The list is in [AUDIT-REMAINING-WORK.md](../../AUDIT-REMAINING-WORK.md), under "Result integrity".

## What was wrong

- `PublishResultsService.PublishResultsAsync` loads every `ResultRecord` of the schedule and college, removes them all, and adds one new record per cleared form, computed from the marks entered here. It has always worked this way.
- On 3 December 2026 production held 151,100 results, and none had been published by this system: all came from outside it, created between 2 August and 11 November 2026. Every version of the publishing code writes `ResultRecordMasterId = 0` on its results; none of the 151,100 has it.
- 150,515 of them were in a schedule and college with a cleared form, where publishing can run. One click on "Confirm Publish" would have deleted that college's results for the exam and written results computed from the marks entered here, for cleared forms only (R2). The confirmation dialog said only that it "will replace any existing published results". College admins hold the publish permission too (R5).

## What changed

- **The preview counts them.** `GetPreviewAsync` counts the results stored for the schedule and college that this system did not publish (master id other than 0, or none) and returns the count as `PublishResultsPreviewDto.NotPublishedHereCount`.
- **Publishing refuses.** While the count is above zero, `PublishResultsAsync` returns "Not published: … already has N result(s) that were not published in this system, such as results imported from the old system. Publishing would delete them, so nothing was changed." It returns before it deletes or writes anything.
- **The preview page says so.** It shows a red notice with the count, and a disabled "Publishing not available" button takes the place of "Confirm Publish".
- `PublishedHereMasterId` (0) names the marker in one place; the service writes it and checks for it.

Results this system published itself are replaced as before. Results of other colleges in the same schedule are not touched, as before.

## Why this way

- **Refuse, not ask.** A confirmation would still let one click delete results that exist nowhere else in the system, by anyone with the publish permission, college admins included. Refusing keeps them. A deliberate way to replace them can come with R4's reopen step.
- **The existing marker, no new column.** `ResultRecordMasterId = 0` already tells this system's results from the others in every version of the code, and production confirmed it: none of the 151,100 has it. A new column would need a schema change and a hand-run script on production (H18).
- **Per schedule and college.** That is what publishing deletes, so it is what the check counts.
- **In the service, not only on the page.** The page hides the button, but the refusal is in `PublishResultsAsync`, so a request that skips the page is refused too.

## How it was checked

`PublishResultsKeepsImportedResultsTests`, 5 cases:

- `Publish_IsRefused_AndChangesNothing_WhenAResultFromElsewhereIsStored`, for master id 7 and for none: publishing fails with the message, and the stored result is still the only one.
- `Publish_StillReplacesResultsThisSystemPublished`: a stored result with master id 0 is replaced by the new one.
- `ResultsFromElsewhere_InAnotherCollege_DoNotBlockPublishing_AndAreKept`.
- `Preview_CountsThisCollegesResultsThatThisSystemDidNotPublish`: two results from elsewhere (master id 7 and none), one published here, and one from elsewhere in another college give a count of 2.

With the refusal switched off for one run, the two refusal cases fail (the stored result is deleted) and the other three pass. With it on, all five pass.

`RegistrationStatusRulesTests.Publish_WritesOnlyTheClearedForm_AndRemovesAnOlderRecordForARejectedOne` seeds a result that stands for one this system published before R2. It now carries master id 0, as such a result does.

The full suite, with the filter CI uses, has 630 tests, and all pass. Not checked: the preview page in a browser.

## Deploying it

- No database change, no settings, and no change to stored data.
- After the deploy, publishing is unavailable for every exam and college that already holds results from outside the system; on 3 December 2026 that covered 150,515 of production's 151,100 results. Exams with no results yet, such as the six engineering exams found in the R1 checks, publish as before.

## Left open

- The app has no way to replace results that came from outside it. If the exam office needs to, for example to correct an imported result, that needs a deliberate step, which R4 (reopening published results) can provide.
- Results this system published can still be replaced at any time, with no reopen step (R4).
- Who may publish at all is R5.
