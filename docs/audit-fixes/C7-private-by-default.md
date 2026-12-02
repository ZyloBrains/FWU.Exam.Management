# C7 · Private by default, and the test-send pages need a permission

Anyone, signed in or not, could send email and SMS through the university's gateways from three test pages, because the app had no default authorization rule. Every endpoint now requires a signed-in user unless it is marked public, and the three test pages also need a permission and an anti-forgery token.

## What was wrong

- `EntryPoint.cs` called `builder.Services.AddAuthorization()` with no fallback policy. A controller, action or Razor Page with no authorization attribute was open to anonymous visitors.
- Seven controllers had no class-level attribute: the three test-send controllers in `Areas/Core/Controllers`, `HomeController`, `SectionController`, `TenantSelectController` and `EntranceController`. `EntranceController` puts an attribute on every action. The other six were reachable without sign-in.
- `TestEmailController`, `TestGumpNowEmailController` and `TestGumpNowSmsController` needed no permission, and their POST actions did not check an anti-forgery token. In the audit's words, an anonymous POST to `/tenant/{code}/Core/TestGumpNowEmail` sends any HTML to anyone from the university's own sender, so it passes SPF and DKIM. The SMS page spends paid credit. On failure the pages show `ex.Message`, which can name the SMTP host and port.
- `TenantSelectController.Index` listed every active tenant to anonymous visitors (audit L1, which also names `SectionController`). The section landing pages in `SectionController` opened without sign-in.

## What changed

**Private by default.** `EntryPoint.cs` sets `AuthorizationOptions.FallbackPolicy` to a policy that requires an authenticated user. ASP.NET Core applies it to every request whose endpoint declares no authorization of its own. An anonymous browser request is redirected to the login page by the existing cookie events; an AJAX request gets a 401. `PermissionPolicyProvider` passes `GetFallbackPolicyAsync` through to the default provider, which reads `AuthorizationOptions`, so the custom provider needed no change.

**Public endpoints are marked.**

- `HomeController.Index` (it redirects to the dashboard or to login) and `HomeController.Privacy` get `[AllowAnonymous]`. `HomeController.Entrance` and `Error` already had it.
- The Identity pages used before sign-in are listed once, in a `RazorPagesOptions` convention (`AllowAnonymousToAreaPage("Identity", ...)`): `Login`, `LoginWith2fa`, `LoginWithRecoveryCode`, `Lockout`, `AccessDenied`, `ExternalLogin`, `ForgotPassword`, `ForgotPasswordConfirmation`, `ResetPassword`, `ResetPasswordConfirmation`, `ConfirmEmail`, `ConfirmEmailChange` and `ResendEmailConfirmation` (all under `/Account/`), and the area's `/Error` page.
- `app.MapStaticAssets().AllowAnonymous()`. From the code comment: fingerprinted CSS and JS are endpoints too, and the login page needs them before sign-in.
- The public entrance flow needed no change. Each public action of `EntranceController` (payment verification, available schedules, the eSewa payment and return pages, the application steps, the confirmation and the lookups the form calls) already carries `[AllowAnonymous]`. Its admin actions carry a permission or a role.

**Test-send pages need a permission.** Each controller gets a class-level `[RequirePermission]`, so both the form (GET) and the send (POST) need it:

| Controller | Permission |
| --- | --- |
| `TestEmailController` | `smtp.edit` |
| `TestGumpNowEmailController` | `gumpnowemail.edit` |
| `TestGumpNowSmsController` | `sms.edit` |

Each POST `Index` action also gets `[ValidateAntiForgeryToken]`. The three views post through `<form asp-action="Index" method="post">`, and the form tag helper already writes the token, so the views are unchanged.

**Explicit sign-in on two controllers.** `SectionController` and `TenantSelectController` get `[Authorize]`.

## Why this way

- **A fallback policy, not an attribute per controller.** This is the audit's fix. Its stated benefit: every future controller starts private. A controller added without an attribute now fails closed (sign-in required) instead of open.
- **The fallback asks only for sign-in.** It is the policy the audit proposed. It decides only for endpoints that declare nothing; permission checks stay with `[RequirePermission]` on each controller.
- **Identity pages by convention.** From the code comment: one list covers the pages served by the Identity UI library as well as the ones overridden in `Areas/Identity`. Several overridden page models have no `[AllowAnonymous]` of their own (`ForgotPassword`, `ResetPassword`, `ConfirmEmailChange`, `AccessDenied`, `LoginWith2fa`, `LoginWithRecoveryCode`). Without the list, resetting a forgotten password would itself require sign-in.
- **The `.edit` permission of each channel.** These are the permissions the audit proposed. They already exist and guard the edit actions of `SmtpConfigurationsController`, `GumpNowEmailConfigurationsController` and `SmsConfigurationsController`, so no permission rows or scripts are needed.
- **`[Authorize]` on `SectionController` and `TenantSelectController`.** With the fallback policy in place it changes nothing at run time. It is the fix audit L1 proposes for these two controllers. The rest of L1 (HTTPS redirection, a `Secure` tenant cookie) is not part of this change.

## How it was checked

- No automated tests in this change. No test project sends requests through the app (audit H24), so neither the fallback policy nor the new attributes are covered.
- Live check on a throwaway LocalDB database built from the migrations: anonymous requests to the public pages succeeded, and protected URLs redirected to the login page.
- At this commit the full suite has 331 tests, and all pass except the three `StudentDashboardServiceTests` cases that already failed on `develop` (the H19 commit marks them `Category=KnownFailure`).

## Deploying it

- No database script, setting or new permission.
- A visitor who is not signed in and opens anything not marked public is sent to the login page. That includes URLs that match no page: an anonymous visitor now gets the login page there instead of a 404.
- The three test pages need `smtp.edit`, `gumpnowemail.edit` or `sms.edit`. SuperAdmin passes every permission check (`PermissionHandler`). Other users without the permission get Access Denied.
- After release, go through the public flows without signing in: login, forgot and reset password, email confirmation, and an entrance application up to the eSewa return. A redirect to login on any of them means a public endpoint lacks `[AllowAnonymous]` or is missing from the Identity list.

## Left open

- `sms.edit` and `gumpnowemail.edit` are in FacultyAdmin's default permissions (`Permissions.RolePermissions`), so a faculty admin can still send test SMS and test GumpNow email. Listed in `AUDIT-REMAINING-WORK.md` (under H7). `smtp.edit` is not among FacultyAdmin's defaults.
- The side menu (`Navigation/AppMenu.cs`) and the Email & SMS section page (`Views/Section/EmailAndSms.cshtml`) still show the test links to holders of `smtp.view`, `sms.view` and `gumpnowemail.view`. A role with view but not edit sees the link and gets Access Denied.
- On failure the test pages still show the raw exception text, which can include the SMTP host and port. Only permitted users see it now (audit L2).
- Files under `wwwroot` are served by `UseStaticFiles`, which runs before routing and authorization, so the fallback policy does not reach them. Uploaded documents stored there stay public until audit H21.
- Anti-forgery tokens are checked only on actions marked `[ValidateAntiForgeryToken]`; a global filter is audit M2.
