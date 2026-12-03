# C1 · The confirm-email page no longer signs anyone in

Anyone who knew a user's id, or only their email address, could get a session as that user, SuperAdmin included, through the email-confirmation page. The page now only confirms the address and points the visitor to the login page, and the framework's two self-registration pages, one of which handed out working confirmation links, return 404.

## What was wrong

`ConfirmEmailModel.OnGetAsync` in `Web/Areas/Identity/Pages/Account/ConfirmEmail.cshtml.cs` took `userId`, `code` and `returnUrl`.

- **Confirmed account: signed in with no check.** If the account's email was already confirmed, the page called `signInManager.SignInAsync(user)` without looking at `code`, then redirected to `returnUrl` (local URLs only) or the dashboard. Any user id with any code gave a session as that user. User ids appear in the audit log.
- **Unconfirmed account: signed in after confirming.** The page ran `ConfirmEmailAsync` and, on success, also signed the user in.
- `SignInAsync` issues the sign-in cookie directly, so the password, lockout and two-factor checks of the login page never ran.
- An unknown id got `404 Unable to load user with ID '…'`, which told an outsider which ids exist. For an unconfirmed account, a malformed `code` threw an unhandled `FormatException`.

The app also still served two pages of the Identity default UI. `AddDefaultIdentity` adds them, and the app had never overridden them:

- `/Identity/Account/Register` let anyone create an account, although accounts are created by the exam office.
- `/Identity/Account/RegisterConfirmation?email=…` shows a working confirmation link, with the user's id and a valid code, for any existing account's email when the registered `IEmailSender` is the framework's no-op sender. The app registers no `IEmailSender`, so the no-op sender is the one in use. Combined with the sign-in above, an email address was enough to get a session as that account. The audit marked this part Likely: it follows the framework's code, and nobody ran it.

## What changed

**Confirm-email page** (`ConfirmEmail.cshtml.cs`, `ConfirmEmail.cshtml`):

- The page model no longer takes `SignInManager`. It never signs anyone in and never redirects after a confirmation. The `returnUrl` parameter is gone. The app's own confirmation links (`ResendEmailConfirmation`, `Manage/Email`, `ExternalLogin`, `ProfileController`, `StudentDashboardController`) never set it.
- The code is always checked with `userManager.ConfirmEmailAsync`, also for an account that is already confirmed.
- A valid link shows "Email confirmed. Please sign in." An unknown user, a code that cannot be decoded (the `FormatException` is now caught) and an invalid or expired code all show the same message: "Error confirming your email. The link is invalid or has expired."
- The page has a new "Go to sign in" link to `/Identity/Account/Login`.
- The model is marked `[AllowAnonymous]`. A request without `userId` or `code` still redirects to `/Index`.

**Registration pages closed.** New `Register.cshtml` / `Register.cshtml.cs` and `RegisterConfirmation.cshtml` / `RegisterConfirmation.cshtml.cs` in `Areas/Identity/Pages/Account` override the framework pages at the same routes. `OnGet` and `OnPost` return `NotFound()`. Both models are `[AllowAnonymous]`, so every caller, signed in or not, gets the 404. The `.cshtml` files hold only `@page`, `@model` and a comment.

No new settings, permissions or database objects.

## Why this way

- **Sign-in happens only on the login page.** A confirmation link proves control of a mailbox, not knowledge of the password, so the visitor must still pass the password, lockout and two-factor checks (comment on `ConfirmEmailModel`).
- **The code is checked even for confirmed accounts.** The audit's sketch skipped confirmed accounts and only rendered the page. The patch always validates the token: "Confirming twice is harmless; skipping the check is what let anyone in" (code comment).
- **One message for every failure,** so the page cannot be used to test which user ids exist (code comment).
- **Override the pages instead of keeping them.** Accounts are created by the exam office only (comment in `Register.cshtml.cs`). The `RegisterConfirmation` override stops the link leak whichever email sender is registered. The audit's other suggestion, registering a real `IEmailSender`, is not part of this change (see Left open).

## How it was checked

- No automated tests were added or changed, and no existing test covers these pages.
- The change was checked by reading the code paths.
- At this commit the full suite has 323 tests, and all pass except the three `StudentDashboardServiceTests` cases that already failed on `develop` (the H19 commit marks them `Category=KnownFailure`). The test project references the Web project, so that run compiles these pages, but no test exercises them.

## Deploying it

- No database script, setting or permission change.
- **What users will notice.** Opening an email-confirmation link no longer signs them in. They see "Email confirmed. Please sign in." and sign in on the normal login page. A `returnUrl` on an old link is ignored.
- `/Identity/Account/Register` and `/Identity/Account/RegisterConfirmation` return 404 to everyone.

## Left open

- **Keep the two override pages.** They are `[AllowAnonymous]`, and so are the framework's own `Register` and `RegisterConfirmation` page models, so the private-by-default fallback policy that C7 adds later does not apply to these routes. The 404 handlers are what close them.
- The audit also suggested registering a real `IEmailSender`. Not done. The app sends its own mail through `INotificationService`, and with `RegisterConfirmation` closed the no-op sender no longer hands out links. A framework page that relied on `IEmailSender` would send nothing.
- `ExternalLogin.cshtml.cs` still redirects a newly created external-login account to `./RegisterConfirmation`, which is now a 404. No external login provider is configured, so the path cannot be reached today. Change it if a provider is added.
- Sessions obtained through the old page before the release are not ended by this change. The old page wrote no log line of its own; looking for past misuse means searching the web server's request logs for `/Identity/Account/RegisterConfirmation` and `/Identity/Account/ConfirmEmail`.
