# H7 · SMS and email can only be sent to the GumpNow gateway

A FacultyAdmin could change the shared SMS and email gateway address, and so receive the gateway key and every message sent for every tenant. The app now posts messages only to `https://message.gumpnow.com`, and only a SuperAdmin can open the gateway settings.

## What was wrong

- `SmsConfiguration` and `GumpNowEmailConfiguration` are not tenant-scoped. `SmsService` and `GumpNowEmailService` use the first active row, so one row serves every tenant.
- Both services posted to the stored address unchecked (`new HttpRequestMessage(HttpMethod.Post, config.ApiUrl)`), with the gateway key in the `x-gumpnow-auth` header. The body is the message itself: credential SMS to students, and the emails sent through GumpNow, reset links included.
- `SmsConfigurationsController` and `GumpNowEmailConfigurationsController` were guarded by permissions only (`sms.view`, `sms.create`, `sms.edit` and the matching `gumpnowemail.*`). `Permissions.cs` gives all of them to FacultyAdmin by default. `Create` and `Edit` saved `ApiUrl` as posted; the entity only requires it and caps its length.
- So the admin of one faculty could point the address at a server they control and collect the key and every SMS and GumpNow email of all tenants, including SuperAdmins' password-reset links when GumpNow is the email channel (audit). The same field also made the server post to any address, internal ones included (`localhost`, `169.254.169.254`).
- The SMS configuration Edit page also renders the stored key in a plain text box, so anyone who could open that page could read the key directly.

## What changed

**One rule for the address.** New `FWU.Exam.Management.Domain/Validation/MessagingGatewayRules.cs`:

- `AllowedHosts` lists the provider's hosts; today only `message.gumpnow.com`.
- `TryGetAllowedUri(url, out uri)` accepts an address only if, after trimming, it is an absolute `https` URL on the default port (443), has no user-name or password part, and its host is in `AllowedHosts` (case ignored). `IsAllowedUrl` wraps it; `NotAllowedMessage` is the shared error text.

**Checked when the settings are saved.** `Create` and `Edit` in both configuration controllers add a model error on `ApiUrl` when the rule fails. The form shows "The API URL must be an https address at message.gumpnow.com." and nothing is saved.

**Checked again before every send.** `SmsService.SendSmsAsync` and `GumpNowEmailService.SendRequestAsync` (behind `SendEmailAsync` and `SendHtmlEmailAsync`) apply the rule to the stored address before building the request, and post to the parsed `Uri`. If the rule fails they throw `InvalidOperationException` ("Message not sent: the configured gateway address is not the provider's. ...") and make no request. The existing error handling records the `SmsLogs` or `GumpNowEmailLogs` row as `Failed` with that text and passes the exception on to the caller, as for any failed send.

**Settings for SuperAdmins only.**

- Both configuration controllers now carry `[Authorize(Roles = Role.SuperAdmin)]` next to their permission attributes. Anyone without the SuperAdmin role gets Access Denied, whatever permissions their roles hold.
- On the Email & SMS section page (`Views/Section/EmailAndSms.cshtml`) the "SMS Configuration" and "GumpNow Email Config" tiles show for SuperAdmins only. The two "Test GumpNow" tiles are unchanged.

## Why this way

- **Check at send time, not only at save time.** The address is read from the database, so a row saved before this change, or edited in SQL, must not reach the network either. The code comment: never post the key anywhere but the provider, "whatever has been saved there". The save-time check gives the SuperAdmin a clear message on the form.
- **A list in code, not a setting.** Nothing that can be edited in the app or the database can widen it. The cost is that a move to another provider host needs a code change and a release (code comment: "Add a host here if the provider moves").
- **Strict matching.** The audit's sketch checked scheme, port and host. The patch also trims spaces, refuses a user-info part (`https://user:pass@message.gumpnow.com/`) and allows a list of hosts. Exact host comparison refuses look-alikes such as `message.gumpnow.com.attacker.example`, `xmessage.gumpnow.com`, the parent `gumpnow.com` and the trailing-dot form `message.gumpnow.com.`. `https://message.gumpnow.com@attacker.example/` is refused because its host is `attacker.example`.
- **Post to the parsed `Uri`.** The request goes to exactly the value that passed the check, not to the raw string.
- **A role check, not only permissions.** Controller comment: the settings are shared by every tenant and hold the gateway key, so they belong to the system administrator "whatever permissions a tenant's roles have". Role permissions are stored in the database and can be edited in the app; the role check is in code.

## How it was checked

New `MessagingGatewayRulesTests`, 26 cases:

- `IsAllowedUrl_AcceptsTheProvider` (`[Theory]`, 5 rows): the SMS and email paths, an upper-case host, surrounding spaces, an explicit `:443`.
- `IsAllowedUrl_RejectsEverythingElse` (`[Theory]`, 18 rows): null, empty, no scheme, `http`, port 8443, another host (also with the provider's name in the path), look-alike hosts, user-info tricks, the parent domain, the trailing dot, `127.0.0.1`, `localhost`, `169.254.169.254`, `file:` and `ftp:`.
- `Sms_IsNeverPostedToAnAddressThatIsNotTheProviders` and `Email_IsNeverPostedToAnAddressThatIsNotTheProviders` (`[Fact]`): with a bad stored address the service throws, a recording HTTP handler sees no request at all, and the log row is `Failed`.
- `Sms_GoesToTheProviderWithItsKey` (`[Fact]`): with the right address, one request goes to `message.gumpnow.com` with the key in `x-gumpnow-auth`, and the log row is `Success`.

All 26 pass. At this commit the full suite has 535 tests, and all pass except the three known `StudentDashboardServiceTests` failures, marked `Category=KnownFailure` (see H19).

No automated test covers the SuperAdmin check on the controllers, the save-time validation or the tiles, and no live check of them is recorded.

## Deploying it

- No database script and no new setting.
- Before the release, check the stored addresses:

  ```sql
  SELECT Id, ApiUrl, IsActive FROM dbo.SmsConfigurations;
  SELECT Id, ApiUrl, IsActive FROM dbo.GumpNowEmailConfigurations;
  ```

  Every active row must be an `https://message.gumpnow.com/...` address with no port other than 443. If one is not, every SMS or GumpNow email fails after the release, logged as `Failed` with "Message not sent: the configured gateway address is not the provider's", until a SuperAdmin corrects it. The seeded SMS address, `https://message.gumpnow.com/api/v1/sms/send/`, passes.
- FacultyAdmins can no longer open SMS Configuration or GumpNow Email Config, and the two tiles disappear from their Email & SMS page. The side menu still lists both links for them (see Left open); following one gives Access Denied.
- Rotate the SMS and email gateway keys after the release (also listed under H6). Before this change a FacultyAdmin could read the SMS key on its Edit page, or send both keys to a server of their own.

## Left open

- Moving to another provider host needs a code change in `MessagingGatewayRules.AllowedHosts` and a release. The team should confirm that is acceptable.
- The send-test pages (`TestGumpNowSmsController`, `TestGumpNowEmailController`) still need only `sms.edit` and `gumpnowemail.edit`, which FacultyAdmin holds by default. They can no longer send the key elsewhere, but they still send any text to any number or address through the shared gateway.
- FacultyAdmin keeps its default `sms.*` and `gumpnowemail.*` grants in `Permissions.cs`, and no script removes them from existing roles. The side menu (`Navigation/AppMenu.cs`) filters by permission only, so it still shows "SMS Configuration" and "GumpNow Email Config" to FacultyAdmins.
- The gateway key is still stored in plain text in its table (see H6).
