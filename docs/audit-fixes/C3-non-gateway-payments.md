# C3 · Exam fees can be settled only through eSewa or Khalti

Any student could get a paid, registered exam form without paying: the fee form recorded whatever payment method it was sent as a completed payment. Now a fee above zero is settled only through the eSewa and Khalti gateway flows, which verify the payment with the gateway; any other method is refused, logged and written to the audit log.

## What was wrong

Two actions in `Web/Areas/Students/Controllers/StudentDashboardController.cs` marked a fee paid on the student's word.

**`ProcessPayment` (POST), the exam-fee form.** It computed the fee from the validated subject selection (the posted amount was already ignored) and sent a zero fee to the waiver path. For any other fee it:

- created a `PaymentRequestLog` with the posted `paymentMethod`;
- called `HandlePostPaymentRegistration`, which creates the exam registration;
- marked the log paid with `UpdatePaymentRequestLogAsync(…, true, …)`;
- wrote a `payment.processed` audit entry, "Payment of Rs … via … recorded (Invoice …)";
- sent the "form submitted" notification (`CompleteExamFormSubmissionAsync`) and showed `PaymentSuccess`.

It never looked at the method and never contacted a gateway. The audit names `paymentMethod=cash`; in fact any value counted, even "esewa".

The ordinary page led there. `PayExamFee` (GET) listed every active payment type. Its script sends a choice to `ESewaPayment` or `KhaltiPayment` only when the type's name, lowercased, is exactly "esewa" or "khalti", and posts every other choice (ConnectIPS, cash, bank voucher) to `ProcessPayment`. The development seeder (`ReferenceDataSeeder.SeedPaymentTypesAsync`) creates an active ConnectIPS type for every tenant. Picking such a type on the normal form was enough to get a completed payment and a registered form without any money changing hands.

**`ApplyAgain` (POST), the top-up.** When a rejected form is re-applied with a selection that costs more than was paid, eSewa and Khalti went to the gateways. Any other method was "confirmed immediately": a log was created and marked paid, `HandlePostPaymentRegistration` revived the rejected form, a `payment.processed` entry ("Additional payment of Rs … via … recorded") was written and the notification sent. The Apply Again page offers only eSewa and Khalti, so this branch needed a hand-made POST. The audit section names only `ProcessPayment`; the patch shows the same hole here.

## What changed

**Both POST paths refuse a payment that does not go through a gateway.**

- `ProcessPayment` keeps the zero-fee case: an amount of 0 still goes to `CompleteWaivedRegistrationAsync`, which fee-exempt students use (their page posts here with `paymentMethod=waiver`). Any other amount goes to the new `RejectNonGatewayPaymentAsync` and back to `PayExamFee`. No log, exam registration or notification is created, and the action no longer builds an invoice number.
- The `ApplyAgain` top-up keeps its eSewa and Khalti branches. Any other method goes to `RejectNonGatewayPaymentAsync` and back to `ApplyAgain`; the rejected form is not revived.

**`RejectNonGatewayPaymentAsync`** (new, private):

- removes control characters from the posted method and keeps at most 50 characters;
- logs a warning, "Rejected non-gateway payment attempt", with the method, amount, schedule id and registration id;
- writes an audit entry: activity `payment.verification_failed` (`ActivityTypes.PaymentVerificationFailed`), severity Warning, description "Rejected a payment request that did not go through a payment gateway", data `examScheduleId`, `paymentMethod`, `amount` and `registrationId`;
- shows "This payment method is not available online. Please pay through eSewa or Khalti." and redirects to the return action with the schedule id.

**Only gateways are offered.** New `IsOnlineGateway(name)` is true when the payment type's name contains "esewa" or "khalti", ignoring case. `PayExamFee` (GET) lists only active payment types that pass it, so ConnectIPS, cash and bank voucher types are no longer shown. `ApplyAgain` (GET) already filtered this way and now calls the same helper; its behaviour is unchanged.

The eSewa and Khalti actions and their callbacks are not touched. No new settings, permissions or database objects.

## Why this way

- **Only a gateway that verifies the money arrived can settle a fee** (`ESewaPayment` and `KhaltiPayment`; code comment). The zero-fee waiver involves no money, so it stays on `ProcessPayment`.
- **Refuse in the POST, filter in the GET.** The POST check enforces the rule: a hand-made request with any method still meets it. The GET filter offers only the gateways the POST flow can verify (code comment), so students are not shown choices that would now be refused.
- **One helper for both pages,** using the rule Apply Again already had.
- **Clean the method before logging it.** It is free text from the form, so it is kept short and on one line in the logs (code comment).
- **An audit entry as well as a log line,** with the activity type and severity the audit suggested, so refused attempts show up in the audit log.
- **No pending "pay offline" record.** The audit suggested that offline methods (bank voucher, ConnectIPS) create a pending log for the exam office to confirm. This change does not build that; it only removes the path that marked them paid.

## How it was checked

- No automated tests were added or changed, and no existing test covers `ProcessPayment` or the top-up.
- Apart from building, no other check was made.
- At this commit the full suite has 323 tests, and all pass except the three `StudentDashboardServiceTests` cases that already failed on `develop` (the H19 commit marks them `Category=KnownFailure`). The test project references the Web project, so that run compiles this change.

## Deploying it

- No database script, setting or permission change.
- **What students will notice.** The exam-fee page offers only eSewa and Khalti. ConnectIPS, cash and bank voucher no longer appear. If students have been told to pick one of those and pay at a counter or bank, that route is gone. Fee-exempt students are not affected.
- **Check the payment type names in production.** The page's script sends a choice to a gateway only when the name is exactly "eSewa" or "Khalti" (any case), as the development seeder names them. A name the new filter lets through but the script does not match, such as "eSewa Wallet", is posted to `ProcessPayment` and refused, so students cannot pay with it. With no matching active type, the page shows "No payment gateways configured".
- **Watch after release.** `payment.verification_failed` audit entries with the description above, and the matching warnings. A few can come from fee pages opened before the release; a steady stream points at a misnamed payment type or at tampering.

## Left open

- **Offline payment is not supported for exam fees.** The pending log for the exam office to confirm, suggested by the audit, is not built. ConnectIPS has a configuration screen but no verified payment flow in the student pages. Decide before launch whether offline payment is needed.
- **Fees already recorded through the removed paths stay paid.** They are the `payment.processed` audit entries whose description begins "Payment of Rs" or "Additional payment of Rs" (fee waivers read "Exam fee waived …"). The exam office may want to match them against real receipts.
- The page script matches gateway names exactly, while the server filter matches part of the name. Using one rule in both places would remove the mismatch described under Deploying it.
- `PayExamFee` still computes `hasConnectIPS` (now always false), `hasESewa` and `hasKhalti` for the view model; no view reads these flags.
