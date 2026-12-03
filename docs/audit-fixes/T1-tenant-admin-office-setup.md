# T1 · A new exam office's own admin can set it up: payments, curriculum and student categories

A Standard tenant (an exam office, such as an "Agriculture Exam Office" for the Agriculture Science faculty) could not be made ready for an exam by its own admin. Payment gateways, curriculum versions and student categories needed a super admin. Payment types and semester instances only appeared through a development seeder or in one particular order of setup steps. Now the office's admin (FacultyAdmin) can do these steps, and the system adds payment types and semester instances itself when they are needed.

T items come from the end-to-end test of a new Standard tenant on 3 December 2026. The test covered creating the tenant, the exam schedule, students applying, admit cards and marks.

## What was wrong

| Area | What happened in a new office |
| --- | --- |
| Payment gateways | Only a super admin could open the eSewa and Khalti configuration screens. Opened from a Central office, the screens listed every office's configuration. |
| Payment types | Only the development seeder adds payment types, at start-up, and production does not run it. A new office had none, so **every exam form failed with HTTP 500** on `FK_PaymentRequestLogs_PaymentType_PaymentTypeId`, a fee-exempt student's included. In other offices a fee waiver was filed under the office's first payment type, usually eSewa. |
| Gateways offered to students | The Pay page offered a gateway as soon as its payment type existed, configured or not. Choosing eSewa wrote a payment record, then failed with HTTP 500: "eSewa configuration is not set up for this tenant". |
| Curriculum versions | A faculty admin could not create one, and an exam schedule needs one. The screens also did not limit programs to the admin's faculty: they listed every program and accepted any program id. |
| Student categories | A faculty admin could not create one, and student registration needs one. |
| Colleges | **College Create never saved the college's faculty link.** `SyncCollegeFacultiesAsync` added it to the context and nothing saved it. A college created inside a Standard tenant therefore disappeared from that tenant, which sees colleges only through that link. |
| Semester instances | They were made only when an academic year was created, and only for faculties already linked to the office through a college. A year created before the office's first college link, or saved without dates, had none. Editing the year did not help, and a faculty admin cannot delete years. |

## What changed

- **Role grants** (`Permissions.cs`). FacultyAdmin gets:
  - `esewa.view/create/edit` and `khalti.view/create/edit`;
  - `curriculumversions.create/edit` (view it already had);
  - `studentcategories.view/create/edit`.

  Deletes stay with SuperAdmin. ConnectIPS is not granted: no payment flow uses its configuration.
- **Gateway configuration screens** (`ESewaConfigurationsController`, `KhaltiConfigurationsController`):
  - `PaymentGatewayAccess.CanManage` lets a super admin in anywhere and anyone else only in a Standard tenant; a Central office is refused.
  - For anyone but a super admin, every query is limited to the current tenant's rows.
  - An office has one configuration per gateway: Create opens the existing one, and a second POST is refused.
  - Saving a configuration adds the gateway's payment type when the office has none, active, and the success message tells the admin what students will see.
- **Payment types added when needed** (`PaymentTypeProvisioning`, `StudentDashboardService.ResolvePaymentTypeIdAsync`). A payment record now resolves its type in this order:
  1. An active type whose name the method contains wins, as before.
  2. A known method with no type gets one added for the office, **inactive**. For a waiver that is "Fee Waiver".
  3. An unrecognised method keeps the old fallback to the first active type.

  This applies to all three places that write payment records, including the record written when a gateway confirms a payment the callback could not link.
- **Gateways offered** (`StudentDashboardService.GetAvailableOnlineGatewaysAsync`, `StudentDashboardController`):
  - The Pay page and Apply Again list eSewa or Khalti only when it has an active payment type **and** a configuration.
  - `ESewaPayment`, `KhaltiPayment` and the Apply Again POST refuse a gateway that is not available **before** writing a payment record. The student sees: "Paying by eSewa is not set up for this exam office yet. Please choose another payment method, or contact the exam office."
