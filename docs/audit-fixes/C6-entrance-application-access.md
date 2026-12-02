# C6 · Entrance applications open only in the browser that verified the voucher

Anyone could read an entrance applicant's personal details, and change or misuse their application, by counting ids in the URL. Now an application's pages open only in a browser that verified the voucher's code, together with the payer's name and phone number, within the last two hours.

## What was wrong

Entrance applicants have no account, so all their pages in `EntranceController` (Exams area) are `[AllowAnonymous]`. Voucher ids and application ids are sequential.

- `Confirmation(int id)` loaded any application by id and showed the name, email, phone number, college, program, academic year and voucher number. A script could walk `/Exams/Entrance/Confirmation/1..N`.
- `ApplyStep(int voucherId)` (GET) showed the form for any voucher, prefilled when it had an application: date of birth, citizenship number, parents' names and phone numbers, address, previous schools.
- The `ApplyStep` POST accepted any `voucherId`. For a Submitted or Rejected application it overwrote the fields and, when new files were sent, the uploads (`UpdateStepApplicationAsync`). For a voucher with no application yet, it created one against that voucher's payment. The audit missed one more fault: for an application Under Review or Approved, the POST fell through to `SubmitStepApplicationAsync` and created a second application for the same voucher. Only the GET checked the status, and `EntranceExamApplications.ApplicationVoucherId` has no unique index.

The audit's fix (remember the voucher proven on Verify Payment) would not have been enough on its own, because `EntranceExamApplicationService.VerifyPaymentAsync` proved little:

- `MatchesNameAndPhone` counted a blank name or phone as a match, and the controller let blanks through. The voucher code alone was enough.
- Name and phone were matched with `Contains`, so one letter of the name or one digit of the phone matched.
- A code shorter than six characters was matched against the end of every voucher number, so a one-character code matched the first voucher ending in that character.
- For that comparison it loaded every voucher, with its exam schedule, into memory (audit H15). When two vouchers shared the last six characters, it checked name and phone on the first one only.

## What changed

**Access cookie.** New `IEntranceVoucherAccess` and `EntranceVoucherAccess` in `Web/Helpers/EntranceVoucherAccess.cs`, registered as a singleton in `EntryPoint.cs`. `Grant` adds a voucher id to the cookie `.FWU.EntranceAccess`; `IsGranted` checks for it.

- The value is the list of verified voucher ids, protected with ASP.NET Core Data Protection (`ITimeLimitedDataProtector`, purpose `FWU.Exam.Management.EntranceVoucherAccess.v1`): signed, encrypted, and valid for 2 hours from the latest grant.
- It is a browser-session cookie (no `Expires`), `HttpOnly`, `SameSite=Lax`, `Secure` when the request is HTTPS, path `/`. It holds up to 20 voucher ids; the oldest drop off.
- A forged, altered or expired cookie, or one made with other keys, counts as no access.

**Where access is granted and checked**, in `EntranceController`:

- Only the Verify Payment POST grants, after `VerifyPaymentAsync` returns a voucher.
- Both `ApplyStep` actions check the voucher id first, before reading the database or saving any upload.
- `Confirmation(id)` loads the application and checks its `ApplicationVoucherId`. A missing application gets the same answer as someone else's.
- A refusal redirects to Verify Payment with "Please verify your payment to open your application." (`VerifyPaymentFirst`).

**One application per voucher.** The `ApplyStep` POST now looks up the voucher's application before validation and uploads. If it is Under Review or Approved, the POST redirects to Confirmation with a message that it cannot be edited. Otherwise it updates the existing application, or creates the first one, as before.

**Verifying a payment** (`VerifyPaymentAsync`):

- Code, name and phone are all required. The controller asks for a missing name or phone ("Please enter the full name and phone number you used when paying.").
- Codes shorter than 6 characters are refused. The shortest accepted form is the last six characters of a voucher number.
- Name: at least 3 characters, found in the voucher's name, case ignored.
- Phone: digits only, at least 7, and one number must end with the other, so "+977 98-1234 5678" matches 9812345678.
- The last-six-characters lookup now filters in SQL (`EndsWith`), takes the 50 newest candidates and returns the one whose name and phone match. This is the main part of audit H15.
- The eSewa transaction code lookup is unchanged apart from the stricter checks above.
- `VerifyPayment.cshtml`: the name field is `required minlength="3"`, the phone field `required`.

**Rate limit.** New policy `entrance-verify` in `EntryPoint.cs`, on the Verify Payment POST: 20 requests per 5 minutes per client IP address, fixed window, no queue. Above that, the app's existing handler answers 429 with "Too many attempts. Please try again in N seconds."

## Why this way

