# H8 · Sanitize notice HTML so a tenant admin cannot run script as a SuperAdmin

Notice content is HTML written by tenant admins and was shown without any filtering, so a FacultyAdmin could plant script that ran when a SuperAdmin opened the notice. Notice HTML is now cleaned with the HtmlSanitizer package when it is saved and again when it is shown.

## What was wrong

- Notices are meant to be HTML: the Create and Edit pages say "HTML supported". `NoticesController.Create` and `Edit` (POST) saved `NoticeContent` as posted, and `Areas/Core/Views/Notices/Details.cshtml` and `Delete.cshtml` rendered it with `@Html.Raw(Model.NoticeContent)`.
- FacultyAdmins hold `notices.view`, `notices.create`, `notices.edit` and `notices.delete` in `Permissions.RolePermissions`. SuperAdmins hold every permission.
- So a FacultyAdmin could save `<img src=x onerror=...>` in a notice, and the handler ran with the SuperAdmin's rights when a SuperAdmin opened that notice's Details or Delete page in the tenant. This was a second path from tenant admin to SuperAdmin.
- Only those two pages render the content as HTML. The list, the PDF and the CSV and Excel exports use the plain-text `NoticePreview`.

## What changed

**A configured sanitizer.** New package reference `HtmlSanitizer` 11.0.74 (namespace `Ganss.Xss`) in `FWU.Exam.Management.Web.csproj`. New `Helpers/NoticeHtml.cs` with `NoticeHtml.CreateSanitizer()`, which takes the package defaults and changes two things:

- removes the form tags from the allowed list: `form`, `input`, `button`, `select`, `option`, `optgroup`, `textarea`, `fieldset`, `legend`, `label`, `datalist`, `output`, `keygen`, `meter`, `progress`;
- adds `mailto` and `tel` to the allowed link schemes.

`EntryPoint.cs` registers the result once, as a singleton `Ganss.Xss.IHtmlSanitizer`. In the words of the `NoticeHtml` summary: "Only harmless formatting is kept; script, event handlers, script-bearing links, frames and form controls are dropped."

**Cleaned on save.** `NoticesController` now takes `IHtmlSanitizer`. A private `KeepOnlySafeHtml(Notice)` runs at the start of the `Create` and `Edit` POST actions, before the model-state check, and replaces `NoticeContent` with its sanitized form. If nothing is left, it adds a model error on `NoticeContent`: "Nothing in the notice content can be shown. Scripts, frames and form fields are not allowed." Blank input is left to the existing `[Required]` check.

**Cleaned on display.** `Details.cshtml` and `Delete.cshtml` inject `IHtmlSanitizer` and render `Sanitizer.Sanitize(Model.NoticeContent ?? string.Empty)`.

## Why this way

- **Sanitize, not encode.** Notices are HTML on purpose. Encoding would show the tags as text; `NoticeHtml` keeps the formatting, and a test checks that it survives.
- **On save and on display.** Cleaning on display covers notices saved before this change, which are not rewritten (the audit's reason). Cleaning on save means what is stored is already clean, and lets the controller refuse a notice that would be empty instead of saving a blank one.
- **Form controls removed on top of the defaults.** From the code comment: "A notice has no reason to collect input, and a form in one could post a reader's typing to another site."
- **One shared instance.** The `NoticeHtml` comment says sanitizing is thread-safe, so one instance serves the whole application.
- **One factory for the app and the tests.** `NoticeHtmlTests` call `NoticeHtml.CreateSanitizer()`, so they test the same configuration the app registers.
- The package is the one the audit proposed (`Ganss.Xss.IHtmlSanitizer`).

## How it was checked

- `NoticeHtmlTests` (new), 23 cases; all 23 pass:
  - `Sanitize_RemovesAnythingThatCanRunScriptOrCollectInput` (19): event handlers on `img`, `p` and `svg`; `script`, also inside `math`/`mtext`; `javascript:` links, also in mixed case; `data:` links; `iframe`, `object`, `embed`, `meta` refresh, `base`, `link` and `style` elements; `javascript:` inside a `style` attribute; `form`, `input` and `textarea`.
  - `Sanitize_KeepsOrdinaryFormatting` (1): headings, bold, italic, list items, table cells, an `https:` link and a `mailto:` link survive.
  - `Sanitize_KeepsTheTextAroundWhatItRemoves`, `Sanitize_LeavesPlainTextAlone` and `Sanitize_ANoticeThatIsOnlyScriptBecomesEmpty` (1 each). The last one is the case that triggers the controller's error.
- The tests cover the sanitizer configuration, not the controller or the views.
- At this commit the full suite has 509 tests, and all pass except the three known `StudentDashboardServiceTests` failures, marked `Category=KnownFailure` (see H19).

## Deploying it

- New NuGet package `HtmlSanitizer` 11.0.74 in the web project. It is restored and published with the app. No database or configuration change.
- Existing notices are not rewritten. They are cleaned each time they are shown, and stored clean the next time someone edits and saves them.
- Authors will notice that script, frames (for example an embedded video or map) and form fields disappear from a saved notice without a message. A notice with nothing left after cleaning cannot be saved.
- After release, open a few existing notices to check they still look right.

## Left open

- The sanitizer keeps its defaults for `style` attributes and for images from other sites. A notice can load an image from any HTTPS site (the CSP allows `img-src https:`), so that site sees the reader's IP address and when the notice was opened. Inline styles can still change how a notice looks.
- Authors get no message when only part of the content is removed.
- No test covers `KeepOnlySafeHtml` or the two views.
- The CSP still allows inline script (M5), so it would not stop a sanitizer bypass.