- **Curriculum versions** (`CurriculumVersionService`, `CurriculumVersionsController`):
  - The list, details, edit and copy use `ApplyScope`, so a faculty admin sees their own faculty's versions.
  - The program list offers only the admin's programs.
  - Create, edit and copy check the program and the academic year on the server (`ValidateProgramAndYearAsync`).
- **College create** (`CollegeService`) saves the faculty link.
- **Semester instances** (`SemesterInstanceGenerator`) are added when missing:
  - when an academic year is created or edited;
  - when a college link brings a faculty into a tenant (college create or edit).

  It splits a year the same way creation always did, and never changes or removes an instance that exists.
- **Production script**: `Migrations/Prod_GrantTenantAdminSetupPermissions.sql`.

## Why this way

- **Grant the existing permissions.** The screens and permission names exist already. Adding to the role list, plus a hand-run script for production, is how earlier grants went (`Prod_AddPaymentReconciliationConfirmPermission.sql`).
- **Each office configures its own gateways.** The configurations already carry a tenant, and the payment services read the current tenant's. The screens were the only part that assumed a super admin.
- **Refused in a Central office.** There the tenant filter shows every office's rows, and the Central office's own merchant secret is not a faculty admin's to change. A faculty admin lands in a Central office only when their faculty has no active tenant, for example after the office is deactivated.
- **No delete for a tenant admin.** Callbacks and reconciliation verify payments in flight against the configuration. An office stops offering a gateway by switching off its payment type, which keeps the configuration.
- **Secrets stay out of view.** The forms use password inputs, so a stored secret is never sent back to the browser. The details page shows `********`. The audit log records secret fields as `***` (H6), which matters because tenant admins can read the audit log.
- **One configuration per office.** The services use one row, so a second one only made it unclear which applies.
- **A configured gateway brings its payment type.** Configuring eSewa is then all an office has to do. An existing type is never switched back on: an office that turned a gateway off keeps it off.
- **The waiver type is inactive.** The entrance-exam payment page (`EntranceController.InitiatePayment`) offers every active payment type in a drop-down and always goes to eSewa, so an active "Fee Waiver" would appear there as a choice. An inactive type still records payments.
- **Waivers no longer borrow the first type.** Filed under eSewa, a waiver looks like an eSewa payment of Rs 0 in payment history and reports.
- **A payment type alone does not offer a gateway.** Without a configuration, starting the payment fails after the payment record is written.
- **Semester instances are only ever added.** Enrollments and exam schedules may already point at an instance, so none is changed or removed.
- **Curriculum scope reuses `ApplyScope`.** It already had the rules for curriculum versions and programs, the same ones subject offerings use.
- **Student categories are shared by all offices.** The table has no tenant column. Faculty admins already create and edit the other shared lists (exam types, subject types), so the same grant applies here, without delete.

## How it was checked

**New tests, `TenantAdminSetupTests` (16):**

- The role grants include the setup permissions and exclude the deletes and ConnectIPS. College admins get no gateway permissions.
- `PaymentGatewayAccess.CanManage` for super and faculty admins, Standard and Central offices, and no tenant (5 cases).
- Adding a payment type:
  - adds it once and never switches one back on;
  - finds the office's own type by name ("ESEWA Wallet");
  - ignores other offices' types.
- Payment records:
  - a waiver in an office with no payment types is written under an inactive "Fee Waiver" type, reused by the next waiver;
  - a waiver is no longer filed under eSewa;
  - a gateway payment still uses the office's active type.
- Gateways offered need an active type and a configuration; switching the type off withdraws the gateway.
- Colleges and semester instances:
  - college create saves the link, so the office sees the college;
  - linking the first college adds the semesters of a year created before it;
  - adding is idempotent and leaves existing instances alone;
  - giving a year its dates later adds its semesters.

**Changed tests:**

- `CurriculumVersionServiceTests`: the existing tests run as a super admin, and three new ones check a faculty admin's program list, the save check and hidden versions.
- `StudentDashboardServiceTests`: the two waiver tests now expect the "Fee Waiver" type (the old behaviour was the bug), and a new test keeps the fallback for an unrecognised method.

