# H3 · Sessions end or refresh when an account changes

Disabling, deleting or demoting a user, or resetting their password, did not affect sessions that were already signed in, and the sign-in cookie lasts 14 days with sliding expiry. The cookie is now re-checked against the account every two minutes, and on the user's very next request after a change made on the user administration pages.

## What was wrong

- **The check was switched off.** In `EntryPoint.cs`, `ConfigureApplicationCookie` set `options.Events = new CookieAuthenticationEvents { OnRedirectToLogin = ..., OnRedirectToAccessDenied = ... }` to customise the two redirects. Identity had already created the events object with `OnValidatePrincipal = SecurityStampValidator.ValidatePrincipalAsync`; the new object dropped it. The security stamp in the cookie was never compared with the account, and the roles in the cookie were never rebuilt.
- **What that allowed:**
  - A disabled user kept working. `UserController.ToggleStatus` only flipped `IsActive` (and ignored the result of `UpdateAsync`). The login page refuses inactive accounts, but an existing cookie was never checked.
  - A password reset by an admin, by a tenant admin or through "forgot password" changed the stamp, but nothing compared it, so other sessions, an attacker's included, carried on.
  - A deleted user's cookie still signed the browser in.
  - A removed role stayed in the cookie. `PermissionHandler` passes every permission for a principal in the SuperAdmin role, and `[Authorize(Roles = ...)]` reads the cookie, so a demoted SuperAdmin kept full access.
- **Cached access did not expire.** `UserContextMiddleware` (roles, faculty, college) and `TenantAuthorizationMiddleware` (allowed tenants) cached per user with sliding expiry (2 and 5 minutes), so an active user's entries never expired. The user pages cleared neither, nor the user's permission cache; they cleared only the "roles in scope" list.
- **On the audit.** It marked the root cause as likely, not run. The tests confirm it: putting the old `options.Events = new ...` back makes 15 of the 25 tests in the two new session test classes fail. Its "the caches use sliding expiry" holds for the two middleware caches; `PermissionService` already used a fixed 10-minute lifetime and is unchanged, and what it lacked was a caller of `InvalidateCacheAsync`.

## What changed

**Cookie set-up moved; the check is back.** `EntryPoint` now calls `AddSignInSessionChecks` in the new `Web/Identity/SignInSessionSetup.cs`, after `AddDefaultIdentity` as its comment requires. The cookie settings are unchanged (path `/`, HttpOnly, Secure outside development, SameSite Lax, 14 days sliding). The two redirect handlers keep their behaviour (401 or 403 JSON for AJAX, redirects for pages) but are now set on Identity's own events object, so `OnValidatePrincipal` stays.

**Re-check interval.** `SecurityStampValidatorOptions.ValidationInterval` comes from the new setting `Security:SessionRecheckMinutes`: default 2, kept within 1 to 30.

**The check.** New `Web/Identity/ActiveUserSecurityStampValidator.cs` extends Identity's `SecurityStampValidator<AppUser>` and is registered as `ISecurityStampValidator`.

- Once a cookie is older than the interval, Identity's check runs. A stamp that no longer matches (password reset or changed, account deleted) ends the session. A match rebuilds the cookie's roles and claims from the database and reissues it.
- Added: an account with `IsActive == false` fails the check even when the stamp matches.
- Added: when a change was recorded for the user at or after the cookie was issued, the check runs on this request, whatever the cookie's age.
- Each ended session is logged at Information under the app's own category ("Ending the sign-in of user ..."); the base class logs under a Microsoft category that the app records only from Warning.

**Recording a change.** New `IUserAccessChangeTracker` (Application) and `UserAccessChangeTracker` (`Web/Identity`), registered scoped. `RecordChangeAsync(userId)` clears that user's permission cache (`IPermissionService.InvalidateCacheAsync`), user-context cache and tenant-authorisation cache on this server, then keeps a "changed at" time in the memory cache for the interval plus one minute. `ChangedSince(userId, issuedUtc)` compares the cookie's issue time with it. A cookie stores whole seconds, so one issued in the same second counts as older.

**Where changes are recorded.**

