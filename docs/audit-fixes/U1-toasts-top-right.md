# U1 · Every message appears as a toast in the top-right corner

Messages showed up in different places. After creating a tenant, the success message sat in the middle of the layout. Deletes and other actions on list pages reported their result in the browser's own alert box at the top centre, which blocks the page. The Pay Exam Fee page centred its own error box at the top. Now every message is the same toast in the top-right corner.

U items come from interface problems the user reported on 3 December 2026.

## What was wrong

- **The shared toast lost its position.** `_ToastMessages` placed its box with the Tailwind classes `fixed top-4 right-4 z-[100]`. The committed `wwwroot/css/tailwind.css` was last built on 7 November and has no `top-4`, `right-4` or `z-[100]`. So the box was `position: fixed` with no offsets and stayed where it falls in the page: under the header, next to the sidebar. On the Tenants page after creating a tenant, the browser placed it 108px from the top and 304px from the left. Production rebuilds this file on every deploy (`master_examsv2.yml`), so there the position depended on that build.
- **Action results used the browser's alert box.** There were 176 `alert()` calls in 55 views. Most were the same three lines on each list page's delete: the success message followed by a reload, the server's error, and a network error. The rest were form checks.
- **Pages had their own toasts.** Pay Exam Fee drew its error toast at the top centre, Student Forms had its own top-right toast in a different style, and the account pages (`_StatusMessage`) used the same missing classes.

## What changed

- **One toast system**, in `Views/Shared/_ToastMessages.cshtml`, which `_Layout` and `_PaymentLayout` already include:
  - It is positioned and coloured by its own CSS: top-right, 1rem from the edges, above the header and modals (`z-index: 1100`), and at most 24rem wide.
  - Scripts use `window.appToast`: `success`, `error`, `info`, `warning`, and `afterReload(message, type)` for a page that reloads or navigates straight away.
  - The messages a request leaves in TempData (`SuccessMessage`, `InfoMessage`, `ErrorMessage`) show through it as before.
- **All 176 `alert()` calls now use it:**
  - a success followed by a reload or a move to another page → `appToast.afterReload(message, 'success')`, shown on the next page;
  - an error from the server, or a request that failed → `appToast.error`;
  - a payment action that did not succeed (reconcile, mark failed, confirm) → `appToast.warning`, because the result is an outcome such as "still pending at the gateway", not a fault;
  - form checks → `appToast.error`, or `appToast.warning` for "already exists", "no students visible" and "marks above full marks".
- **The pages' own toasts** now call it: Pay Exam Fee (still one error at a time), Student Forms, and the account pages' `_StatusMessage`.
- **Not changed:**
  - "Are you sure?" prompts still use the browser's `confirm()`, because they wait for an answer.
  - The sign-in pages keep their Bootstrap toasts. They are standalone pages that load Bootstrap, and those toasts already sit top-right.

## Why this way

- **Its own CSS, not utility classes.** The toast must not depend on the committed stylesheet being rebuilt after every change to a view; that is how it ended up in the middle. A few plain rules travel with the partial wherever it is included.
- **A message survives a reload.** `afterReload` keeps the message in `sessionStorage`, and the next page shows it. A toast shown just before `location.reload()` would vanish with the page, and the alert box only "worked" because it blocked the reload.
- **Text stays text.** Messages are set with `textContent`, and TempData values are written with `Json.Serialize`, which escapes characters that could close the script.

## How it was checked

- **Build:** the web project compiles all Razor views; there are no errors, and no new warnings.
- **No browser alert boxes are left:** searching every view and script finds no `alert()` call.
- **In a real browser:** headless Edge, driven through its DevTools protocol, on a throwaway LocalDB database with the development seeders, at 1440×900:
  - **Creating a tenant** through the form: "Tenant 'Agriculture Exam Office' created successfully…" appears 16px from the top and 16px from the right. The old markup on the same page would sit at 108px from the top and 304px from the left.
  - **Deleting a payment type** from its list page: the "Payment type deleted successfully!" toast appears top-right on the reloaded page, where before an alert box appeared.
  - **Deleting a faculty that has programs:** the server's refusal appears as a red toast top-right.
  - **The changed pages:** 53 of them, opened as the super admin, have the toast system and raise no script error from this change. The three marks-entry dashboards raise an older error; see "Left open".
- **Not opened in the browser:** the details pages, Pay Exam Fee, Apply Again and the entrance application steps, because they need specific records or a student session. Their edits follow the same patterns as the pages that were opened, and were read in the diff.

## Deploying it

- Views only: no database change, no setting, no script.

## Left open

- **Marks entry for the super admin:** the marks-entry wizard calls `select2('disable')`, which Select2 4 does not have. For a super admin this throws during set-up, so the rest of the set-up (the other drop-downs and their change handlers) never runs (`_MarksEntryWizard.cshtml`, from commit 21a47522). Faculty and college admins do not reach that line.
- **The stale stylesheet:** the committed `tailwind.css` is older than the views, so other classes may be missing locally. `npm run tailwind:build` in the web project rebuilds it; the deploy already does.
- **"Are you sure?" prompts:** these are still the browser's `confirm()` box.