The full suite has 645 tests. 642 pass, and the other 3 are the `KnownFailure` tests (H19), which fail the same way on the base commit 9b95359e (run in a separate worktree).

**Live check** on a throwaway LocalDB database, with the development seeders. `FUExamsDb` was not touched. The steps, in order:

1. A super admin created the "Agriculture Exam Office" (`AGRI`) and linked the Agriculture Science faculty and the admin to it. From then on, the office's admin did everything else.
2. An academic year created before any college had 0 semester instances. The admin then created a college; its link was saved, the college appeared in the office's list, and the year got 10 instances for each of the faculty's two programs.
3. A year saved without dates got its 20 instances when the dates were added by editing.
4. The admin created a student category and a curriculum version. The program list offered only B.Sc. Ag and M.Sc. Ag, and a posted CSIT program was refused with "The selected program is not within your access."
5. With no payment types or gateways configured, a fee-exempt student's exam form went through (before: HTTP 500). An inactive "Fee Waiver" type was added, and the record was filed under it.
6. A paying student's Pay page said "No payment gateways configured". Posting eSewa anyway returned the "not set up" message, and Khalti returned a JSON refusal whose message showed on the reload. No payment record was written.
7. The admin created the eSewa configuration. The message read "The payment type "eSewa" was added, so students can now pay by eSewa."
   - Create again opened the existing configuration, and a second POST was refused.
   - The admin's list showed only their own configuration, not OCE's or ENG's, and opening OCE's by id returned 404.
8. The student's Pay page then offered eSewa only. The eSewa hand-off was built for the server-computed Rs 1,500, though the form posted Rs 1.
9. No audit row contains the eSewa secret.
10. A faculty admin pushed into OCE (their office deactivated) was refused both gateway screens, including opening OCE's configuration by id.
11. The production script: after the 11 grants and one permission row were removed, the first run restored them all and the second changed nothing.

## Deploying it

- No schema change and no migration. No setting.
- **After the deploy, run `Migrations/Prod_GrantTenantAdminSetupPermissions.sql`.** Until it runs, tenant admins are refused the newly granted screens, and nothing else is affected. It is safe to run again, and its last result lists the 11 grants FacultyAdmin then holds.
- What changes for existing offices:
  - Each office's next fee waiver adds an inactive "Fee Waiver" payment type there, and waivers are filed under it from then on.
  - An office with an active eSewa or Khalti payment type but no configuration for it stops offering that gateway; starting it failed before anyway.
- To see which offices that affects, run this query on production first. It returns one row per office with its active payment types and gateway configurations:

```sql
SELECT t.OfficeCode, t.TenantType, t.IsActive,
       (SELECT COUNT(*) FROM PaymentType p WHERE p.TenantId = t.Id AND p.IsActive = 1) AS ActivePaymentTypes,
       (SELECT COUNT(*) FROM ESewaConfiguration e WHERE e.TenantId = t.Id) AS ESewaConfigurations,
       (SELECT COUNT(*) FROM KhaltiConfigurations k WHERE k.TenantId = t.Id) AS KhaltiConfigurations
FROM Tenants t
ORDER BY t.OfficeCode;
```

## Left open

- **Tenant creation still needs two super-admin edits.** Creating a tenant links neither a faculty nor its admin user to it. A super admin has to set the faculty's tenant and the admin's faculty, or the admin lands in the Central office. *Done in [T2](T2-tenant-with-faculty-in-one-step.md).*
- **A faculty admin whose faculty has no tenant reaches no office at all** after signing in: the seeded `facultyadmin@fwu.edu.np` goes back to the login page.
- **The student payment actions do not check that the exam form is already submitted**, so a second payment can be started for a registered form.
- **Controller signatures:** a tenant admin cannot upload the office's controller signature, and editing the tenant erases it.
- **Academic years:** a duplicate academic year code still gives HTTP 500.
- **Two first waivers at the same moment** in one office could add two "Fee Waiver" types; there is no unique index. Both are inactive and either one records correctly.
- **Changing a year's dates does not move existing semester instances**; only missing ones are added.
- **ConnectIPS configuration** is used by no payment flow. Its screen stays with the super admin.
