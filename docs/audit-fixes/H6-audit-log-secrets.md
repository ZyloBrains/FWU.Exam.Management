# H6 · Credentials no longer reach the audit log

The audit log copied every changed column, so anyone allowed to read it (FacultyAdmin by default) could see password hashes, security stamps, gateway keys, SMTP passwords and the text of SMS and email messages. New entries now record that such a field changed but not its value, message and token rows are no longer copied, the details page masks old entries, and a script masks what is already stored.

## What was wrong

- `AuditLogInterceptor.GetChanges` wrote the old and new value of every non-shadow property except `TenantId`, for every added, changed or deleted entity other than `AuditLog` and `Tenant`.
- That took in:
  - `AppUser.PasswordHash`, `SecurityStamp` and `ConcurrencyStamp`, whenever a user was created or they changed (a password change, for example);
  - gateway keys and passwords: the `ApiKey` of the SMS and GumpNow email settings, `SmtpConfiguration.Password`, the eSewa `SecretKey`, the Khalti `AuthorizationKey` and the two ConnectIPS passwords;
  - every `SmsLog` row in full, message text included (student credential SMS), and every `GumpNowEmailLog` row, whose `ContextJson` carries links such as password-reset links;
  - Identity's user tokens (`IdentityUserToken<string>`), where Identity keeps the authenticator key and recovery codes.
- `auditlog.view` is in FacultyAdmin's default permissions, and `Areas/Core/Views/AuditLog/Details.cshtml` printed every old and new value. It is the only page that shows the values; the list page shows a count of changes.
- The audit also points out that these secrets are stored unencrypted in their own tables and that `SmsLogs` keeps message bodies. This change touches neither (see Left open).

## What changed

**One definition of a secret.** New `FWU.Exam.Management.Domain/Validation/AuditRedaction.cs`:

- `IsSecretField(name)`: true for `PasswordHash`, `SecurityStamp`, `ConcurrencyStamp`, `ApiKey`, `SecretKey`, `AuthorizationKey` and `ProviderKey`, and for any name that contains `Password` or `Secret` (case ignored).
- `Redact(name, value)`: the mask `***` for a secret field that has a value; null stays null.
- `IsSkippedEntity(name)`: true for `IdentityUserToken<string>`, `SmsLog` and `GumpNowEmailLog`.

**New entries.** `AuditLogInterceptor` skips those entities entirely, and passes every recorded old and new value through `Recorded(field, value)`, which formats it and then applies `Redact`. The field stays in the change list, so the entry still shows that a password or key was set or changed, by whom and when, for example `{"field":"PasswordHash","old":"***","new":"***"}`. Bulk summary entries are built by the same code, so their samples are masked too.

**Old entries on screen.** `AuditLog/Details.cshtml` replaces the old and new value of any secret field with `***` before showing it, so old entries stop showing secrets as soon as the code is live. It does not hide the message text in old `SmsLog` and `GumpNowEmailLog` entries; the script does that.

**Old entries in the database.** New `Migrations/Prod_RedactSecretsInAuditLog.sql`:

1. Sets `ChangesJson` to NULL on entries for `SmsLog`, `GumpNowEmailLog` and `IdentityUserToken`. The entries themselves (who, when, which entity) stay.
2. Walks `AuditLogs` by `Id` in batches of 5,000. Where `ChangesJson` is a JSON array that mentions a secret-looking name, it rebuilds the array with `***` in place of each non-null old or new value of a secret field, using the same name rule as `AuditRedaction`, and leaves every other value and the order as they were.

It returns `MessageRowsCleared` and `RowsMasked`, and is safe to re-run.

## Why this way

- **Mask the value, keep the field.** From the `AuditRedaction` summary: credentials are "recorded as changed without being written down". Who changed a password or key, and when, stays in the log.
- **Skip whole entities for tokens and message logs.** Code comment: these entities hold "nothing but secrets or message bodies".
- **A list plus a name rule.** The list names known columns. The `Password` and `Secret` rule also catches `SmtpConfiguration.Password`, the ConnectIPS `PasswordForValidationApi` and `PasswordForCreditorPfx`, and later columns named the same way. The cost is that harmless columns are masked too, for example `PasswordResetLog.PasswordChangedDate`.
- **Mask on the page as well as in the database.** Code comment: rows written before this change "may still hold" secrets. The page hides them from the moment the code is live, before the script has run.
- **Mask, not purge.** The audit suggested purging the entries that hold secrets. The script keeps every entry and replaces only the secret values, so the record of who changed what is kept.
- **One rule for code and page.** The interceptor and the details page both call `AuditRedaction`; the script repeats its list by hand.

## How it was checked

Four new `[Fact]` tests in `AuditLogInterceptorTests` (the class now has 12):

- `SavingChanges_NewUser_RecordsThatCredentialsWereSetButNotTheirValues`: a new user's hash and stamp are absent, `PasswordHash` is recorded as `"old":null,"new":"***"`, and the email is still recorded.
- `SavingChanges_PasswordChange_IsRecordedWithoutEitherHash`: a password change shows `***` on both sides and neither hash.
- `SavingChanges_GatewaySettings_KeepTheKeysOutOfTheLog`: the SMS `ApiKey` and the SMTP `Password` are absent, while `ApiUrl` and `Host` are still recorded.
- `SavingChanges_SmsAndEmailLogs_AreNotCopiedIntoTheAuditLog`: no entries for `SmsLog` or `GumpNowEmailLog`, and neither the SMS text nor the reset code appears in any entry.

At this commit the full suite has 539 tests, and all pass except the three known `StudentDashboardServiceTests` failures, marked `Category=KnownFailure` (see H19).

The SQL script was tested on a throwaway database. No automated test covers the script, the details-page masking or the skipping of user tokens.

## Deploying it

1. Release the code.
2. Once it is live, in a quiet window, run `Migrations/Prod_RedactSecretsInAuditLog.sql` on the production database. Running it after the release means the old code cannot write new secrets behind it.
   - Step 1 is a single `UPDATE` over the SMS, email and token entries; step 2 rewrites in batches of 5,000. If it is interrupted, run it again.
   - It uses `OPENJSON` and `STRING_AGG`: SQL Server 2017 or later, or Azure SQL, at database compatibility level 130 or higher.
   - Its header advises a backup first only if the original values could ever be needed. Such a backup still holds the secrets.
3. Rotate the SMS and email gateway keys and the SMTP password. They were readable in the audit log.

Until step 2 has run, old `SmsLog` and `GumpNowEmailLog` entries still show message text on the details page.

What users see: secret fields show `***` on the audit details page, and saving an SMS or GumpNow email log row no longer adds a data-change entry.

## Left open

- Gateway keys and SMTP passwords are still stored unencrypted in their own configuration tables. The audit's advice to encrypt them at rest (Data Protection or Key Vault references) is not done.
- `SmsLogs` and `GumpNowEmailLogs` still keep message text, including credential SMS and reset links.
- The masking also covers the payment gateway secrets (eSewa, Khalti, ConnectIPS), but the rotation step names only the SMS and email keys and the SMTP password. Decide whether the payment secrets need rotating too.
- Old entries showed password hashes and security stamps to readers of the audit log. Masking hides them but does not change them. Decide whether affected users should change their passwords.
- `AuditRedaction` filters `ChangesJson` only. Entries written through `IAuditLogWriter` go to `DetailsJson` unfiltered, so callers must not pass secrets.
