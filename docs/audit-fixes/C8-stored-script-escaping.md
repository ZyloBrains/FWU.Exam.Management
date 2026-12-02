# C8 · Escape student and applicant text before admin pages render it

Names, emails and other text typed by students and entrance applicants were inserted into admin pages as HTML by JavaScript, so a student could plant script that ran in an administrator's session. That text is now escaped where the pages build HTML, and the email fields that students and applicants fill in refuse markup characters.

## What was wrong

**Emails accepted markup.** `ProfileController.UpdateProfile` checked a new email only against `^[^@\s]+@[^@\s]+\.[^@\s]+$`. That pattern accepts `<`, `>`, `=` and quotes, so `<img/src/onerror=alert(1)>@a.bc` passed. For a student, the same action then copied the email into `StudentRegistration.Email`. `ResendEmailVerification` used the same pattern. Anonymous entrance applicants (`EntranceController.ApplyStep`) had only the `[EmailAddress]` attribute on `EntranceExamApplication.Email`, which checks little more than a single `@`. When an application is converted, `EntranceExamApplicationService` copies the applicant's names and email into the new student registration and admission.

**Admin pages wrote that text as HTML.** Many views build table rows, cards and dropdown options as JavaScript strings and insert them with `innerHTML`, jQuery `.html()` or `.append()`, without escaping. For example, `StudentRegistrations/Index.cshtml` had `${item.fullName || '-'}` and `${item.email || '-'}`. With the email above, the script ran as soon as an admin opened the registrations list. The audit notes it could read antiforgery tokens and create a SuperAdmin user.

**Razor values inside inline JavaScript.** `BackupRestore/Index.cshtml` had `confirm('Restore database from @backup.FileName?...')`, `SymbolNumberGeneration/Index.cshtml` had `confirm('Unassign symbol number @s.SymbolNumber for @s.StudentName?')`, and `StudentCategories/Index.cshtml` had `deleteStudentCategory(@item.Id, '@item.StudentCategoryName')`. Razor HTML-encodes the value, but the browser decodes the attribute before it runs the code, so a `'` in the value (a student name, for instance) ends the JavaScript string.

**No second line of defence.** The Content Security Policy in `SecurityHeadersMiddleware` allows `'unsafe-inline'` and `'unsafe-eval'`, so it does not stop an injected handler.

## What changed

**One escaping helper.** `window.esc(value)` in `wwwroot/js/site.js` turns `null` and `undefined` into an empty string and replaces ``& < > " ' ` = /`` with numeric character references. This is the character set the audit proposed. Its comment says it is safe for element text and quoted attribute values, and not enough inside inline JavaScript. `site.js` held only template comments and no page loaded it. `Views/Shared/_Layout.cshtml` and `Areas/Exams/Views/Shared/_PaymentLayout.cshtml` now load it after jQuery and before each view's `Scripts` section.

**Escaping where pages build HTML.** 107 values on 104 lines in 20 views now go through `esc()`; the audit had counted 66 template-string lines. They were found with a scan script, then by hand for forms the scan missed, such as concatenation with the value in parentheses (`'<td>' + (s.fullName || '-') + '</td>'`). The manual pass also found the Razor values inside inline handlers described below; the audit had listed one of them, in `SymbolNumberGeneration/Index`. Numeric ids such as `${item.id}` are left as they are. The main groups:

- List pages: `StudentRegistrations/Index` (registration number, name, academic year, faculty, contact, email, status) and `AdmitCards/Index` (admit card number, schedule, student, registration number, date), in the table and in the mobile cards.
- Marks entry: `Areas/Exams/Views/Shared/_MarksEntryWizard.cshtml`, used by the theory, practical and college-admin marks dashboards (student names, registration and symbol numbers, subject names and codes, curriculum names, the marks shown in the preview).
- Student data in forms: the student search results in `StudentAdmissions/Create`, the qualification rows in `StudentRegistrations/Create` and `Edit` (values placed in `value="..."`), and the generated registration number in `StudentRegistrations/Details` and `Edit`.
- Dropdowns filled by AJAX (locations, colleges, programs, semesters, subjects and similar lookups) in the Colleges, Entrance, ExamRegistrations, ExamSchedules, InternalMarks, StudentAdmissions, StudentRegistrations and SubjectOfferings views.
- The applicant's review summary in `Entrance/ApplyStep`, and the outcome label in `PaymentReconciliation/Index`.

**Razor values out of inline JavaScript.** In the three views named above, the value now sits in a `data-` attribute (`data-confirm`, `data-name`) and the handler reads `this.dataset.confirm` or `this.dataset.name`. Inside an attribute, Razor's HTML encoding is enough. The restore prompt keeps its blank line through `&#10;&#10;`.

**A stricter email rule.** New `EmailAddressRules.IsValid(string?)` in `FWU.Exam.Management.Domain/Validation`. After trimming, an address must:

