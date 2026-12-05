/*
 * Student Exam Forms (Areas/Exams/Views/ExamRegistrations/StudentForms.cshtml).
 *
 * - Filters: Academic Year -> Level -> Exam cascade; choosing an exam loads its forms.
 * - "Forms waiting for approval" lists the exams with forms waiting; their counts drop as
 *   forms are approved or rejected here, and an exam with none left leaves the list.
 * - Review drawer: a row opens the form (_StudentFormReview) on the right. Previous and
 *   next move through the rows of this page (also with the Left and Right arrow keys);
 *   Esc closes the top-most dialog.
 * - Approve, Approve & next and Reject work without reloading the page: the row's status
 *   and the tab counts are updated in place.
 * - Edit Subjects opens _StudentFormSubjectsEdit as before.
 *
 * Needs jQuery, select2, tenantUrl() from _Layout and window.appToast from _ToastMessages.
 */
(function ($) {
    'use strict';

    var root = document.getElementById('studentForms');
    if (!root) return;

    var token = $(root).find('input[name="__RequestVerificationToken"]').first().val();
    var urls = {
        levels: tenantUrl('/Exams/ExamRegistrations/GetFilterLevels'),
        exams: tenantUrl('/Exams/ExamRegistrations/GetFilterExamSchedules'),
        review: tenantUrl('/Exams/ExamRegistrations/StudentFormReview'),
        approve: tenantUrl('/Exams/ExamRegistrations/Verify'),
        reject: tenantUrl('/Exams/ExamRegistrations/Reject'),
        subjects: tenantUrl('/Exams/ExamRegistrations/StudentFormEditableSubjects'),
        saveSubjects: tenantUrl('/Exams/ExamRegistrations/UpdateStudentFormSubjects')
    };

    // Same markup as _StatusBadge, for the statuses this page can set.
    var badges = {
        Pending: '<span class="px-2 py-0.5 text-xs font-medium bg-yellow-100 text-yellow-700 rounded-full">Pending</span>',
        CollegeVerified: '<span class="px-2 py-0.5 text-xs font-medium bg-green-100 text-green-700 rounded-full">Approved</span>',
        Rejected: '<span class="px-2 py-0.5 text-xs font-medium bg-gray-100 text-gray-700 rounded-full">Rejected</span>'
    };

    function esc(text) {
        return $('<div>').text(text == null ? '' : String(text)).html();
    }

    function toast(message, type) {
        if (window.appToast) window.appToast.show(message, type || 'success');
    }

    function messageFrom(xhr, fallback) {
        try {
            var res = JSON.parse(xhr.responseText);
            if (res && res.message) return res.message;
        } catch (_) { /* not JSON */ }
        return fallback;
    }

    // ------------------------------------------------------------------ filters

    var $filter = $('#sfFilter');
    var $ay = $('#academicYearId');
    var $level = $('#levelId');
    var $exam = $('#examScheduleId');

    function initSelect($sel, searchable) {
        $sel.select2({ width: '100%', minimumResultsForSearch: searchable ? 8 : -1 });
    }

    function fillSelect($sel, items, placeholder, searchable) {
        $sel.select2('destroy').empty().append('<option value="">' + esc(placeholder) + '</option>');
        (items || []).forEach(function (item) {
            $sel.append('<option value="' + esc(item.id) + '">' + esc(item.name) + '</option>');
        });
        $sel.val('');
        initSelect($sel, searchable);
    }

    initSelect($ay, false);
    initSelect($level, false);
    initSelect($exam, true);

    $ay.on('change', function () {
        fillSelect($level, [], '-- Select --', false);
        fillSelect($exam, [], '-- Select Exam --', true);
        if (!$ay.val()) return;
        $.get(urls.levels, { academicYearId: $ay.val() }, function (data) {
            fillSelect($level, data, '-- Select --', false);
        });
    });

    $level.on('change', function () {
        fillSelect($exam, [], '-- Select Exam --', true);
        if (!$ay.val() || !$level.val()) return;
        $.get(urls.exams, { academicYearId: $ay.val(), levelId: $level.val() }, function (data) {
            fillSelect($exam, data, '-- Select Exam --', true);
        });
    });

    // Choosing an exam is the moment the user wants its forms.
    $exam.on('change', function () {
        if ($exam.val()) $filter.trigger('submit');
    });

    $('#sfPageSize').on('change', function () {
        var url = $(this).find(':selected').data('url');
        if (url) window.location.href = url;
    });

    // ------------------------------------------------------------------ rows

    var $drawer = $('#sfDrawer');
    var $panel = $('#sfDrawerPanel');
    var $content = $('#sfDrawerContent');
    var currentId = null;
    var returnFocusTo = null;
    var loadSeq = 0;

    // The rows of this page, in order. The table holds them on every screen size
    // (it is only hidden on narrow screens, where the cards are shown).
    function rowIds() {
        return $('#sfTable tbody tr.sf-row').map(function () { return String($(this).data('id')); }).get();
    }

    function statusOf(id) {
        return $('#sfTable tr.sf-row[data-id="' + id + '"]').attr('data-status');
    }

    function markActive() {
        $('.sf-row, .sf-card').removeClass('sf-row-active');
        if (currentId) $('.sf-row[data-id="' + currentId + '"], .sf-card[data-id="' + currentId + '"]').addClass('sf-row-active');
    }

    $(root).on('click', '.sf-row, .sf-card', function () {
        openForm($(this).data('id'));
    });

    $(root).on('keydown', '.sf-row', function (e) {
        if (e.key === 'Enter' || e.key === ' ') {
            e.preventDefault();
            openForm($(this).data('id'));
        }
    });

    // ------------------------------------------------------------------ drawer

    function drawerOpen() {
        return !$drawer.hasClass('hidden');
    }

    function openForm(id) {
        if (!drawerOpen()) {
            returnFocusTo = document.activeElement;
            $drawer.removeClass('hidden').attr('aria-hidden', 'false');
            document.body.classList.add('sf-drawer-open');
        }
        currentId = String(id);
        markActive();

        $content.html('<div class="flex-1 flex items-center justify-center"><i class="fas fa-spinner fa-spin text-3xl text-emerald-500"></i><span class="sr-only">Loading</span></div>');
        var seq = ++loadSeq;
        $.get(urls.review, { id: id })
            .done(function (html) {
                if (seq !== loadSeq) return;
                $content.html(html);
                updatePosition();
                $panel.trigger('focus');
            })
            .fail(function () {
                if (seq !== loadSeq) return;
                $content.html(
                    '<div class="flex-1 flex flex-col items-center justify-center gap-3 p-6 text-center">' +
                    '<p class="text-sm text-red-600">Unable to load this exam form.</p>' +
                    '<button type="button" class="px-4 py-2 text-sm bg-white border border-gray-200 rounded-lg hover:bg-gray-50" data-sf-close>Close</button></div>');
            });
    }

    function closeDrawer() {
        loadSeq++;
        $drawer.addClass('hidden').attr('aria-hidden', 'true');
        document.body.classList.remove('sf-drawer-open');
        $content.empty();
        currentId = null;
        markActive();
        if (returnFocusTo && document.body.contains(returnFocusTo)) returnFocusTo.focus();
        returnFocusTo = null;
    }

    // The next (step 1) or previous (step -1) row; with pendingOnly, the next pending
    // row after the current one, else the first pending one before it.
    function neighbour(step, pendingOnly) {
        var ids = rowIds();
        var i = ids.indexOf(currentId);
        var j;
        if (!pendingOnly) {
            j = i + step;
            return j >= 0 && j < ids.length ? ids[j] : null;
        }
        for (j = i + 1; j < ids.length; j++) if (statusOf(ids[j]) === 'Pending') return ids[j];
        for (j = 0; j < i; j++) if (statusOf(ids[j]) === 'Pending') return ids[j];
        return null;
    }

    function updatePosition() {
        var ids = rowIds();
        var i = ids.indexOf(currentId);
        $content.find('.sf-position').text(i >= 0 ? (i + 1) + ' of ' + ids.length + ' on this page' : '');
        $content.find('.sf-prev').prop('disabled', i <= 0);
        $content.find('.sf-next').prop('disabled', i < 0 || i >= ids.length - 1);
    }

    $(root).on('click', '[data-sf-close]', closeDrawer);
    $(root).on('click', '.sf-prev', function () { var id = neighbour(-1); if (id) openForm(id); });
    $(root).on('click', '.sf-next', function () { var id = neighbour(1); if (id) openForm(id); });

    // ------------------------------------------------------------------ status on the list

    function bumpCount(status, delta) {
        var $count = $('[data-count-for="' + status + '"]');
        if ($count.length) $count.text(Math.max(0, (parseInt($count.text(), 10) || 0) + delta));
    }

    // A form left the Pending tab: lower its exam's count in "Forms waiting for approval"
    // (keyed "exam-year-level"); an exam with none left leaves the list.
    function lowerWaitingCount(key) {
        if (!key) return;
        var $count = $('[data-pending-count-for="' + key + '"]');
        if (!$count.length) return;
        var left = Math.max(0, (parseInt($count.text(), 10) || 0) - 1);
        $count.text(left);
        if (left === 0) $count.closest('.sf-waiting-exam').addClass('hidden');

        var $total = $('[data-pending-total]');
        var total = Math.max(0, (parseInt($total.text(), 10) || 0) - 1);
        $total.text(total);
        if (total === 0) $('#sfWaiting').addClass('hidden');
    }

    function setRowStatus(id, from, to) {
        $('[data-sf-status-for="' + id + '"]').html(badges[to] || esc(to));
        $('.sf-row[data-id="' + id + '"]').attr('data-status', to);
        if (from !== to) {
            bumpCount(from, -1);
            bumpCount(to, 1);
            if (from === 'Pending') lowerWaitingCount($('.sf-row[data-id="' + id + '"]').attr('data-pending-key'));
        }
        showPageDoneIfNeeded();
    }

    // On the Pending tab the list is paged on the server: once this page has no pending
    // forms left, page 1 holds the next ones (approved forms have left the tab).
    function showPageDoneIfNeeded() {
        var $done = $('#sfPageDone');
        if (!$done.length) return;
        var pendingHere = rowIds().some(function (id) { return statusOf(id) === 'Pending'; });
        var pendingLeft = parseInt($('[data-count-for="Pending"]').first().text(), 10) || 0;
        $done.toggleClass('hidden', pendingHere || pendingLeft === 0);
    }

    function currentForm() {
        var $form = $content.find('.sf-form');
        return {
            id: String($form.data('id')),
            status: $form.attr('data-status'),
            name: $form.data('name') || 'this student',
            regno: $form.data('regno') || ''
        };
    }

    // ------------------------------------------------------------------ approve

    $(root).on('click', '.sf-approve', function () {
        var form = currentForm();
        var goNext = $(this).data('next') === true;
        var $buttons = $content.find('.sf-approve, .sf-reject').prop('disabled', true);

        $.post(urls.approve, { id: form.id, __RequestVerificationToken: token })
            .done(function (res) {
                if (!res || !res.success) {
                    toast((res && res.message) || 'This exam form could not be approved.', 'error');
                    $buttons.prop('disabled', false);
                    return;
                }
                setRowStatus(form.id, 'Pending', 'CollegeVerified');
                toast('Approved: ' + form.name + '.', 'success');

                if (!goNext) {
                    openForm(form.id);
                    return;
                }
                var next = neighbour(1, true);
                if (next) {
                    openForm(next);
                } else {
                    openForm(form.id);
                    var left = parseInt($('[data-count-for="Pending"]').first().text(), 10) || 0;
                    toast(left > 0
                        ? 'No more pending forms on this page. ' + left + ' still pending in this list.'
                        : 'No pending forms are left in this list.', 'info');
                }
            })
            .fail(function (xhr) {
                toast(messageFrom(xhr, 'Unable to approve this exam form.'), 'error');
                $buttons.prop('disabled', false);
            });
    });

    // ------------------------------------------------------------------ reject

    var $reject = $('#sfRejectDialog');
    var $reason = $('#sfRejectReason');
    var $rejectError = $('#sfRejectError');
    var rejecting = null;

    function updateReasonCount() {
        $('#sfRejectCount').text($reason.val().length + '/150');
    }

    function openReject() {
        rejecting = currentForm();
        $('#sfRejectWho').text(rejecting.name + (rejecting.regno ? ' · ' + rejecting.regno : ''));
        $reason.val('');
        updateReasonCount();
        $rejectError.addClass('hidden').text('');
        $reject.removeClass('hidden').addClass('flex');
        $reason.trigger('focus');
    }

    function closeReject() {
        $reject.addClass('hidden').removeClass('flex');
        rejecting = null;
        if (drawerOpen()) $content.find('.sf-reject').trigger('focus');
    }

    $(root).on('click', '.sf-reject', openReject);
    $(root).on('click', '[data-sf-reject-close]', closeReject);
    $reason.on('input', updateReasonCount);

    $(root).on('click', '.sf-reason', function () {
        var text = String($(this).data('reason'));
        var current = $.trim($reason.val());
        $reason.val((current ? current + ' ' + text : text).slice(0, 150)).trigger('focus');
        updateReasonCount();
    });

    $('#sfRejectForm').on('submit', function (e) {
        e.preventDefault();
        if (!rejecting) return;
        var reason = $.trim($reason.val());
        if (!reason) {
            $rejectError.text('Please enter a reason for the rejection.').removeClass('hidden');
            $reason.trigger('focus');
            return;
        }
        var form = rejecting;
        var $btn = $(this).find('button[type="submit"]').prop('disabled', true);
        $rejectError.addClass('hidden').text('');

        $.post(urls.reject, { id: form.id, reason: reason, __RequestVerificationToken: token })
            .done(function (res) {
                if (res && res.success) {
                    closeReject();
                    setRowStatus(form.id, form.status, 'Rejected');
                    toast('Rejected: ' + form.name + '.', 'success');
                    openForm(form.id);
                } else {
                    $rejectError.text((res && res.message) || 'Unable to reject this exam form.').removeClass('hidden');
                }
            })
            .fail(function (xhr) {
                $rejectError.text(messageFrom(xhr, 'Unable to reject this exam form.')).removeClass('hidden');
            })
            .always(function () {
                $btn.prop('disabled', false);
            });
    });

    // ------------------------------------------------------------------ edit subjects

    var $subjects = $('#editSubjectsModal');

    function subjectsOpen() {
        return !$subjects.hasClass('hidden');
    }

    function closeSubjects() {
        $subjects.addClass('hidden').html('');
        if (drawerOpen()) $content.find('.edit-subjects-btn').trigger('focus');
    }

    $(root).on('click', '.edit-subjects-btn', function () {
        var id = $(this).data('id');
        $subjects.removeClass('hidden').html('<div class="fixed inset-0 z-50 flex items-center justify-center p-4"><div class="bg-white rounded-xl border border-amber-200 shadow-sm px-10 py-8"><i class="fas fa-spinner fa-spin text-3xl text-amber-400"></i></div></div>');
        $.get(urls.subjects, { id: id }, function (html) {
            $subjects.html(html);
            var $first = $subjects.find('.subject-checkbox').first();
            ($first.length ? $first : $subjects.find('button').first()).trigger('focus');
        }).fail(function () {
            $subjects.html('<div class="fixed inset-0 z-50 flex items-center justify-center p-4" data-close-subjects-modal><div class="bg-white rounded-xl border border-red-200 shadow-sm px-8 py-6 text-red-500 text-sm">Unable to load the subjects for this form.</div></div>');
        });
    });

    $(root).on('click', '[data-close-subjects-modal]', closeSubjects);

    $(root).on('click', '.subject-row', function (e) {
        if ($(e.target).is('input')) return;
        var $cb = $(this).find('.subject-checkbox');
        $cb.prop('checked', !$cb.prop('checked')).trigger('change');
    });

    // Keep the row checkbox and its theory/practical paper checkboxes in sync on
    // leg-aware (re-exam) edit forms.
    $(root).on('change', '.leg-checkbox', function () {
        var $row = $(this).closest('.subject-row');
        if (this.checked) {
            $row.find('.subject-checkbox').prop('checked', true);
        } else if ($row.find('.leg-checkbox:checked').length === 0) {
            $row.find('.subject-checkbox').prop('checked', false);
        }
    });

    $(root).on('change', '.subject-checkbox', function () {
        if (!this.checked) $(this).closest('.subject-row').find('.leg-checkbox').prop('checked', false);
    });

    $(root).on('submit', '.edit-subjects-form', function (e) {
        e.preventDefault();
        var $form = $(this);
        if (!confirm('Update the registered subjects for this exam form? Removed subjects will be deactivated and new subjects will be registered.')) return;

        var $error = $form.find('.edit-subjects-error').addClass('hidden').text('');
        var $saveBtn = $form.find('button[type="submit"]').prop('disabled', true);

        $.post(urls.saveSubjects, $form.serialize())
            .done(function (res) {
                if (res && res.success) {
                    var id = $form.find('input[name="id"]').val();
                    closeSubjects();
                    toast(res.message || 'Subjects updated successfully.', 'success');
                    if (drawerOpen() && String(id) === currentId) openForm(id);
                } else {
                    $error.text((res && res.message) || 'Unable to update subjects.').removeClass('hidden');
                }
            })
            .fail(function (xhr) {
                $error.text(messageFrom(xhr, 'Unable to update subjects.')).removeClass('hidden');
            })
            .always(function () {
                $saveBtn.prop('disabled', false);
            });
    });

    // ------------------------------------------------------------------ keyboard

    // The dialog on top: Edit Subjects, then Reject, then the drawer.
    function topLayer() {
        if (subjectsOpen()) return $subjects;
        if ($reject.length && !$reject.hasClass('hidden')) return $reject;
        if (drawerOpen()) return $panel;
        return null;
    }

    $(document).on('keydown', function (e) {
        var $layer = topLayer();
        if (!$layer) return;

        if (e.key === 'Escape') {
            e.preventDefault();
            if ($layer === $subjects) closeSubjects();
            else if ($layer === $reject) closeReject();
            else closeDrawer();
            return;
        }

        // Keep Tab inside the dialog on top.
        if (e.key === 'Tab') {
            var focusable = $layer.find('a[href], button:not([disabled]), textarea, select, input:not([type="hidden"]):not([disabled]), [tabindex]:not([tabindex="-1"])').filter(':visible');
            if (!focusable.length) return;
            var first = focusable[0];
            var last = focusable[focusable.length - 1];
            var inside = $layer[0].contains(document.activeElement);
            if (e.shiftKey && (!inside || document.activeElement === first || document.activeElement === $layer[0])) {
                e.preventDefault();
                last.focus();
            } else if (!e.shiftKey && (!inside || document.activeElement === last)) {
                e.preventDefault();
                first.focus();
            }
            return;
        }

        if ($layer !== $panel || $(e.target).is('input, textarea, select, [contenteditable="true"]')) return;
        if (e.key === 'ArrowLeft') {
            var prev = neighbour(-1);
            if (prev) { e.preventDefault(); openForm(prev); }
        } else if (e.key === 'ArrowRight') {
            var next = neighbour(1);
            if (next) { e.preventDefault(); openForm(next); }
        }
    });
})(jQuery);
