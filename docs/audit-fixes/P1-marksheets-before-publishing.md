# P1 · Marksheets to check and print before results are published

Before publishing an exam's results, the exam office could see each student's GPA and Pass or Fail, but not the subject marks behind them. There is now a Marksheets page: one page per student with every subject's marks, grade and grade point, the GPA and the result. It can be printed for one student or for all. It is reached from Results → Marksheets in the side menu, and from Publish Results.

P items are changes to publishing results. This one was asked for on 4 December 2026: "before publish results there should be marksheet generation page for the individual exam result of students that show students subject marks, which will be later after publishing will be shown to the students in their student dashboard". This document covers the office page. Showing the same marksheet to students is not done yet (see "Left open").

## What was wrong

- The Publish Results preview listed students with symbol number, registration number, name, birth date, GPA and result. The subject marks and grades it calculated them from were not shown anywhere before publishing.
- Nothing showed whether a student's result was already published.
- The preview never loaded the semester, so the semester name it returned was always empty. The preview page took it from elsewhere, so nobody noticed.

## What changed

- **The Marksheets page** (`Exams/PublishResults/Marksheets`). One A4 page per student, in the layout of the student's printed Academic Record, with marks added:
  - the student's name, roll number, registration number, college, program, faculty, exam, exam type, semester and academic year;
  - per subject: code, title, credit hours, theory, practical, internal and total marks, grade, grade value, grade point and Pass or Fail;
  - total credit hours, total grade points, GPA and result.
- **Print one or all.** Each student's page prints on its own sheet, without the application's menus.
- **Not published or published.** Each page is headed either "Not published - for checking only" or "Published".
  - Until a student's result is published, the GPA and result are the ones publishing will write.
  - Once it is published, they are the published ones.
- **Results → Marksheets in the side menu** (`Exams/Marksheets`). The user chooses a college, then an exam, and gets the exam's students with their GPA, result and whether it is published:
  - only colleges in the user's scope that have exam forms are offered; when there is only one, as always for a college admin, it is chosen;
  - only exams the chosen college has exam forms for are offered, newest academic year first;
  - each student has a "View" link, and the page has "All Marksheets" and a "Publish Results" link for the chosen exam and college.
  The Results section of the menu is now also marked active on the Publish Results pages.
- **On the Publish Results preview:**
  - an "All Marksheets" button;
  - a "Published" column;
  - a "View" link for each student's marksheet;
  - a warning sign when one of the student's stored grades differs from the grade publishing calculates.
- **Which grade is shown.** Each subject shows the grade stored with its result, which is the grade the student's own marksheet shows.
  - Publishing works out the GPA and result from a grade it calculates from the total marks. When that grade differs from the stored one, the stored grade is marked `*`, and a note under the table names the calculated grade.
  - When a published GPA or result differs from what the marks give now, a note shows the values calculated now.
- **Who can open it.** Both pages have the same permission and scope as Publish Results: `resultrecords.manage`. A college admin sees only their college, and a faculty admin only their faculty's colleges and programs.
- **What the service returns.** `PublishResultsService.GetPreviewAsync` now also returns:
  - per subject: the result's id, the stored grade, that grade's grade point, and whether it is a pass;
  - per student: whether the result is published, with the published GPA and result;
  - the faculty, level, exam type and semester names.

## Why this way

- **On the Publish Results page.** It is the last step before publishing. The page uses the same calculation as publishing, so the GPA and result shown are exactly what publishing writes.
- **The stored grade, not the calculated one.** The student's marksheet shows the stored grade, so the office checks what the student will see. The difference is marked because the GPA does not use the stored grade.
- **"Published" means the student can see it.** A result is counted as published when a result record exists for this exam and the student's registration number. That is the match the student's marksheet uses.
- **Nothing is stored.** The marksheet is built from the stored results every time it is opened, so it cannot fall out of step with them.

## How it was checked

`PublishResultsMarksheetTests`, 12 cases:

- Each subject comes with its marks, its stored grade (trimmed and in capitals), that grade's grade point and pass, and the grade publishing calculates. The GPA and result are the ones publishing writes, and the result is not published.
- A stored grade the scheme does not define is reported as differing from the calculated one, without a grade point.
- A published result's GPA and result are returned as stored, while the values calculated from the marks are still returned.
- Another student's published result, or the same student's result of another exam, does not count as published.
- After publishing, every student is shown as published.
- The page shows every student, or only the one asked for.
- A form that is not in the exam and college is not found.
- A college admin of another college is refused.
- Results → Marksheets offers the college, then only the exams the college has forms for, then the students.
- It chooses a college admin's own college and refuses another.
- It ignores an exam the chosen college has no forms for, so the user chooses again.

With the published-result lookup and the stored grade removed from the service, 4 of the first 9 cases fail; the 3 menu-page cases were added afterwards. With the change in place, all 12 pass, and so do the 11 existing publishing tests.

The full suite, with the filter CI uses, has 720 tests on this branch, which also holds the result import, and all pass.

Read-only check on the local development database, for the 2019 Agriculture exams (86 and 87, 1,517 results on 190 forms): every subject has credit hours, and 3 stored grades are not in the grading scheme. Those 3 belong to the Humanities student registered under BSc Agriculture, and they show without a grade value.

Not checked: the page in a running app or a browser, and the printout on paper. No test sends requests through the app (audit H24).

## Deploying it

- No database change, no settings, and no change to stored data. The page only reads.
- Users with `resultrecords.manage` (super admins, faculty admins and college admins) see a new Marksheets item under Results, and the new button, column and link on Publish Results.
- `wwwroot/css/tailwind.css` is rebuilt (`npm run tailwind:build`), because the new pages use colours the committed file did not contain (the sky badges). The committed file was out of date, so the rebuild also adds classes that other pages already in `develop` use, and 11 that only the Result Import page on this branch uses (76 added in all), and drops 13 that no file uses. The deploy workflow builds its own copy, so production does not depend on this file.

## Left open

- **Students do not see marks yet.** These are the next step:
  - The student's Marksheet page shows grades, not marks.
  - Its menu item is hidden for students.
  - It finds a student's exam forms only through the online application (the voucher), so a form that names its student only through `StudentRegistrationId`, such as one the result import links, shows no subjects.
- **Old results are recalculated by publishing.** For results imported from the old system, the GPA and result shown before publishing are recalculated from the marks, not the official ones. Publishing is refused anyway for an exam that holds results from the old system.
- **The heading is fixed.** Like the student's marksheet, it reads "Office of the Controller of Examinations, Mahendranagar, Kanchanpur" for every exam office.
- **A form with no registration number.** The student cannot see that result after publishing. The marksheet says so, but publishing does not stop for it.