- be at most 254 characters (`EmailAddressRules.MaxLength`);
- contain none of ``< > " ' ` ( ) [ ] \ , ; :``, and no whitespace or control characters;
- parse with `MailAddress.TryCreate` to exactly the same text (no display name, no list);
- have one `@` with text before it, and a domain that contains a dot, does not start or end with one, and has no `..`.

It is used in three places:

- `ProfileController.UpdateProfile`, for the new address (the existing 50-character limit stays), and to decide whether the current address counts as valid for the "already verified and cannot be changed" lock. A saved address that fails the new rule can therefore be replaced by its owner.
- `ProfileController.ResendEmailVerification`: no link is sent to a saved address that fails the rule, and the user is asked to update it.
- `EntranceController.ApplyStep` (POST): an applicant's email, when given, must pass, or the Email field shows "Please enter a valid email address."

## Why this way

- **Escape on output, by one rule.** This is the audit's proposal: one helper in `site.js`, called at each value. The rule written in `site.js` is to escape every value that is not markup you wrote yourself. So dropdown names from admin-maintained tables and fixed placeholders are wrapped too, not only fields a student can type. Each fix wraps one value on an existing line, and the HTML built for ordinary values is the same as before.
- **Data attributes for inline handlers.** HTML escaping does not protect a value inside inline JavaScript, as the `site.js` comment says. Read from a `data-` attribute, the value never becomes part of the code.
- **Validate the input as well.** The `EmailAddressRules` comment gives the reason: the old pattern accepted markup "which then travelled to admin pages", and each refused character "is useful for breaking out of HTML or a header". Escaping protects the pages fixed here; the rule stops the markup when it is typed. One test covers a `\r\nBcc:` header injection.
- **Stricter than the audit's sketch.** The audit proposed `MailAddress.TryCreate`, an exact-match check and refusing ``< > " ' ` ( )``. The patch also refuses `[ ] \ , ; :`, whitespace and control characters, and adds the length and domain checks. The refused characters are, in the code's words, "never needed by a real mailbox here".
- **CSP left alone.** Tightening the policy is a separate audit item (M5).

## How it was checked

- `EmailAddressRulesTests` (new), 23 cases:
  - `AcceptsOrdinaryAddresses` (4): a plain address, dots and `+`, `_` and `-` with a subdomain, surrounding spaces.
  - `RejectsEverythingElse` (18): the audit's payload; quote, apostrophe and backtick break-outs; a display name; a comma-separated list; `@@`; a domain with no dot; leading, double and trailing dots in the domain; a space; a `\r\nBcc:` header; no local part; no `@`; empty, blank and `null`.
  - `RejectsAnAddressLongerThanTheLimit` (1).
- No automated test covers `esc()` or the views. Checked live on a throwaway LocalDB database: the escaped list pages rendered correctly.
- At this commit the full suite has 415 tests, and all pass except the three `StudentDashboardServiceTests` cases that already failed on `develop` (the H19 commit marks them `Category=KnownFailure`).

## Deploying it

- No database or configuration change.
- `site.js` is now loaded on every page that uses `_Layout` or `_PaymentLayout`, with `asp-append-version`, so browsers fetch the new file. An "esc is not defined" error in the browser console would mean it did not load.
- Students and applicants will see "Please enter a valid email address." for an address with a refused character, apostrophes included. A student whose saved address fails the rule gets "The email on your account is not a valid email address. Update it before requesting verification." when asking for a verification link.

## Left open

- The CSP still allows inline script and `eval` (M5), so any place this sweep missed can still be used.
- `StudentDashboardController.UpdateEmail` still checks the new address with `EmailAddressAttribute`, which accepts `<img/src/onerror=...>@a.bc`, and `ConfirmEmailChange` copies the confirmed address into `StudentRegistration.Email`. No page posts to the action, but it is reachable, and the change takes effect once the link sent to the new address is opened. It should use `EmailAddressRules` or be removed.
- `Views/Profile/EditProfile.cshtml` still uses the old pattern to decide whether to show the email as verified, so for an address that fails only the new rule the page and the server disagree.
- Some legal addresses are refused, for example `o'brien@example.com`.
- A few admin-maintained names still go into HTML without `esc()`, for example the academic year, program, level and semester names in `renderStep2Context` in `_MarksEntryWizard.cshtml`.
- Nothing enforces `esc()` in new code; this was a one-off scan plus a manual pass. `esc()` exists only where `site.js` is loaded: `_StandaloneLayout`, the `_AuthLayout` files and pages with `Layout = null` do not load it.
- Data saved before the release is not checked. Markup already stored in an email or a name now shows as text on the fixed pages but stays in the database. A one-off search for `<` and `>` in those columns would show whether anything was planted.
- Emails typed by staff (registration, admission and user forms) keep the `[EmailAddress]` attribute.