- **A cookie, not the session the audit sketched.** The class comment: nothing is stored on the server, so the cookie survives an app restart and works across instances "as long as the Data Protection key ring does". The app's session store is `AddDistributedMemoryCache`, which lives in one process. The cookie needs only the Data Protection key ring, which H21 is to persist and share. Until then it has the same weakness (see Left open).
- **Several vouchers per browser.** "One browser may fill in forms for several applicants (a help desk, a family)." The audit's sketch held one voucher id.
- **Two hours.** "Long enough to fill in the form with its uploads; short enough for a shared computer." The limit is part of the protected value, so editing the cookie cannot extend it. The cookie itself has no expiry date: "it ends when the browser closes, or after Lifetime if it stays open."
- **The same answer for "no such application" and "not yours"**, "so ids cannot be probed". Before, a missing id gave 404.
- **Granting only on Verify Payment.** The audit's sketch also named `ESewaSuccess`. That action does not open the form: its `PaymentSuccess` page shows the voucher code and links to Verify Payment. So every way to an application passes the same check.
- **Hardening verification in the same change.** The cookie is only as strong as the check that grants it. The service comment: this "is the only proof of identity an entrance applicant gives, so all three values are required: a six-character code can be guessed, and a guessed code must not open someone's application." The minimum lengths stop a single letter or digit from matching. Comparing phone digits from the end accepts a country code and separators.
- **20 attempts per 5 minutes per address.** This limits guessing. It is not lower because "several applicants can share one address".
- **The status and access checks come before the uploads**, so a refused POST saves no file. This also does what H21 asks of the entrance form ("move the entrance upload after the voucher check").

## How it was checked

`EntranceApplicationAccessTests` is new: 25 test cases (11 `[Fact]` and two `[Theory]` with 4 and 10 rows). It drives `EntranceController` with the real `EntranceExamApplicationService` on in-memory SQLite (`TestDb`), through a small fake browser that sends back the cookie the server set. It proves:

- Confirmation: before verifying, the applicant's own id, another applicant's id and an unknown id all redirect to Verify Payment. After verifying, only the applicant's own application shows.
- ApplyStep GET shows the form only for the verified voucher.
- ApplyStep POST cannot overwrite another applicant's application. On an application Under Review it redirects to Confirmation and creates no second one.
- Access granted in one browser does not carry to another.
- Verification succeeds with the full code, with code and name typed in lower case, with the last six characters and the first name, and with a phone typed with country code and separators (4 rows).
- It fails without all three values, with codes of 1 and 4 characters, a one-letter name, a one-digit phone, or another applicant's name or phone (10 rows).
- Two vouchers with the same last six characters: each payer gets their own.
- A failed verification grants nothing.
- The cookie: forged, altered, other-key and missing cookies are refused, and so is an expired one. It is `HttpOnly` and `SameSite=Lax`, has no `Expires` or `Max-Age`, and keeps an earlier voucher when a second one is granted.

All 25 pass. Also checked live against a throwaway LocalDB database built from the migrations. At this commit the full suite has 392 tests, and all pass except the three `StudentDashboardServiceTests` cases that already failed on `develop` (the H19 commit marks them `Category=KnownFailure`).

## Deploying it

- No database change and no new settings. The cookie uses the app's default Data Protection keys.
- Applicants will notice:
  - Verify Payment now insists on the name and phone number used when paying, and refuses codes shorter than 6 characters.
  - Saved or shared links to `ApplyStep?voucherId=N` or `Confirmation/N` lead to Verify Payment, unless this browser verified that voucher in the last 2 hours and has not been closed since.
  - More than 20 attempts from one address in 5 minutes get a plain-text 429 page.
  - Anyone who opened the form before the release has no cookie. On submit they are sent to Verify Payment and must fill the form in again.
- Until H21 is done, a restart (every deployment is one) or a second instance can invalidate the cookie, with the same effect. Deploy outside busy application periods.
- Help desk staff: applicants need the voucher code or eSewa transaction code, plus the name and phone number used when paying.

## Left open

- The Data Protection key ring is not yet persisted or shared (H21), so a restart or a second server can invalidate the cookie. The class comment says so.
- An applicant who takes more than 2 hours must verify again, and the late POST is refused, losing what was typed.
- Each new grant restarts the 2 hours for every voucher in the cookie, and applicants cannot end access themselves. On a shared computer, earlier vouchers stay open until the browser is closed.
- The cookie is `Secure` only when the request is HTTPS (`Request.IsHttps`), while the app's other cookies are always `Secure` outside Development.
- The rate limit counts per IP address and per app instance. Applicants behind one address share 20 attempts per 5 minutes.
- H15's indexed computed column for the last six characters is not added. The `EndsWith` lookup runs in SQL but cannot use an index seek.
- Verification is still knowledge-based: whoever has the code, the name and the phone number can open the application.