- `UserController`: `Edit` (email, name, college, faculty), `ToggleStatus`, `AssignRoles` (when roles changed), `ResetPassword`, `DeleteConfirmed` and `DeleteAjax`.
- `TenantsController.ResetPassword` (the tenant's admin user).
- Identity pages: `ResetPassword` (forgot-password flow) and `Manage/ChangePassword`, which records the change before it signs the current browser out, so the user's other browsers are signed out too.

**What each change does to a session.**

- Disable: `ToggleStatus` saves through `UpdateSecurityStampAsync`, so the account gets a new stamp and its old cookies stay invalid after it is enabled again. Enable saves with `UpdateAsync`. A failed save now shows an error instead of being ignored.
- Password reset or delete: the session ends on the next request.
- Role change or edit: the stamp is kept; the next request rebuilds the cookie's roles and the user stays signed in.

**Two-factor pages.** Turning two-factor on or off, and creating a first authenticator key, change the stamp. `Disable2fa` and `EnableAuthenticator` now call `RefreshSignInAsync`, so the user's own browser gets a cookie with the new stamp. The other Manage pages already did this.

**Caches.** `UserContextMiddleware` (2 minutes) and `TenantAuthorizationMiddleware` (5 minutes) now use a fixed lifetime instead of a sliding one. The tenant cache key moved to `CacheKeys.TenantAuthorization` (the same string as before).

**Also.** `DeleteAjax` (delete from the user list) now writes the `UserDeleted` audit entry, as `DeleteConfirmed` does. `PermissionHandler` is unchanged; the SuperAdmin role it trusts in the cookie is now kept current.

## Why this way

- **Keep Identity's check.** Only the two redirect handlers are set; the comment in `ConfigureCookie` warns that assigning a new events object switches the check off. The subclass adds only the inactive-account rule and the immediate check.
- **A two-minute interval.** The audit proposed the same value. The interval bounds every change the tracker does not see: other servers, a restart, and changes made in the database or by other code.
- **An in-memory tracker.** Class comment: it covers this server; other servers, and this one after a restart, catch up at the interval. Its note only has to outlive the interval, because after that every older cookie is checked anyway.
- **Roles refresh; they do not sign the user out.** The audit's sketch called `UpdateSecurityStampAsync` on role changes too, which would end the session. The patch changes the stamp only where the session must end (disable; password resets change it already) and otherwise rebuilds the roles, so a user who loses one role keeps working with the rest. The live check below shows a returned role working again without a new sign-in.
- **Disable changes the stamp, enable does not.** Otherwise enabling an account again would bring its old cookies back (code comment).
- **Fixed cache lifetimes.** Code comment: a sliding entry never expires while the user keeps working. The lengths stay 2 and 5 minutes.
- **The set-up in one method.** The test harness calls the same `AddSignInSessionChecks` as `EntryPoint`, so the tests run the real configuration and would fail if the events object were replaced again.

## How it was checked

The new `SignInSessionHarness` builds Identity and `AddSignInSessionChecks` on in-memory SQLite, with a test clock that drives both the stamp check and the memory cache, and runs the configured `ValidatePrincipal` event as the cookie handler would.

- `SignInSessionChecksTests`, 19 cases (14 `[Fact]` and one `[Theory]` with 5 rows). An unchanged account stays signed in and is renewed after the interval; a young cookie is not checked. A password reset ends the session at the next check, and on the next request when recorded. A disabled account is signed out at the next check even with no stamp change, and on the next request when recorded. A deleted account is signed out. A removed role leaves the cookie on the next request with the user still signed in, and at the next check when not recorded. A recorded change skips cookies issued after it but checks one from the same second. `RecordChangeAsync` clears the three caches, and its note is gone once the interval (plus its extra minute) has passed. The setting gives 2 when unset, 5 for "5", 1 for "0" and "-3", 30 for "600". The AJAX 401 and the redirect to login still work.
- `UserAdministrationSessionTests`, 6 `[Fact]` tests that drive `UserController`: disabling signs the user out on the next request and writes `UserStatusChanged`; after disable and enable the old cookie is still refused while a new one works; `AssignRoles` removing SuperAdmin takes it out of the session without signing out; `ResetPassword` signs out and writes `UserPasswordResetByAdmin`; `DeleteConfirmed` signs out; `DeleteAjax` signs out and writes `UserDeleted`.
- `TenantAuthorizationMiddlewareTests`, 1 new `[Fact]`: allowed tenants reload after 5 minutes even with a request every 4 minutes.
- `UserContextMiddlewareCacheTests`, 1 new `[Fact]`: roles reload after 2 minutes even with a request every 90 seconds.

That is 27 new cases. All 34 tests in these four classes passed. With the old `options.Events = new ...` put back, 15 of the 25 tests in the two session classes failed. At this commit, the last of the fixes, the full suite has 566 tests, and all pass except the three known `StudentDashboardServiceTests` failures, marked `Category=KnownFailure` (see H19).

Live check on a throwaway LocalDB database:

- disabling a college admin sent their next page request to the login page, and their next AJAX request got 401;
- a disabled account could not sign in;
- removing a role gave Access Denied on that role's page on the next request while the dashboard still worked, and giving the role back restored access without a new sign-in;
- an admin password reset ended the session on the next request;
- a cookie saved before a disable and re-enable was still refused.

## Deploying it

- No database script.
- Optional setting `Security:SessionRecheckMinutes` (as an environment variable, `Security__SessionRecheckMinutes`). It is not in `appsettings.json`, so 2 minutes applies.
- After the release every existing cookie is older than the interval, so each is checked on its first request. Sessions of accounts that were disabled or deleted, or whose password or two-factor settings changed after that session signed in, end there. The rest are reissued with the roles the database holds now.
- What users will notice: after an admin disables, deletes or resets the password of a user, that user's next page goes to the login page (AJAX calls get 401). Role and scope changes apply on the next request without a sign-out. Changing your own password signs out your other browsers.
- Watch: each signed-in user now costs a stamp check (a user lookup, plus roles and claims to rebuild the cookie) every two minutes, and the cookie is reissued each time. Watch database load, and the "Ending the sign-in of user" log lines for unexpected sign-outs.

## Left open

- Deleting a role (`RoleController`) and deactivating a student from the registration pages (`StudentRegistrationService` sets `IsActive` directly) do not call `RecordChangeAsync`. They reach signed-in users at the next two-minute check, not on the next request. After a role is deleted, the permission list `PermissionService` cached for each member is not cleared either and can last its full 10 minutes.
- With more than one server, the tracker and the caches are per server. A change made on one server reaches the others at the two-minute check, and there cached permission lists can last up to 10 minutes and tenant lists up to 5.
