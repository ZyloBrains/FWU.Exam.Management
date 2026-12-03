using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Encodings.Web;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Application.Helpers;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Payments;
using FWU.Exam.Management.Domain.Entities.Permissions;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data.Models;
using FWU.Exam.Management.Infrastructure.Services;
using FWU.Exam.Management.Web.Authorization;
using FWU.Exam.Management.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FWU.Exam.Management.Web.Areas.Students.Controllers;

[Area("Students")]
[Authorize(Roles = Role.Student + "," + Role.SuperAdmin + "," + Role.FacultyAdmin)]
public class StudentDashboardController(
    IStudentDashboardService dashboardService,
    IAdmitCardService admitCardService,
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    INotificationService notificationService,
    IESewaService esewaService,
    IKhaltiService khaltiService,
    IPaymentStateTokenService paymentStateTokenService,
    ILogger<StudentDashboardController> logger,
    FWU.Exam.Management.Web.Helpers.IFileUploadHelper fileUploadHelper,
    AppDbContext context,
    IAuditLogWriter auditLogWriter,
    IGradeCalculationService gradeCalculationService)
    : Controller
{
    // Canonical student-facing messages for a payment confirmed at the gateway
    // but awaiting auto-completion. Shared by every held-pending path so the
    // student experience is identical regardless of gateway or callback shape.
    private const string PaymentUnderVerificationMessage =
        "Your payment was received successfully. It is pending verification by the exam office before your admit card is issued. Please keep your payment receipt.";
    private const string PaymentUnlinkableMessage =
        "Your payment was received, but we could not link it to your exam form. Please contact the exam office with your payment receipt.";

    public IActionResult Profile()
    {
        return RedirectToAction("Index", "Profile");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateProfile(
        IFormFile? photo,
        IFormFile? signature,
        string? contactNumber,
        string? bloodGroup,
        string? nationality,
        string? religion,
        string? address,
        int? permanentAddressId)
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        if (await dashboardService.HasVerifiedExamFormAsync(user.Id))
        {
            TempData["ErrorMessage"] = "Your profile is locked because one of your exam forms has been verified by the exam office. To change your photo, signature or mandatory details, contact your college.";
            return RedirectToAction("Edit", "Profile", new { area = "" });
        }

        if (photo != null && photo.Length > 0)
        {
            try
            {
                var photoPath = await fileUploadHelper.UploadAsync(photo, "uploads/photos", Helpers.FileUploadHelper.MaxPhotoSizeBytes, Helpers.FileUploadHelper.ImageOnlyExtensions);
                if (photoPath != null)
                    user.ProfilePath = photoPath;
            }
            catch (InvalidOperationException ex)
            {
                TempData["ErrorMessage"] = ex.Message;
                return RedirectToAction("Edit", "Profile", new { area = "" });
            }
        }

        if (signature != null && signature.Length > 0)
        {
            try
            {
                var signaturePath = await fileUploadHelper.UploadAsync(signature, "uploads/signatures", Helpers.FileUploadHelper.MaxSignatureSizeBytes, Helpers.FileUploadHelper.ImageOnlyExtensions);
                if (signaturePath != null)
                    user.SignaturePath = signaturePath;
            }
            catch (InvalidOperationException ex)
            {
                TempData["ErrorMessage"] = ex.Message;
                return RedirectToAction("Edit", "Profile", new { area = "" });
            }
        }

        await userManager.UpdateAsync(user);

        // The student's own record, found the same way as everywhere else on the
        // dashboard. Matching on the account's email alone picked up some other
        // student's record whenever the account had no email.
        var ownRegistration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        var registration = ownRegistration == null
            ? null
            : await context.StudentRegistrations.FirstOrDefaultAsync(sr => sr.Id == ownRegistration.Id);
        if (registration != null)
        {
            registration.ContactNumber = contactNumber;
            registration.BloodGroup = bloodGroup;
            registration.Nationality = nationality;
            registration.Religion = religion;

            // Only the student's own permanent address, whatever id the form posts.
            if (permanentAddressId.HasValue && permanentAddressId == registration.PermanentAddressId)
            {
                var existingAddress = await context.Addresses.FindAsync(permanentAddressId.Value);
                if (existingAddress != null)
                {
                    existingAddress.FullAddress = address;
                }
            }

            await context.SaveChangesAsync();
        }

        TempData["SuccessMessage"] = "Profile updated successfully.";
        return RedirectToAction(nameof(Profile));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateEmail(string newEmail)
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        if (await dashboardService.HasVerifiedExamFormAsync(user.Id))
        {
            TempData["ErrorMessage"] = "Your profile is locked because one of your exam forms has been verified by the exam office. To change your photo, signature or mandatory details, contact your college.";
            return RedirectToAction("Edit", "Profile", new { area = "" });
        }

        if (string.IsNullOrWhiteSpace(newEmail))
        {
            TempData["ErrorMessage"] = "Please enter a valid email address.";
            return RedirectToAction(nameof(Profile));
        }

        if (!newEmail.Contains('@') || !new EmailAddressAttribute().IsValid(newEmail))
        {
            TempData["ErrorMessage"] = "Please enter a valid email address.";
            return RedirectToAction(nameof(Profile));
        }

        var currentEmail = await userManager.GetEmailAsync(user);
        if (string.Equals(currentEmail, newEmail, StringComparison.OrdinalIgnoreCase))
        {
            TempData["InfoMessage"] = "This is already your current email address.";
            return RedirectToAction(nameof(Profile));
        }

        var existingUser = await userManager.FindByEmailAsync(newEmail);
        if (existingUser != null && existingUser.Id != user.Id)
        {
            TempData["ErrorMessage"] = "This email address is already in use by another account.";
            return RedirectToAction(nameof(Profile));
        }

        var existingRegistration = await context.StudentRegistrations
            .FirstOrDefaultAsync(sr => sr.Email == newEmail && sr.Id != context.StudentRegistrations
                .Where(s => s.Email == user.Email).Select(s => s.Id).FirstOrDefault());
        if (existingRegistration != null)
        {
            TempData["ErrorMessage"] = "This email address is already in use by another student.";
            return RedirectToAction(nameof(Profile));
        }

        try
        {
            var userId = await userManager.GetUserIdAsync(user);
            var code = await userManager.GenerateChangeEmailTokenAsync(user, newEmail);
            code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));
            var callbackUrl = Url.Action(
                "ConfirmEmailChange",
                "StudentDashboard",
                new { area = "Students", userId = userId, email = newEmail, code = code },
                protocol: Request.Scheme);

            var context = new Dictionary<string, string>
            {
                ["UserName"] = user.FullName ?? newEmail,
                ["CallbackUrl"] = callbackUrl ?? string.Empty
            };

            await notificationService.SendAsync(newEmail, null, "change_email", context);

            TempData["SuccessMessage"] = "A verification link has been sent to your new email address. Please check your inbox and verify. You can continue using your current email to login until verification is complete.";
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to send verification email to {Email}", newEmail);
            TempData["ErrorMessage"] = "Failed to send verification email. Please try again later.";
        }

        return RedirectToAction(nameof(Profile));
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> ConfirmEmailChange(string userId, string email, string code)
    {
        if (userId == null || email == null || code == null)
        {
            return RedirectToAction(nameof(Profile));
        }

        var user = await userManager.FindByIdAsync(userId);
        if (user == null)
        {
            TempData["ErrorMessage"] = "User not found.";
            return RedirectToAction(nameof(Profile));
        }

        code = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
        var result = await userManager.ChangeEmailAsync(user, email, code);
        if (!result.Succeeded)
        {
            TempData["ErrorMessage"] = "Error confirming email. The link may have expired or is invalid.";
            return RedirectToAction(nameof(Profile));
        }

        // Non-student accounts keep UserName = Email; students keep UserName = RegistrationNumber
        // so changing email never clobbers the registration number login.
        var roles = await userManager.GetRolesAsync(user);
        if (!roles.Contains(Role.Student))
        {
            var setUserNameResult = await userManager.SetUserNameAsync(user, email);
            if (!setUserNameResult.Succeeded)
            {
                TempData["ErrorMessage"] = "Error updating username.";
                return RedirectToAction(nameof(Profile));
            }
        }

        var registration = await context.StudentRegistrations
            .FirstOrDefaultAsync(sr => sr.RegistrationNumber == user.UserName
                                   || (sr.Email != null && sr.Email == user.Email));
        if (registration != null)
        {
            registration.Email = email;
            await context.SaveChangesAsync();
        }

        await signInManager.RefreshSignInAsync(user);
        TempData["SuccessMessage"] = "Email verified successfully! You can now use this email to login.";
        return RedirectToAction(nameof(Profile));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendEmailVerification()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var email = await userManager.GetEmailAsync(user);
        if (string.IsNullOrEmpty(email))
        {
            TempData["ErrorMessage"] = "No email address found on your account.";
            return RedirectToAction(nameof(Profile));
        }

        if (await userManager.IsEmailConfirmedAsync(user))
        {
            TempData["InfoMessage"] = "Your email is already verified.";
            return RedirectToAction(nameof(Profile));
        }

        try
        {
            var userId = await userManager.GetUserIdAsync(user);
            var code = await userManager.GenerateEmailConfirmationTokenAsync(user);
            code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));
            var callbackUrl = Url.Action(
                "ConfirmEmail",
                "Account",
                new { area = "Identity", userId = userId, code = code },
                protocol: Request.Scheme);

            var context = new Dictionary<string, string>
            {
                ["UserName"] = user.FullName ?? email,
                ["CallbackUrl"] = callbackUrl ?? string.Empty
            };

            await notificationService.SendAsync(email, null, "confirm_email", context);

            TempData["SuccessMessage"] = "Verification email sent. Please check your inbox.";
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to resend verification email to {Email}", email);
            TempData["ErrorMessage"] = "Failed to send verification email. Please try again later.";
        }

        return RedirectToAction(nameof(Profile));
    }

    public async Task<IActionResult> ExamForms()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var missingFields = await GetMissingMandatoryProfileFieldsAsync(user);
        ViewBag.ShowMandatoryProfilePopup = missingFields.Count > 0;
        ViewBag.MissingMandatoryFields = missingFields;

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null)
        {
            return View(new ExamFormsListViewModel());
        }

        var schedules = await dashboardService.GetExamSchedulesForStudentAsync(registration, user.Id);
        schedules = schedules.Where(s => !IsScheduleDeadlinePassed(s)).ToList();

        var forms = new List<ExamFormViewModel>();

        foreach (var schedule in schedules)
        {
            var rejectedOnly = await dashboardService.IsRejectedOnlyForScheduleAsync(schedule.Id, user.Id);
            var hasPaid = !rejectedOnly && await dashboardService.HasExistingPaymentAsync(schedule.Id, registration.Id);
            var hasAdmitCard = hasPaid && await dashboardService.HasAdmitCardForScheduleAsync(schedule.Id, user.Id, registration.Id);
            var admitCardId = hasAdmitCard ? await dashboardService.GetAdmitCardIdForScheduleAsync(schedule.Id, user.Id, registration.Id) : null;
            var rejectionReason = rejectedOnly
                ? await dashboardService.GetLatestRejectionReasonAsync(schedule.Id, user.Id)
                : null;
            // Gateway confirmed the payment during the callback but the payment log
            // has not been confirmed yet (status 3 "pending verification", or a
            // NULL pending log the callback could not reconcile). Instead of showing
            // "Pay Now" again and risking a double charge, surface a verification
            // state so the student knows their payment is being checked.
            var isPaymentUnderVerification = !hasPaid
                && await dashboardService.HasPaymentUnderVerificationAsync(schedule.Id, registration.Id);

            forms.Add(new ExamFormViewModel
            {
                ExamScheduleId = schedule.Id,
                Semester = $"Semester {schedule.SemesterInstance?.Semester?.Number ?? 0}",
                ExamScheduleName = schedule.ExamScheduleName,
                HasPaid = hasPaid,
                HasAdmitCard = hasAdmitCard,
                AdmitCardId = admitCardId,
                IsRejected = rejectedOnly,
                IsPaymentUnderVerification = isPaymentUnderVerification,
                RejectionReason = rejectionReason,
                EndDateBs = schedule.EndDateBs,
                ExtendedDateBs = schedule.ExtendedDate.HasValue ? schedule.ExtendedDate.Value.ToString("yyyy-MM-dd") : null,
                AdmissionCardReleaseDate = schedule.AdmissionCardReleaseDate
            });
        }

        return View(new ExamFormsListViewModel { ExamForms = forms });
    }

    public async Task<IActionResult> AdmitCards()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null) return View(new List<AdmitCard>());

        var admitCards = await dashboardService.GetAdmitCardsForStudentAsync(user.Id, registration.Id);
        return View(admitCards);
    }

    [HttpGet]
    public async Task<IActionResult> Download(int? id)
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        if (id == null) return NotFound();

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null) return NotFound();

        var admitCard = await admitCardService.GetAdmitCardByIdForStudentAsync(id.Value, user.Id, registration.Id);
        if (admitCard == null) return NotFound();

        admitCard.IsDownloaded = true;
        admitCard.DownloadedDate = DateTime.UtcNow;
        await admitCardService.UpdateAdmitCardAsync(admitCard);

        return View("~/Areas/Exams/Views/AdmitCards/PrintAdmitCard.cshtml", admitCard);
    }

    public async Task<IActionResult> PaymentHistory()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null) return View(new List<PaymentRequestLog>());

        var payments = await dashboardService.GetPaymentHistoryForStudentAsync(registration.Id);
        return View(payments);
    }

    public async Task<IActionResult> MySubjects()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null) return NotFound("Student registration not found.");

        var admission = await dashboardService.GetStudentAdmissionByUserIdAsync(user.Id);
        int programId;

        if (admission != null)
        {
            programId = admission.ProgramsId;
        }
        else if (registration.ProgramId.HasValue)
        {
            programId = registration.ProgramId.Value;
        }
        else
        {
            return NotFound("No program assigned.");
        }

        var subjects = await dashboardService.GetSubjectOfferingsForStudentAsync(user.Id, programId);

        return View(subjects);
    }

    public async Task<IActionResult> PayExamFee(int examScheduleId)
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var missingFields = await GetMissingMandatoryProfileFieldsAsync(user);
        if (missingFields.Count > 0)
        {
            TempData["ErrorMessage"] = "Please complete your mandatory profile details before filling an exam form.";
            return RedirectToAction(nameof(ExamForms));
        }

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null) return NotFound("Student registration not found.");

        var schedule = await dashboardService.GetExamScheduleByIdAsync(examScheduleId);
        if (schedule == null) return NotFound("Exam schedule not found.");

        if (schedule.SemesterInstance == null)
        {
            TempData["ErrorMessage"] = "Exam schedule configuration is incomplete. Please contact support.";
            return RedirectToAction(nameof(ExamForms));
        }

        if (IsScheduleDeadlinePassed(schedule))
        {
            TempData["ErrorMessage"] = "The deadline for this exam form has passed.";
            return RedirectToAction(nameof(ExamForms));
        }

        var admission = await dashboardService.GetStudentAdmissionByUserIdAsync(user.Id);
        int programId;
        if (admission != null)
        {
            programId = admission.ProgramsId;
        }
        else if (registration.ProgramId.HasValue)
        {
            programId = registration.ProgramId.Value;
        }
        else
        {
            return Forbid();
        }

        if (schedule.ProgramId != programId)
            return Forbid();

        var hasExistingRegistration = await dashboardService.HasExistingExamRegistrationAsync(examScheduleId, user.Id);
        if (hasExistingRegistration)
        {
            TempData["ErrorMessage"] = "You have already submitted this exam form.";
            return RedirectToAction(nameof(ExamForms));
        }

        // Rejected forms keep the original confirmed payment; route students to the
        // free re-apply flow instead of charging them again.
        if (await IsRejectedWithConfirmedPaymentAsync(examScheduleId, user.Id, registration.Id))
        {
            TempData["ErrorMessage"] = "You have already paid for this exam form. Please use Apply Again to resubmit it.";
            return RedirectToAction(nameof(ApplyAgain), new { examScheduleId });
        }

        // Direct-URL guard: enforce the same visibility rules as the Exam Forms
        // listing (regular = own semester instance; re-exam = strictly below the
        // student's highest enrolled semester, plus failure/history eligibility).
        if (!await dashboardService.IsScheduleVisibleToStudentAsync(registration, user.Id, examScheduleId))
        {
            TempData["ErrorMessage"] = "You are not eligible for this exam form.";
            return RedirectToAction(nameof(ExamForms));
        }

        var subjects = await dashboardService.GetSubjectOfferingsForScheduleAsync(examScheduleId);
        var examFee = await dashboardService.GetExamFeeForScheduleAsync(examScheduleId);
        var practicalFee = await dashboardService.GetPracticalSubjectFeeForScheduleAsync(examScheduleId);
        // Only gateways the POST flow can verify (eSewa / Khalti) are offered. Any other
        // configured type (cash, bank voucher, ConnectIPS) has no gateway behind it and
        // used to be recorded as paid on the student's word alone.
        var paymentTypes = (await dashboardService.GetActivePaymentTypesAsync())
            .Where(pt => IsOnlineGateway(pt.PaymentTypeName))
            .ToList();

        var hasESewa = paymentTypes.Any(pt => pt.PaymentTypeName != null && pt.PaymentTypeName.Contains("esewa", StringComparison.OrdinalIgnoreCase));
        var hasKhalti = paymentTypes.Any(pt => pt.PaymentTypeName != null && pt.PaymentTypeName.Contains("khalti", StringComparison.OrdinalIgnoreCase));
        var hasConnectIPS = paymentTypes.Any(pt => pt.PaymentTypeName != null && pt.PaymentTypeName.Contains("connect", StringComparison.OrdinalIgnoreCase));

        if (paymentTypes.Count == 0)
        {
            hasESewa = await context.ESewaConfigurations.AnyAsync();
        }

        var isReExam = dashboardService.IsReExamType(schedule.ExamType?.Name);
        var isRegular = !isReExam;

        List<SubjectFeeDetail> subjectList;
        List<int> selectedSubjectIds;

        if (isRegular)
        {
            subjectList = subjects.Select(s =>
            {
                var isCompulsoryType = IsCompulsorySubjectTypeName(s.SubjectCatalog?.SubjectType?.Name, s.SubjectCatalog?.SubjectType?.Code);
                var isCompulsory = s.IsCompulsory || isCompulsoryType;
                var isElective = !isCompulsory && (s.SubjectCatalog?.SubjectTypeId ?? 0) > 0;
                return new SubjectFeeDetail
                {
                    SubjectOfferingId = s.Id,
                    SubjectName = s.SubjectCatalog?.SubjectName,
                    SubjectCode = s.SubjectCatalog?.SubjectCode,
                    HasTheory = s.HasTheory,
                    HasPractical = s.HasPractical,
                    PracticalFee = s.HasPractical ? practicalFee : 0,
                    IsSelected = isCompulsory,
                    IsFailed = false,
                    IsCompulsory = isCompulsory,
                    IsElective = isElective,
                    SubjectTypeId = s.SubjectCatalog?.SubjectTypeId ?? 0,
                    SubjectTypeName = s.SubjectCatalog?.SubjectType?.Name
                };
            }).ToList();
            selectedSubjectIds = subjectList.Where(s => s.IsCompulsory).Select(s => s.SubjectOfferingId).ToList();
        }
        else
        {
            // Re-exam forms: students with recorded failures select only failed
            // subjects/legs (pre-ticked). Students with no result history yet can
            // choose freely from THEIR batch curriculum, but no compulsory or
            // elective subjects/legs are auto-selected.
            var failedOptions = await dashboardService.GetFailedSubjectOptionsForStudentAsync(examScheduleId, user.Id);
            var knownFailures = failedOptions.Count > 0;
            var failedLegsById = failedOptions.ToDictionary(o => o.SubjectOfferingId, o => o.FailedLegs);

            var selectable = knownFailures
                ? failedOptions.Select(o => o.Offering)
                : await dashboardService.GetReExamSelectableOfferingsAsync(examScheduleId, user.Id);

            subjectList = selectable.Select(s =>
            {
                var failedLegs = failedLegsById.GetValueOrDefault(s.Id);
                var isCompulsoryType = IsCompulsorySubjectTypeName(s.SubjectCatalog?.SubjectType?.Name, s.SubjectCatalog?.SubjectType?.Code);
                var isCompulsory = s.IsCompulsory || isCompulsoryType;
                var isElective = !isCompulsory && (s.SubjectCatalog?.SubjectTypeId ?? 0) > 0;
                var selectedTheory = knownFailures && failedLegs.HasFlag(ReExamLegs.Theory);
                var selectedPractical = knownFailures && failedLegs.HasFlag(ReExamLegs.Practical);
                return new SubjectFeeDetail
                {
                    SubjectOfferingId = s.Id,
                    SubjectName = s.SubjectCatalog?.SubjectName,
                    SubjectCode = s.SubjectCatalog?.SubjectCode,
                    HasTheory = s.HasTheory,
                    HasPractical = s.HasPractical,
                    PracticalFee = s.HasPractical ? practicalFee : 0,
                    IsSelected = selectedTheory || selectedPractical,
                    IsFailed = failedLegs != ReExamLegs.None,
                    FailedTheory = failedLegs.HasFlag(ReExamLegs.Theory),
                    FailedPractical = failedLegs.HasFlag(ReExamLegs.Practical),
                    SelectedTheory = selectedTheory,
                    SelectedPractical = selectedPractical,
                    IsCompulsory = isCompulsory,
                    IsElective = isElective,
                    SubjectTypeId = s.SubjectCatalog?.SubjectTypeId ?? 0,
                    SubjectTypeName = s.SubjectCatalog?.SubjectType?.Name
                };
            }).ToList();
            selectedSubjectIds = subjectList.Where(s => s.IsSelected).Select(s => s.SubjectOfferingId).ToList();
        }

        var availableElectiveSubjects = subjectList.Count(s => s.IsElective);
        var minElectiveSubjects = Math.Max(0, schedule.MinElectiveSubjects);
        if (minElectiveSubjects > availableElectiveSubjects)
            minElectiveSubjects = availableElectiveSubjects;

        var vm = new ExamPaymentViewModel
        {
            ExamScheduleId = examScheduleId,
            ExamScheduleName = schedule.ExamScheduleName,
            ProgramName = schedule.Program?.ProgramName,
            SemesterName = schedule.SemesterInstance?.Semester?.Name,
            StudentName = user.FullName,
            RegistrationNumber = registration.RegistrationNumber,
            EndDateBs = schedule.EndDateBs,
            AcademicYearName = schedule.SemesterInstance?.AcademicYear?.AcademicYearName,
            ExamTypeName = schedule.ExamType?.Name,
            TotalExamFee = examFee,
            HasESewa = hasESewa,
            HasKhalti = hasKhalti,
            HasConnectIPS = hasConnectIPS,
            IsRegular = isRegular,
            Subjects = subjectList,
            SelectedSubjectIds = selectedSubjectIds,
            PaymentTypes = paymentTypes.Select(pt => new PaymentTypeDetail
            {
                Id = pt.Id,
                Name = pt.PaymentTypeName,
                LogoUrl = pt.LogoUrl
            }).ToList(),
            AvailableElectiveSubjects = availableElectiveSubjects,
            MinElectiveSubjects = minElectiveSubjects
        };

        if (!isRegular)
        {
            vm.TotalPracticalFee = subjectList
                .Where(s => vm.SelectedSubjectIds.Contains(s.SubjectOfferingId) && s.SelectedPractical)
                .Sum(s => s.PracticalFee);
        }
        else
        {
            vm.TotalPracticalFee = subjectList.Where(s => vm.SelectedSubjectIds.Contains(s.SubjectOfferingId)).Sum(s => s.PracticalFee);
        }

        if (schedule.ExtendedDate.HasValue && schedule.EndDate.HasValue)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var effectiveEnd = DateOnly.FromDateTime(schedule.ExtendedDate.Value);
            if (today > schedule.EndDate.Value && today <= effectiveEnd)
            {
                vm.ExtendedDateCharge = schedule.ExtendedDateCharge ?? 0;
            }
        }

        vm.GrandTotal = vm.TotalExamFee + vm.TotalPracticalFee + vm.ExtendedDateCharge;

        // University fee waiver for disabled students: show Rs 0 and skip the
        // payment screen entirely when the admission is fee-exempt.
        if (await dashboardService.IsStudentFeeExemptAsync(user.Id))
        {
            vm.IsFeeExempt = true;
            vm.TotalExamFee = 0;
            vm.TotalPracticalFee = 0;
            vm.ExtendedDateCharge = 0;
            vm.GrandTotal = 0;
            // Zero the per-subject practical rate too, so no practical fee is
            // shown anywhere (rows, subtotals, or client-side fee math).
            foreach (var subject in vm.Subjects)
                subject.PracticalFee = 0;
        }

        return View(vm);
    }

    private async Task<bool> IsRejectedWithConfirmedPaymentAsync(int examScheduleId, string userId, int studentRegistrationId)
    {
        if (!await dashboardService.IsRejectedOnlyForScheduleAsync(examScheduleId, userId))
            return false;

        return await dashboardService.HasExistingPaymentAsync(examScheduleId, studentRegistrationId);
    }

    [HttpGet]
    public async Task<IActionResult> ApplyAgain(int examScheduleId)
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var missingFields = await GetMissingMandatoryProfileFieldsAsync(user);
        if (missingFields.Count > 0)
        {
            TempData["ErrorMessage"] = "Please complete your mandatory profile details before filling an exam form.";
            return RedirectToAction(nameof(ExamForms));
        }

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null) return NotFound("Student registration not found.");

        var schedule = await dashboardService.GetExamScheduleByIdAsync(examScheduleId);
        if (schedule == null) return NotFound("Exam schedule not found.");

        if (schedule.SemesterInstance == null)
        {
            TempData["ErrorMessage"] = "Exam schedule configuration is incomplete. Please contact support.";
            return RedirectToAction(nameof(ExamForms));
        }

        if (IsScheduleDeadlinePassed(schedule))
        {
            TempData["ErrorMessage"] = "The deadline for this exam form has passed.";
            return RedirectToAction(nameof(ExamForms));
        }

        if (!await IsRejectedWithConfirmedPaymentAsync(examScheduleId, user.Id, registration.Id))
            return RedirectToAction(nameof(PayExamFee), new { examScheduleId });

        var admission = await dashboardService.GetStudentAdmissionByUserIdAsync(user.Id);
        int programId;
        if (admission != null)
        {
            programId = admission.ProgramsId;
        }
        else if (registration.ProgramId.HasValue)
        {
            programId = registration.ProgramId.Value;
        }
        else
        {
            return Forbid();
        }

        if (schedule.ProgramId != programId)
            return Forbid();

        var paidLog = await context.PaymentRequestLogs!.AsNoTracking()
            .Where(prl => prl.ExamScheduleId == examScheduleId
                       && prl.StudentRegistrationId == registration.Id
                       && prl.PaymentRequestLogStatus == 1)
            .OrderByDescending(pl => pl.Id)
            .FirstOrDefaultAsync();

        var preSelection = ReExamSubjectSelection.Parse(paidLog?.SelectedSubjectIds);
        if (preSelection.Count == 0)
        {
            // Legacy logs may predate leg-token storage; the rejected form's
            // registered rows are the ground truth of what was selected before.
            foreach (var row in await dashboardService.GetExamSubjectResultsForStudentAsync(user.Id, examScheduleId))
            {
                preSelection[row.SubjectOfferingId] =
                    (row.IsTheoryRegistered == true ? ReExamLegs.Theory : ReExamLegs.None)
                    | (row.IsPracticalRegistered == true ? ReExamLegs.Practical : ReExamLegs.None);
            }
        }

        var subjects = await dashboardService.GetSubjectOfferingsForScheduleAsync(examScheduleId);
        var practicalFee = await dashboardService.GetPracticalSubjectFeeForScheduleAsync(examScheduleId);

        // Reapply supports only gateways the POST flow can actually settle
        // (eSewa / Khalti); anything else configured stays hidden here.
        var supportedPaymentTypes = (await dashboardService.GetActivePaymentTypesAsync())
            .Where(pt => IsOnlineGateway(pt.PaymentTypeName))
            .Select(pt => new PaymentTypeDetail { Id = pt.Id, Name = pt.PaymentTypeName, LogoUrl = pt.LogoUrl })
            .ToList();
        var isReExamForm = dashboardService.IsReExamType(schedule.ExamType?.Name);
        Dictionary<int, ReExamLegs> failedLegsById = new();
        if (isReExamForm)
        {
            subjects = await dashboardService.GetReExamSelectableOfferingsAsync(examScheduleId, user.Id);
            failedLegsById = (await dashboardService.GetFailedSubjectOptionsForStudentAsync(examScheduleId, user.Id))
                .ToDictionary(o => o.SubjectOfferingId, o => o.FailedLegs);
        }
        else
        {
            var failedIds = await dashboardService.GetFailedSubjectOfferingIdsForSemesterAsync(
                user.Id, schedule.SemesterInstance.SemesterId, programId);
            foreach (var id in failedIds)
                failedLegsById[id] = ReExamLegs.Theory;
        }

        var subjectList = subjects.Select(s =>
        {
            var hasExplicitChoice = preSelection.TryGetValue(s.Id, out var preLegs) && preLegs != ReExamLegs.None;
            var failedLegs = failedLegsById.GetValueOrDefault(s.Id);
            var isSelected = preSelection.ContainsKey(s.Id);

            bool selTheory;
            bool selPractical;
            if (hasExplicitChoice)
            {
                selTheory = preLegs.HasFlag(ReExamLegs.Theory);
                selPractical = preLegs.HasFlag(ReExamLegs.Practical);
            }
            else if (preSelection.ContainsKey(s.Id))
            {
                // Legacy plain-id entry: both available papers were registered.
                selTheory = s.HasTheory;
                selPractical = s.HasPractical;
            }
            else
            {
                // Not previously selected: start clean — no compulsory defaulting.
                selTheory = false;
                selPractical = false;
            }

            return new SubjectFeeDetail
            {
                SubjectOfferingId = s.Id,
                SubjectName = s.SubjectCatalog?.SubjectName,
                SubjectCode = s.SubjectCatalog?.SubjectCode,
                HasTheory = s.HasTheory,
                HasPractical = s.HasPractical,
                PracticalFee = s.HasPractical ? practicalFee : 0,
                IsSelected = isSelected,
                IsFailed = failedLegs != ReExamLegs.None,
                FailedTheory = failedLegs.HasFlag(ReExamLegs.Theory),
                FailedPractical = failedLegs.HasFlag(ReExamLegs.Practical),
                SelectedTheory = selTheory,
                SelectedPractical = selPractical,
                IsCompulsory = s.IsCompulsory,
                SubjectTypeId = s.SubjectCatalog?.SubjectTypeId ?? 0,
                SubjectTypeName = s.SubjectCatalog?.SubjectType?.Name
            };
        }).ToList();

        var vm = new ReapplyExamViewModel
        {
            ExamScheduleId = examScheduleId,
            ExamScheduleName = schedule.ExamScheduleName,
            SemesterName = schedule.SemesterInstance?.Semester?.Name,
            ExamTypeName = schedule.ExamType?.Name,
            EndDateBs = schedule.EndDateBs,
            PaidAmount = paidLog?.Amount ?? 0,
            RejectionReason = await dashboardService.GetLatestRejectionReasonAsync(examScheduleId, user.Id),
            Subjects = subjectList,
            PreSelectedSubjectIds = new HashSet<int>(preSelection.Keys),
            ExamFee = await dashboardService.GetExamFeeForScheduleAsync(examScheduleId),
            PracticalFee = practicalFee,
            HasUnpaidTopUp = await dashboardService.HasOpenApplyAgainPaymentAsync(examScheduleId, registration.Id),
            IsPartialForm = isReExamForm,
            PaymentTypes = supportedPaymentTypes,
            IsFeeExempt = await dashboardService.IsStudentFeeExemptAsync(user.Id)
        };

        // Fee-exempt students re-apply with no charge: zero the preview rates
        // so the client-side delta math never suggests a payment is due.
        if (vm.IsFeeExempt)
        {
            vm.ExamFee = 0;
            vm.PracticalFee = 0;
            vm.PaidAmount = 0;
        }

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApplyAgain(int examScheduleId, string? selectedSubjectIds, string? paymentMethod)
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null) return NotFound("Student registration not found.");

        var schedule = await dashboardService.GetExamScheduleByIdAsync(examScheduleId);
        if (schedule == null) return NotFound("Exam schedule not found.");

        if (IsScheduleDeadlinePassed(schedule))
        {
            TempData["ErrorMessage"] = "The deadline for this exam form has passed.";
            return RedirectToAction(nameof(ExamForms));
        }

        if (!await IsRejectedWithConfirmedPaymentAsync(examScheduleId, user.Id, registration.Id))
        {
            TempData["ErrorMessage"] = "This exam form cannot be re-applied.";
            return RedirectToAction(nameof(ExamForms));
        }

        var paidLog = await context.PaymentRequestLogs!.AsNoTracking()
            .Where(prl => prl.ExamScheduleId == examScheduleId
                       && prl.StudentRegistrationId == registration.Id
                       && prl.PaymentRequestLogStatus == 1)
            .OrderByDescending(pl => pl.Id)
            .FirstOrDefaultAsync();

        // Regular-schedule reapply is a locked resubmission: ignore any
        // client-posted selection and restore exactly what the confirmed
        // payment covered. Partial (re-exam) schedules keep per-leg choice.
        if (!dashboardService.IsReExamType(schedule.ExamType?.Name))
        {
            if (paidLog == null || string.IsNullOrWhiteSpace(paidLog.SelectedSubjectIds))
            {
                // Legacy log without subject tokens: default to the schedule's
                // compulsory offerings with their available legs (mirrors the
                // GET view's pre-tick fallback).
                var lockedSelection = new Dictionary<int, ReExamLegs>();
                foreach (var offering in await dashboardService.GetSubjectOfferingsForScheduleAsync(examScheduleId))
                {
                    if (!offering.IsCompulsory) continue;
                    var legs = ReExamLegs.None;
                    if (offering.HasTheory) legs |= ReExamLegs.Theory;
                    if (offering.HasPractical) legs |= ReExamLegs.Practical;
                    lockedSelection[offering.Id] = legs;
                }
                selectedSubjectIds = ReExamSubjectSelection.Format(lockedSelection);
            }
            else
            {
                selectedSubjectIds = paidLog.SelectedSubjectIds;
            }
        }

        var selection = ReExamSubjectSelection.Parse(selectedSubjectIds);
        var subjectIds = selection.Keys.ToList();
        if (subjectIds.Count == 0)
        {
            TempData["ErrorMessage"] = "At least one subject must be selected.";
            return RedirectToAction(nameof(ApplyAgain), new { examScheduleId });
        }

        // Upgrade legacy plain-id tokens to explicit legs so validation, the
        // charge-delta math and every stored log carry unambiguous data.
        selection = await NormalizeLegacySelectionLegsAsync(examScheduleId, selection);

        var selectionValidation = await ValidateSubjectSelectionAsync(examScheduleId, selection, user.Id);
        if (!selectionValidation.Ok)
        {
            TempData["ErrorMessage"] = selectionValidation.Error;
            return RedirectToAction(nameof(ApplyAgain), new { examScheduleId });
        }

        // Charge-delta provision: the original payment stays with the college.
        // Selecting extra papers (e.g. a practical leg that was skipped the
        // first time) requires paying only the difference before the form can
        // be revived. Reductions are absorbed by the college (no refunds).
        var newTotal = await dashboardService.ComputeSelectionFeeAsync(examScheduleId, selection, user.Id);
        var previouslyPaid = paidLog?.Amount ?? 0;
        var delta = newTotal - previouslyPaid;

        if (delta > 0)
        {
            if (string.IsNullOrWhiteSpace(paymentMethod))
            {
                TempData["ErrorMessage"] =
                    $"Your updated selection adds Rs {delta:N0} to the Rs {previouslyPaid:N0} already paid. Please choose a payment method for the additional amount.";
                return RedirectToAction(nameof(ApplyAgain), new { examScheduleId });
            }

            var invoiceNumber = NewInvoiceNumber(registration.Id);
            var fullName = registration.FirstName.GetFullName(registration.MiddleName, registration.LastName);

            if (paymentMethod.Contains("esewa", StringComparison.OrdinalIgnoreCase))
            {
                var transactionUuid = esewaService.GenerateTransactionUuid();
                var esewaLogId = await dashboardService.CreatePaymentRequestLogWithSubjectsAsync(
                    examScheduleId, registration.Id, delta, "esewa", invoiceNumber, selection,
                    fullName, registration.Email, registration.ContactNumber, registration.DateOfBirthAD, transactionUuid);
                await dashboardService.SupersedeOpenApplyAgainPaymentsAsync(examScheduleId, registration.Id, esewaLogId);
                logger.LogInformation("Student {UserId} initiated an eSewa reapply top-up of Rs {Delta} for scheduleId={ScheduleId}",
                    user.Id, delta, examScheduleId);
                return await InitiateESewaGatewayAsync(delta, esewaLogId, transactionUuid, invoiceNumber, registration.Id, examScheduleId);
            }

            if (paymentMethod.Contains("khalti", StringComparison.OrdinalIgnoreCase))
            {
                var khaltiLogId = await dashboardService.CreatePaymentRequestLogWithSubjectsAsync(
                    examScheduleId, registration.Id, delta, "khalti", invoiceNumber, selection,
                    fullName, registration.Email, registration.ContactNumber, registration.DateOfBirthAD);
                await dashboardService.SupersedeOpenApplyAgainPaymentsAsync(examScheduleId, registration.Id, khaltiLogId);
                logger.LogInformation("Student {UserId} initiated a Khalti reapply top-up of Rs {Delta} for scheduleId={ScheduleId}",
                    user.Id, delta, examScheduleId);
                return await InitiateKhaltiTopUpAsync(khaltiLogId, examScheduleId, delta, invoiceNumber,
                    schedule.ExamScheduleName, fullName, registration.Email, registration.ContactNumber);
            }

            // Only a verified gateway payment can settle the difference. A method with
            // no gateway behind it used to be confirmed immediately on the student's
            // word, which revived the form without any money changing hands.
            return await RejectNonGatewayPaymentAsync(examScheduleId, registration.Id, paymentMethod, delta,
                nameof(ApplyAgain));
        }

        var (success, message) = await dashboardService.ReapplyExamRegistrationAsync(
            examScheduleId, user.Id, registration.Id, subjectIds, selection);

        if (!success)
        {
            logger.LogWarning("ApplyAgain failed for user={UserId}, scheduleId={ScheduleId}: {Message}", user.Id, examScheduleId, message);
            TempData["ErrorMessage"] = message;
            return RedirectToAction(nameof(ApplyAgain), new { examScheduleId });
        }

        logger.LogInformation("Student {UserId} re-applied rejected exam form for scheduleId={ScheduleId}", user.Id, examScheduleId);
        TempData["SuccessMessage"] = message;
        return RedirectToAction(nameof(ExamForms));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ProcessPayment(int examScheduleId, string paymentMethod, decimal amount, string? selectedSubjectIds)
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var missingFields = await GetMissingMandatoryProfileFieldsAsync(user);
        if (missingFields.Count > 0)
        {
            TempData["ErrorMessage"] = "Please complete your mandatory profile details before filling an exam form.";
            return RedirectToAction(nameof(ExamForms));
        }

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null) return NotFound("Student registration not found.");

        // A rejected form keeps its original confirmed payment; never allow a second
        // payment request for the same schedule.
        if (await IsRejectedWithConfirmedPaymentAsync(examScheduleId, user.Id, registration.Id))
        {
            TempData["ErrorMessage"] = "You have already paid for this exam form. Please use Apply Again to resubmit it.";
            return RedirectToAction(nameof(ApplyAgain), new { examScheduleId });
        }

        var selection = ReExamSubjectSelection.Parse(selectedSubjectIds);

        var selectionValidation = await ValidateSubjectSelectionAsync(examScheduleId, selection, user.Id);
        if (!selectionValidation.Ok)
        {
            TempData["ErrorMessage"] = selectionValidation.Error;
            return RedirectToAction(nameof(PayExamFee), new { examScheduleId });
        }

        // Security: the posted amount is never trusted. The charge always comes
        // from the schedule rates applied to the validated selection.
        amount = await dashboardService.ComputeSelectionFeeAsync(examScheduleId, selection, user.Id);

        // Fee-exempt (disabled) students pay nothing: complete the registration
        // directly with a recorded zero-fee waiver instead of a payment record.
        if (amount == 0)
        {
            var fullName = registration.FirstName.GetFullName(registration.MiddleName, registration.LastName);
            return await CompleteWaivedRegistrationAsync(examScheduleId, registration.Id, selection,
                fullName, registration.Email, registration.ContactNumber, registration.DateOfBirthAD);
        }

        // A non-zero fee can only be settled by a gateway that verifies the money
        // arrived (ESewaPayment / KhaltiPayment). This action used to record whatever
        // method the form posted as a completed payment and register the exam form.
        return await RejectNonGatewayPaymentAsync(examScheduleId, registration.Id, paymentMethod, amount,
            nameof(PayExamFee));
    }

    private static bool IsOnlineGateway(string? paymentTypeName) =>
        paymentTypeName != null &&
        (paymentTypeName.Contains("esewa", StringComparison.OrdinalIgnoreCase) ||
         paymentTypeName.Contains("khalti", StringComparison.OrdinalIgnoreCase));

    private async Task<IActionResult> RejectNonGatewayPaymentAsync(
        int examScheduleId, int studentRegistrationId, string? paymentMethod, decimal amount, string returnAction)
    {
        // The method is free text from the form: keep it short and on one line in the logs.
        paymentMethod = new string((paymentMethod ?? string.Empty)
            .Where(c => !char.IsControl(c)).Take(50).ToArray());

        logger.LogWarning(
            "Rejected non-gateway payment attempt: method={PaymentMethod}, amount={Amount}, scheduleId={ScheduleId}, registrationId={RegistrationId}",
            paymentMethod, amount, examScheduleId, studentRegistrationId);
        await auditLogWriter.LogAsync(ActivityTypes.PaymentVerificationFailed,
            "Rejected a payment request that did not go through a payment gateway",
            new { examScheduleId, paymentMethod, amount, registrationId = studentRegistrationId },
            AuditSeverity.Warning);

        TempData["ErrorMessage"] = "This payment method is not available online. Please pay through eSewa or Khalti.";
        return RedirectToAction(returnAction, new { examScheduleId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ESewaPayment(int examScheduleId, decimal amount, string? selectedSubjectIds)
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var missingFields = await GetMissingMandatoryProfileFieldsAsync(user);
        if (missingFields.Count > 0)
        {
            TempData["ErrorMessage"] = "Please complete your mandatory profile details before filling an exam form.";
            return RedirectToAction(nameof(ExamForms));
        }

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null) return NotFound("Student registration not found.");

        var invoiceNumber = NewInvoiceNumber(registration.Id);
        var selection = ReExamSubjectSelection.Parse(selectedSubjectIds);

        var selectionValidation = await ValidateSubjectSelectionAsync(examScheduleId, selection, user.Id);
        if (!selectionValidation.Ok)
        {
            TempData["ErrorMessage"] = selectionValidation.Error;
            return RedirectToAction(nameof(PayExamFee), new { examScheduleId });
        }

        // Security: the posted amount is never trusted (see ProcessPayment).
        amount = await dashboardService.ComputeSelectionFeeAsync(examScheduleId, selection, user.Id);

        var fullName = registration.FirstName.GetFullName(registration.MiddleName, registration.LastName);

        // Fee-exempt (disabled) students pay nothing: complete the registration
        // directly and skip the gateway so no Rs 0 payment is initiated.
        if (amount == 0)
        {
            return await CompleteWaivedRegistrationAsync(examScheduleId, registration.Id, selection,
                fullName, registration.Email, registration.ContactNumber, registration.DateOfBirthAD);
        }

        var transactionUuid = esewaService.GenerateTransactionUuid();

        int logId;
        if (selection.Count == 0)
        {
            logId = await dashboardService.CreatePaymentRequestLogAsync(
                examScheduleId, registration.Id, amount, "esewa", invoiceNumber,
                fullName, registration.Email, registration.ContactNumber, registration.DateOfBirthAD, transactionUuid);
        }
        else
        {
            logId = await dashboardService.CreatePaymentRequestLogWithSubjectsAsync(
                examScheduleId, registration.Id, amount, "esewa", invoiceNumber, selection,
                fullName, registration.Email, registration.ContactNumber, registration.DateOfBirthAD, transactionUuid);
        }

        return await InitiateESewaGatewayAsync(amount, logId, transactionUuid, invoiceNumber, registration.Id, examScheduleId);
    }

    // Fee-exempt (disabled) students pay nothing. Completes the registration
    // directly with a recorded zero-fee waiver instead of routing through a
    // payment gateway, so no Rs 0 payment is ever initiated. The subject
    // selection is persisted on the log so the post-payment flow can revive /
    // create the ExamRegistration with the exact papers the student chose.
    private async Task<IActionResult> CompleteWaivedRegistrationAsync(
        int examScheduleId, int studentRegistrationId, Dictionary<int, ReExamLegs> selection,
        string fullName, string? email, string? mobileNumber, string? dateOfBirthAd)
    {
        var invoiceNumber = NewInvoiceNumber(studentRegistrationId);
        var logId = await dashboardService.CreatePaymentRequestLogWithSubjectsAsync(
            examScheduleId, studentRegistrationId, 0m, "waiver", invoiceNumber, selection,
            fullName, email, mobileNumber, dateOfBirthAd);

        var outcome = await dashboardService.CompletePaymentOnceAsync(logId, invoiceNumber,
            "{\"method\":\"waiver\",\"amount\":0}", "Exam fee waived (fee-exempt student).",
            () => HandlePostPaymentRegistration(logId));
        if (outcome == PaymentCompletionOutcome.Completed)
        {
            await auditLogWriter.LogAsync(ActivityTypes.PaymentProcessed,
                $"Exam fee waived for disabled student (Invoice {invoiceNumber})",
                new { invoiceNumber, amount = 0m, method = "waiver", examScheduleId, registrationId = studentRegistrationId },
                entityName: "PaymentRequestLog", entityId: logId.ToString());
            await CompleteExamFormSubmissionAsync(logId, invoiceNumber);
        }
        return RedirectToAction(nameof(PaymentSuccess));
    }

    private async Task<IActionResult> InitiateESewaGatewayAsync(
        decimal amount, int logId, string transactionUuid, string invoiceNumber, int studentRegistrationId, int examScheduleId)
    {
        var defaultCallbackUrl = Url.Action(nameof(ESewaCallback), "StudentDashboard", new { area = "Students", uuid = transactionUuid }, Request.Scheme)!;
        var successUrl = defaultCallbackUrl;
        var failureUrl = defaultCallbackUrl;

        logger.LogInformation("ESewaPayment: amount={Amount}, transactionUuid={Uuid}, successUrl={SuccessUrl}, failureUrl={FailureUrl}",
            amount, transactionUuid, successUrl, failureUrl);

        var formData = await esewaService.GeneratePaymentFormDataAsync(amount, transactionUuid, successUrl!, failureUrl!);

        HttpContext.Session.SetInt32("ESewaLogId", logId);
        await auditLogWriter.LogAsync(ActivityTypes.PaymentInitiated,
            $"eSewa payment initiated for Rs {amount:N0} (Invoice {invoiceNumber})",
            new { gateway = "esewa", invoiceNumber, amount, examScheduleId, registrationId = studentRegistrationId },
            entityName: "PaymentRequestLog", entityId: logId.ToString());
        ViewBag.LogId = logId;
        ViewBag.TransactionUuid = transactionUuid;

        return View("ESewaPayment", formData);
    }

    // Shared by the ApplyAgain additional-payment (top-up) flow. A normal form
    // POST, so the outcome is a server-side redirect to Khalti; the pidx is
    // persisted (ProviderReferenceId + Initiated) before the redirect happens,
    // so a bounced user or stuck payment can always be recovered via lookup.
    private async Task<IActionResult> InitiateKhaltiTopUpAsync(
        int logId, int examScheduleId, decimal amount, string invoiceNumber, string? examScheduleName,
        string? customerFullName = null, string? customerEmail = null, string? customerPhone = null)
    {
        var scheme = Request.Scheme;
        var host = Request.Host.Value;
        var baseUrl = $"{scheme}://{host}";

        var returnUrl = Url.Action(nameof(KhaltiCallback), "StudentDashboard", new { area = "Students" }, scheme)!;
        var stateToken = paymentStateTokenService.Generate(logId, TimeSpan.FromMinutes(30));
        if (!string.IsNullOrEmpty(stateToken))
            returnUrl = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(returnUrl, "state", stateToken);

        try
        {
            logger.LogInformation("Initiating Khalti top-up: amount={Amount}, invoice={Invoice}, logId={LogId}",
                amount, invoiceNumber, logId);

            var initiated = await dashboardService.InitiateKhaltiPaymentAsync(
                logId, returnUrl, baseUrl,
                customerFullName, customerEmail, customerPhone);

            if (initiated == null || string.IsNullOrEmpty(initiated.Value.Pidx))
            {
                TempData["ErrorMessage"] = "Khalti did not return a payment URL. Please try again.";
                return RedirectToAction(nameof(ApplyAgain), new { examScheduleId });
            }

            await auditLogWriter.LogAsync(ActivityTypes.PaymentInitiated,
                $"Khalti payment initiated for Rs {amount:N0} (Invoice {invoiceNumber})",
                new { gateway = "khalti", invoiceNumber, amount, examScheduleId, pidx = initiated.Value.Pidx },
                entityName: "PaymentRequestLog", entityId: logId.ToString());
            logger.LogInformation("Khalti top-up redirecting to: {PaymentUrl}", initiated.Value.PaymentUrl);

            return Redirect(initiated.Value.PaymentUrl);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Khalti top-up initiation failed for logId={LogId}", logId);
            TempData["ErrorMessage"] = $"Khalti payment failed: {ex.Message}";
            return RedirectToAction(nameof(ApplyAgain), new { examScheduleId });
        }
    }

    public async Task<IActionResult> ESewaCallback(string? uuid, string? data)
    {
        var sessionLogId = HttpContext.Session.GetInt32("ESewaLogId");
        HttpContext.Session.Remove("ESewaLogId");

        // Every log this callback touches must belong to the signed-in student. The
        // uuid in the query string and the session value are only hints for finding it.
        var ownRegistrationId = await GetOwnStudentRegistrationIdAsync();

        // UUID-based lookup survives session loss (eSewa redirect may clear session)
        // and names the payment eSewa is actually returning for, so it goes first.
        int? resolvedLogId = null;
        if (!string.IsNullOrEmpty(uuid))
        {
            var logByUuid = await dashboardService.GetPaymentLogByProviderReferenceAsync(uuid);
            if (IsOwnPaymentLog(logByUuid, ownRegistrationId)) resolvedLogId = logByUuid!.Id;
        }
        if (!resolvedLogId.HasValue && sessionLogId.HasValue)
        {
            var logBySession = await dashboardService.GetPaymentLogByIdAsync(sessionLogId.Value);
            if (IsOwnPaymentLog(logBySession, ownRegistrationId)) resolvedLogId = sessionLogId;
        }
        // Last resort: look up the most recent pending log for the logged-in student.
        if (!resolvedLogId.HasValue && ownRegistrationId.HasValue)
        {
            var pendingLog = await dashboardService.FindPendingPaymentLogByStudentAsync(ownRegistrationId.Value);
            if (pendingLog != null)
            {
                resolvedLogId = pendingLog.Id;
                logger.LogInformation("ESewaCallback: Fallback lookup found logId={LogId} for studentRegId={StudentRegId}", resolvedLogId, ownRegistrationId);
            }
        }

        logger.LogInformation("ESewaCallback hit: sessionLogId={SessionLogId}, uuid={Uuid}, resolvedLogId={ResolvedLogId}, dataPresent={DataPresent}, queryString={QueryString}",
            sessionLogId, uuid, resolvedLogId, !string.IsNullOrEmpty(data), Request.QueryString);

        // Idempotency guard: a payment already completed locally is never processed
        // again (eSewa redirecting twice, a refresh, or a replayed callback URL).
        if (resolvedLogId.HasValue)
        {
            var alreadyCompleted = await RedirectIfPaymentAlreadyCompletedAsync(resolvedLogId.Value, uuid);
            if (alreadyCompleted != null) return alreadyCompleted;
        }

        if (string.IsNullOrEmpty(data))
        {
            if (resolvedLogId.HasValue)
            {
                var log = await dashboardService.GetPaymentLogByIdAsync(resolvedLogId.Value);
                if (log != null) TempData["ExamScheduleId"] = log.ExamScheduleId;

                var txUuid = log?.TransactionId;
                if (log != null && !string.IsNullOrEmpty(txUuid))
                {
                    try
                    {
                        var status = await esewaService.VerifyTransactionAsync(txUuid, log.Amount);
                        // eSewa sandbox returns "ref_id" instead of "transaction_code";
                        // treat either (or the uuid) as the transaction reference so a
                        // COMPLETE payment confirms instead of parking under verification.
                        var eSewaRef = !string.IsNullOrWhiteSpace(status?.TransactionCode)
                            ? status.TransactionCode
                            : !string.IsNullOrWhiteSpace(status?.RefId)
                                ? status.RefId
                                : txUuid;
                        if (status != null
                            && string.Equals(status.Status, "COMPLETE", StringComparison.OrdinalIgnoreCase))
                        {
                            logger.LogWarning("ESewaCallback: no callback data but status API reports COMPLETE for logId={LogId}, uuid={Uuid}. Treating as paid.",
                                resolvedLogId.Value, txUuid);

                            var statusLogId = resolvedLogId.Value;
                            var statusOutcome = await dashboardService.CompletePaymentOnceAsync(statusLogId, eSewaRef,
                                System.Text.Json.JsonSerializer.Serialize(status),
                                "Payment verified via eSewa status check (callback carried no data).",
                                () => HandlePostPaymentRegistration(statusLogId));

                            if (statusOutcome == PaymentCompletionOutcome.DuplicateGatewayTransaction)
                                return await HoldDuplicateGatewayTransactionAsync("esewa", statusLogId, eSewaRef, System.Text.Json.JsonSerializer.Serialize(status));

                            if (statusOutcome == PaymentCompletionOutcome.Completed)
                            {
                                await auditLogWriter.LogAsync(ActivityTypes.PaymentVerified,
                                    $"eSewa payment verified via status check (Transaction {eSewaRef})",
                                    new { gateway = "esewa", transactionCode = eSewaRef, transactionUuid = txUuid, amount = status.TotalAmount },
                                    entityName: "PaymentRequestLog", entityId: statusLogId.ToString());
                                await CompleteExamFormSubmissionAsync(statusLogId, eSewaRef);
                            }

                            TempData["TransactionCode"] = eSewaRef;
                            TempData["TransactionUuid"] = txUuid;
                            return RedirectToAction(nameof(PaymentSuccess));
                        }

                        var statusData = status != null
                            ? $"No response data received from eSewa. QueryString: {Request.QueryString}. Status check: {status.Status}"
                            : $"No response data received from eSewa. QueryString: {Request.QueryString}. Status check: unreachable";

                        // eSewa reports COMPLETE but returned no transaction code.
                        // Cannot trust it as a confirmed, fully-paid transaction, but
                        // a real payment may still exist. Hold the log as pending
                        // verification (status 3) so reconciliation can re-confirm
                        // later instead of showing a false success or dropping it.
                        // The gateway said COMPLETE, so do NOT show the generic
                        // "cancelled / no amount deducted" failure page — present the
                        // same "payment received, under verification" state used by
                        // the Khalti and lost-log paths.
                        if (ESewaPaymentStatus.IsTerminalStatus(status?.Status))
                        {
                            await dashboardService.UpdatePaymentRequestLogAsync(resolvedLogId.Value, "", false, statusData, "Payment not completed at eSewa.");
                        }
                        else
                        {
                            // Ambiguous (PENDING / NOT_FOUND / gateway unreachable): a real
                            // payment may exist, so hold it as pending verification rather
                            // than hard-failing and hiding a charged payment. Reconciliation
                            // re-checks it live against the status API.
                            await dashboardService.MarkPaymentLogPendingVerificationAsync(resolvedLogId.Value, statusData,
                                "eSewa status is not COMPLETE or could not be confirmed; held pending for reconciliation.");
                            TempData["PaymentUnderVerification"] = true;
                            TempData["SuccessMessage"] = PaymentUnderVerificationMessage;
                            TempData["TransactionUuid"] = txUuid;
                            return RedirectToAction(nameof(PaymentSuccess));
                        }
                    }
                    catch (Exception statusEx)
                    {
                        logger.LogError(statusEx, "ESewaCallback: status check failed for logId={LogId}", resolvedLogId.Value);
                        await dashboardService.MarkPaymentLogPendingVerificationAsync(resolvedLogId.Value,
                            $"No response data received from eSewa. QueryString: {Request.QueryString}",
                            "eSewa status check failed; held pending for reconciliation.");
                        TempData["PaymentUnderVerification"] = true;
                        TempData["SuccessMessage"] = PaymentUnderVerificationMessage;
                        TempData["TransactionUuid"] = txUuid;
                        return RedirectToAction(nameof(PaymentSuccess));
                    }
                }
                else
                {
                    await dashboardService.MarkPaymentLogPendingVerificationAsync(resolvedLogId.Value,
                        $"No response data received from eSewa. QueryString: {Request.QueryString}",
                        "eSewa callback carried no data and no transaction UUID was stored; held pending for reconciliation.");
                    TempData["PaymentUnderVerification"] = true;
                    TempData["SuccessMessage"] = PaymentUnderVerificationMessage;
                    return RedirectToAction(nameof(PaymentSuccess));
                }
            }

            await auditLogWriter.LogAsync(ActivityTypes.PaymentVerificationFailed,
                "eSewa callback received no response data",
                new { gateway = "esewa", reason = "no_data" }, AuditSeverity.Warning);
            TempData["ErrorMessage"] = "Payment was cancelled or not completed at eSewa. No amount has been deducted. Please try again.";
            return RedirectToAction(nameof(PaymentFailure));
        }

        try
        {
            var log = resolvedLogId.HasValue ? await dashboardService.GetPaymentLogByIdAsync(resolvedLogId.Value) : null;
            if (log != null) TempData["ExamScheduleId"] = log.ExamScheduleId;

            logger.LogInformation("ESewaCallback: raw data length={Length}, first100={Preview}", data.Length, data.Length > 100 ? data[..100] : data);

            var base64 = data.Replace('-', '+').Replace('_', '/');
            switch (base64.Length % 4)
            {
                case 2: base64 += "=="; break;
                case 3: base64 += "="; break;
            }

            var decodedBytes = Convert.FromBase64String(base64);
            var decodedJson = System.Text.Encoding.UTF8.GetString(decodedBytes);
            logger.LogInformation("ESewaCallback: decodedJson={Json}", decodedJson);

            var response = System.Text.Json.JsonSerializer.Deserialize<ESewaVerifyResponse>(decodedJson,
                new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString
                });

            if (response == null)
            {
                logger.LogWarning("ESewaCallback: deserialized response is null");
                if (resolvedLogId.HasValue)
                    await dashboardService.MarkPaymentLogPendingVerificationAsync(resolvedLogId.Value, decodedJson, "Invalid response from eSewa; held pending for reconciliation.");

                await auditLogWriter.LogAsync(ActivityTypes.PaymentVerificationFailed,
                    "eSewa callback returned an invalid response payload",
                    new { gateway = "esewa", reason = "invalid_response" }, AuditSeverity.Warning);
                TempData["PaymentUnderVerification"] = true;
                TempData["SuccessMessage"] = PaymentUnderVerificationMessage;
                return RedirectToAction(nameof(PaymentSuccess));
            }

            logger.LogInformation("ESewaCallback: txCode={TxCode}, status={Status}, totalAmount={Amount}, uuid={Uuid}, productCode={ProductCode}",
                response.TransactionCode, response.Status, response.TotalAmount, response.TransactionUuid, response.ProductCode);

            var sigValid = await esewaService.VerifyResponseSignatureAsync(response, decodedJson);
            logger.LogInformation("ESewaCallback: signatureValid={SigValid}", sigValid);

            if (!sigValid)
            {
                logger.LogWarning("ESewaCallback: signature verification failed for logId={LogId}. Holding for reconciliation (a real payment may exist).", resolvedLogId);
                if (resolvedLogId.HasValue)
                    await dashboardService.MarkPaymentLogPendingVerificationAsync(resolvedLogId.Value, decodedJson, "eSewa callback signature verification failed; held pending for reconciliation.");

                await auditLogWriter.LogAsync(ActivityTypes.PaymentVerificationFailed,
                    "eSewa callback signature verification failed",
                    new { gateway = "esewa", reason = "signature_invalid", transactionCode = response.TransactionCode }, AuditSeverity.Warning);
                TempData["PaymentUnderVerification"] = true;
                TempData["SuccessMessage"] = PaymentUnderVerificationMessage;
                return RedirectToAction(nameof(PaymentSuccess));
            }

            // The signature is valid, so the payload itself says which payment this is.
            // Complete only the log that was started with that transaction uuid and that
            // belongs to this student; a signed response from one payment must never
            // settle a different, unpaid log.
            var paidLog = string.IsNullOrWhiteSpace(response.TransactionUuid)
                ? null
                : await dashboardService.GetPaymentLogByProviderReferenceAsync(response.TransactionUuid);
            if (!IsOwnPaymentLog(paidLog, ownRegistrationId))
                paidLog = null;

            if (paidLog?.Id != resolvedLogId)
            {
                logger.LogWarning("ESewaCallback: payload uuid {Uuid} belongs to logId={PaidLogId}, not the resolved logId={ResolvedLogId}. Using the payload's log.",
                    response.TransactionUuid, paidLog?.Id, resolvedLogId);
                if (paidLog == null)
                    await auditLogWriter.LogAsync(ActivityTypes.PaymentVerificationFailed,
                        "eSewa callback payload did not match any payment started by this student",
                        new { gateway = "esewa", reason = "uuid_not_owned", transactionUuid = response.TransactionUuid, resolvedLogId }, AuditSeverity.Warning);
            }

            log = paidLog;
            resolvedLogId = paidLog?.Id;
            if (log != null) TempData["ExamScheduleId"] = log.ExamScheduleId;

            if (resolvedLogId.HasValue)
            {
                var alreadyCompleted = await RedirectIfPaymentAlreadyCompletedAsync(resolvedLogId.Value, response.TransactionUuid);
                if (alreadyCompleted != null) return alreadyCompleted;
            }

            var verified = await esewaService.VerifyTransactionAsync(response.TransactionUuid!, response.TotalAmount);
            var verifyData = verified != null
                ? System.Text.Json.JsonSerializer.Serialize(verified)
                : "null";
            var combinedData = $"{{\"callback\":{decodedJson},\"verification\":{verifyData}}}";

            // eSewa sandbox returns "ref_id" instead of "transaction_code"; use
            // whichever reference exists so the payment confirms in the DB and the
            // student gets the SMS + registration instead of "Under Verification".
            var eSewaRef = !string.IsNullOrWhiteSpace(response.TransactionCode)
                ? response.TransactionCode
                : !string.IsNullOrWhiteSpace(verified?.RefId)
                    ? verified.RefId
                    : response.TransactionUuid ?? "";

            logger.LogInformation("ESewaCallback: verifyResult={Status}", verified?.Status ?? "null");

            if (verified == null || verified.Status != "COMPLETE")
            {
                if (verified != null && ESewaPaymentStatus.IsTerminalStatus(verified.Status))
                {
                    if (resolvedLogId.HasValue)
                        await dashboardService.UpdatePaymentRequestLogAsync(resolvedLogId.Value, response.TransactionCode ?? "", false, combinedData, "Transaction verification failed via eSewa.");

                    await auditLogWriter.LogAsync(ActivityTypes.PaymentVerificationFailed,
                        "eSewa transaction verification failed",
                        new { gateway = "esewa", reason = "transaction_terminal", status = verified.Status, transactionCode = response.TransactionCode }, AuditSeverity.Error);
                    TempData["ErrorMessage"] = "Payment was cancelled or not completed at eSewa. No amount has been deducted.";
                    return RedirectToAction(nameof(PaymentFailure));
                }

                // Ambiguous (PENDING / NOT_FOUND / gateway unreachable): a real payment
                // may exist — hold it as pending verification for reconciliation.
                if (resolvedLogId.HasValue)
                    await dashboardService.MarkPaymentLogPendingVerificationAsync(resolvedLogId.Value, combinedData,
                        "eSewa transaction verification inconclusive; held pending for reconciliation.");

                await auditLogWriter.LogAsync(ActivityTypes.PaymentVerificationFailed,
                    "eSewa transaction verification inconclusive",
                    new { gateway = "esewa", reason = "transaction_not_complete", status = verified?.Status, transactionCode = response.TransactionCode }, AuditSeverity.Warning);
                TempData["PaymentUnderVerification"] = true;
                TempData["SuccessMessage"] = PaymentUnderVerificationMessage;
                return RedirectToAction(nameof(PaymentSuccess));
            }

            // Amount check: eSewa was asked for the log's amount in whole rupees. A paid
            // amount that differs is never auto-confirmed; hold it for the exam office.
            if (log != null && decimal.Round(response.TotalAmount) != decimal.Round(log.Amount))
            {
                logger.LogWarning("ESewaCallback: amount mismatch for logId={LogId}. eSewa={Paid}, expected={Expected}. Holding for reconciliation.",
                    log.Id, response.TotalAmount, log.Amount);
                await auditLogWriter.LogAsync(ActivityTypes.PaymentVerificationFailed,
                    $"eSewa amount mismatch (Transaction {eSewaRef}) - held pending for reconciliation",
                    new { gateway = "esewa", transactionUuid = response.TransactionUuid, paid = response.TotalAmount, expected = log.Amount, reason = "amount_mismatch" }, AuditSeverity.Warning);
                await dashboardService.MarkPaymentLogPendingVerificationAsync(log.Id, combinedData, "eSewa amount mismatch; held pending for exam office verification.");
                TempData["PaymentUnderVerification"] = true;
                TempData["SuccessMessage"] = PaymentUnderVerificationMessage;
                TempData["TransactionUuid"] = response.TransactionUuid;
                return RedirectToAction(nameof(PaymentSuccess));
            }

            if (resolvedLogId.HasValue)
            {
                var paidLogId = resolvedLogId.Value;
                var outcome = await dashboardService.CompletePaymentOnceAsync(paidLogId, eSewaRef, combinedData,
                    "Payment verified via eSewa.", () => HandlePostPaymentRegistration(paidLogId));

                if (outcome == PaymentCompletionOutcome.DuplicateGatewayTransaction)
                    return await HoldDuplicateGatewayTransactionAsync("esewa", paidLogId, eSewaRef, combinedData);

                if (outcome == PaymentCompletionOutcome.Completed)
                {
                    await auditLogWriter.LogAsync(ActivityTypes.PaymentVerified,
                        $"eSewa payment verified (Transaction {eSewaRef})",
                        new { gateway = "esewa", transactionCode = eSewaRef, transactionUuid = response.TransactionUuid, amount = response.TotalAmount },
                        entityName: "PaymentRequestLog", entityId: paidLogId.ToString());
                    await CompleteExamFormSubmissionAsync(paidLogId, eSewaRef);
                }
            }
            else
            {
                // eSewa confirmed the transaction complete but the payment log
                // could not be resolved (session lost AND fallback failed). Never
                // silently drop a confirmed payment: record it as pending
                // verification so the exam office can reconcile the receipt and
                // the student sees the correct status instead of "Pay Now".
                var eSewaLostLog = await RecordUnresolvedCallbackPaymentAsync(
                    "esewa", examScheduleId: null, response.TotalAmount,
                    eSewaRef,
                    combinedData, "Payment completed at eSewa but could not be linked to a payment log. Pending exam office verification.",
                    eSewaRef);
                if (eSewaLostLog)
                {
                    TempData["PaymentUnderVerification"] = true;
                    TempData["SuccessMessage"] = PaymentUnderVerificationMessage;
                }
                else
                {
                    TempData["ErrorMessage"] = PaymentUnlinkableMessage;
                    return RedirectToAction(nameof(PaymentFailure));
                }
            }
            TempData["TransactionCode"] = eSewaRef;
            TempData["TransactionUuid"] = response.TransactionUuid;

            return RedirectToAction(nameof(PaymentSuccess));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "ESewaCallback: exception processing callback. queryString={QueryString}", Request.QueryString);
            TempData["ErrorMessage"] = "Failed to process eSewa callback.";
            return RedirectToAction(nameof(PaymentFailure));
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> KhaltiPayment(int examScheduleId, decimal amount, string? selectedSubjectIds)
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var missingFields = await GetMissingMandatoryProfileFieldsAsync(user);
        if (missingFields.Count > 0)
        {
            TempData["ErrorMessage"] = "Please complete your mandatory profile details before filling an exam form.";
            return RedirectToAction(nameof(ExamForms));
        }

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null) return NotFound("Student registration not found.");

        var invoiceNumber = NewInvoiceNumber(registration.Id);
        var selection = ReExamSubjectSelection.Parse(selectedSubjectIds);

        var selectionValidation = await ValidateSubjectSelectionAsync(examScheduleId, selection, user.Id);
        if (!selectionValidation.Ok)
        {
            TempData["ErrorMessage"] = selectionValidation.Error;
            return RedirectToAction(nameof(PayExamFee), new { examScheduleId });
        }

        // Security: the posted amount is never trusted (see ProcessPayment).
        amount = await dashboardService.ComputeSelectionFeeAsync(examScheduleId, selection, user.Id);

        var fullName = registration.FirstName.GetFullName(registration.MiddleName, registration.LastName);

        // Fee-exempt (disabled) students pay nothing: complete the registration
        // directly and skip the gateway so no Rs 0 payment is initiated.
        if (amount == 0)
        {
            return await CompleteWaivedRegistrationAsync(examScheduleId, registration.Id, selection,
                fullName, registration.Email, registration.ContactNumber, registration.DateOfBirthAD);
        }

        // Step 1: create the payment record with PaymentProvider=Khalti, PaymentStatus=Created.
        int logId;
        if (selection.Count == 0)
        {
            logId = await dashboardService.CreatePaymentRequestLogAsync(
                examScheduleId, registration.Id, amount, "khalti", invoiceNumber,
                fullName, registration.Email, registration.ContactNumber, registration.DateOfBirthAD);
        }
        else
        {
            logId = await dashboardService.CreatePaymentRequestLogWithSubjectsAsync(
                examScheduleId, registration.Id, amount, "khalti", invoiceNumber, selection,
                fullName, registration.Email, registration.ContactNumber, registration.DateOfBirthAD);
        }

        try
        {
            // Sign a state token bound to this log and embed it in the Khalti return URL so
            // the callback can be verified (anti-forgery) without trusting a session flag.
            var stateToken = paymentStateTokenService.Generate(logId, TimeSpan.FromMinutes(30));

            var scheme = Request.Scheme;
            var host = Request.Host.Value;
            var baseUrl = $"{scheme}://{host}";

            var returnUrl = Url.Action(nameof(KhaltiCallback), "StudentDashboard", new { area = "Students" }, scheme)!;
            if (!string.IsNullOrEmpty(stateToken))
                returnUrl = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(returnUrl, "state", stateToken);

            // Step 2 + 3: initiate at Khalti and persist the pidx (Initialted) before returning.
            var initiated = await dashboardService.InitiateKhaltiPaymentAsync(
                logId, returnUrl, baseUrl,
                fullName, registration.Email, registration.ContactNumber);

            if (initiated == null || string.IsNullOrEmpty(initiated.Value.Pidx))
            {
                TempData["ErrorMessage"] = "Khalti did not return a payment URL. Please try again.";
                return RedirectToAction(nameof(PayExamFee), new { examScheduleId });
            }

            await auditLogWriter.LogAsync(ActivityTypes.PaymentInitiated,
                $"Khalti payment initiated for Rs {amount:N0} (Invoice {invoiceNumber})",
                new { gateway = "khalti", invoiceNumber, amount, examScheduleId, pidx = initiated.Value.Pidx },
                entityName: "PaymentRequestLog", entityId: logId.ToString());

            logger.LogInformation("Khalti initiate succeeded: logId={LogId}, pidx={Pidx}", logId, initiated.Value.Pidx);

            // Step 4: only after the pidx is durable, return the payment URL to the frontend.
            return Json(new
            {
                paymentId = logId,
                invoiceNumber,
                paymentUrl = initiated.Value.PaymentUrl,
                pidx = initiated.Value.Pidx,
                redirect = true
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Khalti payment initiation failed for logId={LogId}", logId);
            TempData["ErrorMessage"] = $"Khalti payment failed: {ex.Message}";
            return RedirectToAction(nameof(PayExamFee), new { examScheduleId });
        }
    }

    public async Task<IActionResult> KhaltiCallback(string? pidx, string? state, string? status, string? transaction_id, string? purchase_order_id)
    {
        logger.LogInformation("KhaltiCallback hit: pidx={Pidx}, statePresent={StatePresent}, callbackStatus={Status}", pidx, !string.IsNullOrEmpty(state), status);

        if (string.IsNullOrEmpty(pidx))
        {
            TempData["ErrorMessage"] = "No payment identifier received from Khalti.";
            return RedirectToAction(nameof(PaymentFailure));
        }

        try
        {
            // Resolve the originating log from the signed state token first, then the
            // invoice number Khalti echoes back, then the pidx itself. Whichever way it is
            // found, the log is only accepted when it is a Khalti log that belongs to the
            // signed-in student AND was started with this exact pidx. Without the pidx
            // match, the pidx of one paid transaction could settle any other Khalti log.
            var ownRegistrationId = await GetOwnStudentRegistrationIdAsync();

            bool IsBoundKhaltiLog(PaymentRequestLog? candidate) =>
                IsOwnPaymentLog(candidate, ownRegistrationId)
                && string.Equals(candidate!.PaymentProvider, PaymentProviders.Khalti, StringComparison.OrdinalIgnoreCase)
                && (candidate.ProviderReferenceId == pidx || candidate.TransactionId == pidx);

            PaymentRequestLog? log = null;

            var requestedLogId = paymentStateTokenService.Verify(state);
            if (requestedLogId.HasValue)
            {
                var stateLog = await dashboardService.GetPaymentLogByIdAsync(requestedLogId.Value);
                if (IsBoundKhaltiLog(stateLog))
                    log = stateLog;
                else
                    logger.LogWarning("KhaltiCallback: state token resolved logId={LogId} but it is not this student's log for pidx {Pidx}.", requestedLogId, pidx);
            }

            if (log == null && !string.IsNullOrEmpty(purchase_order_id))
            {
                var invoiceLog = await dashboardService.GetPaymentLogByInvoiceNumberAsync(purchase_order_id);
                if (IsBoundKhaltiLog(invoiceLog))
                {
                    log = invoiceLog;
                    logger.LogInformation("KhaltiCallback: resolved log via invoice fallback logId={LogId}", invoiceLog!.Id);
                }
            }

            if (log == null)
            {
                var pidxLog = await dashboardService.GetPaymentLogByProviderReferenceAsync(pidx!);
                if (IsBoundKhaltiLog(pidxLog))
                    log = pidxLog;
            }

            int? resolvedLogId = log?.Id;

            // Idempotency guard: a payment already completed locally must not be processed
            // again (e.g. Khalti redirecting the user twice, or a replayed callback).
            if (log != null && string.Equals(log.PaymentStatus, PaymentStatusValues.Completed, StringComparison.OrdinalIgnoreCase))
            {
                logger.LogInformation("KhaltiCallback: payment logId={LogId} already Completed; ignoring duplicate callback.", log.Id);
                TempData["ExamScheduleId"] = log.ExamScheduleId;
                TempData["TransactionCode"] = log.ProviderTransactionId ?? log.TransactionId;
                TempData["TransactionUuid"] = pidx;
                return RedirectToAction(nameof(PaymentSuccess));
            }

            var lookup = await khaltiService.LookupPaymentAsync(pidx!);
            var responseData = System.Text.Json.JsonSerializer.Serialize(new
            {
                pidx,
                state_present = !string.IsNullOrEmpty(state),
                callback_status = status,
                callback_transaction_id = transaction_id,
                purchase_order_id,
                lookup
            });

            // Amount verification: Khalti returns total_amount in paisa; the local record
            // stores NPR. A mismatch must never be silently confirmed, but it also must not
            // hard-fail a payment the student actually made — hold it for exam-office
            // reconciliation instead of hiding a possibly-real payment.
            if (log != null && lookup != null && lookup.TotalAmount != (long)(log.Amount * 100m))
            {
                logger.LogWarning("KhaltiCallback: amount mismatch for logId={LogId}. Khalti={KhaltiPaisa}, expected={ExpectedPaisa}. Holding for reconciliation.",
                    log.Id, lookup.TotalAmount, (long)(log.Amount * 100m));
                await auditLogWriter.LogAsync(ActivityTypes.PaymentVerificationFailed,
                    $"Khalti amount mismatch (pidx {pidx}) — held pending for reconciliation",
                    new { gateway = "khalti", pidx, khaltiPaisa = lookup.TotalAmount, expectedPaisa = (long)(log.Amount * 100m), reason = "amount_mismatch" }, AuditSeverity.Warning);
                if (log.Id > 0)
                    await dashboardService.MarkPaymentLogPendingVerificationAsync(log.Id, responseData, "Khalti amount mismatch; held pending for exam office verification.");
                TempData["PaymentUnderVerification"] = true;
                TempData["SuccessMessage"] = PaymentUnderVerificationMessage;
                TempData["TransactionUuid"] = pidx;
                return RedirectToAction(nameof(PaymentSuccess));
            }

            var lookupStatus = lookup?.Status;
            if (lookupStatus == null || !string.Equals(lookupStatus, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                // A terminal, non-success Khalti status (expired / user canceled /
                // failed) means no money was taken — it is safe to hard-fail. Any
                // other outcome (Initiated/Pending) or an unreachable gateway is
                // ambiguous: the student may have been charged, so hold the payment
                // as pending verification so reconciliation can re-confirm it.
                if (lookupStatus != null && KhaltiPaymentStatus.IsTerminalStatus(lookupStatus))
                {
                    logger.LogWarning("Khalti payment verification failed: status={LookupStatus}, callback_status={CallbackStatus}", lookup?.Status, status);
                    if (resolvedLogId.HasValue)
                        await dashboardService.UpdatePaymentRequestLogAsync(resolvedLogId.Value, transaction_id ?? "", false, responseData, "Payment verification failed via Khalti.");

                    await auditLogWriter.LogAsync(ActivityTypes.PaymentVerificationFailed,
                        $"Khalti payment verification failed (status: {lookup?.Status ?? "Unknown"})",
                        new { gateway = "khalti", pidx, reason = "lookup_terminal", lookupStatus = lookup?.Status, callbackStatus = status }, AuditSeverity.Error);

                    TempData["ErrorMessage"] = GetKhaltiVerificationFailureMessage(lookup?.Status);
                    return RedirectToAction(nameof(PaymentFailure));
                }

                logger.LogWarning("Khalti payment verification inconclusive: status={LookupStatus}, callback_status={CallbackStatus}. Holding for reconciliation.", lookup?.Status, status);
                if (resolvedLogId.HasValue)
                    await dashboardService.MarkPaymentLogPendingVerificationAsync(resolvedLogId.Value, responseData, "Khalti lookup did not confirm COMPLETE; held pending for reconciliation.");

                await auditLogWriter.LogAsync(ActivityTypes.PaymentVerificationFailed,
                    $"Khalti payment verification inconclusive (status: {lookup?.Status ?? "Unknown"})",
                    new { gateway = "khalti", pidx, reason = "lookup_not_completed", lookupStatus = lookup?.Status, callbackStatus = status }, AuditSeverity.Warning);

                TempData["PaymentUnderVerification"] = true;
                TempData["SuccessMessage"] = PaymentUnderVerificationMessage;
                TempData["TransactionUuid"] = pidx;
                return RedirectToAction(nameof(PaymentSuccess));
            }

            // Khalti reports Completed but returned no transaction id on the lookup and the
            // callback carried none either. Keep the local record pending verification
            // (status 3) so reconciliation can re-confirm it later.
            var khaltiTransactionId = lookup?.TransactionId ?? transaction_id;
            if (string.IsNullOrWhiteSpace(khaltiTransactionId))
            {
                logger.LogWarning("KhaltiCallback: status Completed but no transaction id returned for pidx={Pidx}. Holding as pending for reconciliation.", pidx);
                await auditLogWriter.LogAsync(ActivityTypes.PaymentVerificationFailed,
                    $"Khalti payment completed but returned no transaction id (pidx: {pidx})",
                    new { gateway = "khalti", pidx, reason = "missing_transaction_id", lookupStatus = lookup?.Status }, AuditSeverity.Warning);

                if (resolvedLogId.HasValue)
                {
                    await dashboardService.MarkPaymentLogPendingVerificationAsync(resolvedLogId.Value,
                        responseData,
                        "Khalti status is Completed but returned no transaction id; held pending for reconciliation.");
                    TempData["PaymentUnderVerification"] = true;
                    TempData["SuccessMessage"] = PaymentUnderVerificationMessage;
                    return RedirectToAction(nameof(PaymentSuccess));
                }

                var pendingKhaltiLostLog = await RecordUnresolvedCallbackPaymentAsync(
                    "khalti", examScheduleId: null, (lookup?.TotalAmount > 0 ? (decimal)lookup.TotalAmount / 100m : 0m),
                    pidx,
                    responseData, "Payment completed at Khalti but carried no transaction id. Pending exam office verification.",
                    purchase_order_id);
                if (pendingKhaltiLostLog)
                {
                    TempData["PaymentUnderVerification"] = true;
                    TempData["SuccessMessage"] = PaymentUnderVerificationMessage;
                    return RedirectToAction(nameof(PaymentSuccess));
                }

                TempData["ErrorMessage"] = PaymentUnlinkableMessage;
                return RedirectToAction(nameof(PaymentFailure));
            }

            logger.LogInformation("Khalti payment successful: transaction_id={TransactionId}", khaltiTransactionId);

            // The log was resolved (and bound to this pidx and student) above. If it
            // could not be, the payment is recorded as a pending-verification orphan.
            int? completedLogId = resolvedLogId;

            if (completedLogId.HasValue)
            {
                var paidLogId = completedLogId.Value;
                var outcome = await dashboardService.CompletePaymentOnceAsync(paidLogId, khaltiTransactionId, responseData,
                    "Payment verified via Khalti.", () => HandlePostPaymentRegistration(paidLogId));

                if (outcome == PaymentCompletionOutcome.DuplicateGatewayTransaction)
                    return await HoldDuplicateGatewayTransactionAsync("khalti", paidLogId, khaltiTransactionId, responseData);

                if (outcome == PaymentCompletionOutcome.Completed)
                {
                    await auditLogWriter.LogAsync(ActivityTypes.PaymentVerified,
                        $"Khalti payment verified (Transaction {khaltiTransactionId})",
                        new { gateway = "khalti", pidx, transactionId = khaltiTransactionId, amount = lookup?.TotalAmount, verifiedByIdentity = User?.Identity?.IsAuthenticated == true ? "student" : "system" },
                        entityName: "PaymentRequestLog", entityId: paidLogId.ToString());
                    await CompleteExamFormSubmissionAsync(paidLogId, khaltiTransactionId);
                }
            }
            else
            {
                // Khalti confirmed the payment but the log could not be resolved. Record it
                // as pending verification for the exam office instead of silently dropping it.
                var khaltiLostLog = await RecordUnresolvedCallbackPaymentAsync(
                    "khalti", examScheduleId: null, (lookup?.TotalAmount > 0 ? (decimal)lookup.TotalAmount / 100m : 0m),
                    pidx,
                    responseData, "Payment completed at Khalti but could not be linked to a payment log. Pending exam office verification.",
                    purchase_order_id);
                if (khaltiLostLog)
                {
                    TempData["PaymentUnderVerification"] = true;
                    TempData["SuccessMessage"] = PaymentUnderVerificationMessage;
                }
                else
                {
                    TempData["ErrorMessage"] = PaymentUnlinkableMessage;
                    return RedirectToAction(nameof(PaymentFailure));
                }
            }

            TempData["TransactionCode"] = khaltiTransactionId;
            TempData["TransactionUuid"] = pidx;

            return RedirectToAction(nameof(PaymentSuccess));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Khalti callback processing failed");
            if (ex.Message.StartsWith("Khalti configuration is invalid", StringComparison.OrdinalIgnoreCase))
                TempData["ErrorMessage"] = ex.Message;
            else
                TempData["ErrorMessage"] = "Failed to process Khalti callback.";
            return RedirectToAction(nameof(PaymentFailure));
        }
    }



    public IActionResult PaymentSuccess()
    {
        return View();
    }

    public IActionResult PaymentFailure()
    {
        return View();
    }

    private static string GetKhaltiVerificationFailureMessage(string? status) =>
        FWU.Exam.Management.Infrastructure.Services.KhaltiPaymentStatus.GetVerificationFailureMessage(status);

    private async Task<List<string>> GetMissingMandatoryProfileFieldsAsync(AppUser user) =>
        await dashboardService.GetMissingMandatoryProfileFieldsAsync(user.Id, user.Email, user.PhoneNumber, user.ProfilePath, user.SignaturePath);

    private async Task<(bool Ok, string? Error)> ValidateSubjectSelectionAsync(int examScheduleId, Dictionary<int, ReExamLegs> selection, string userId)
    {
        var schedule = await dashboardService.GetExamScheduleByIdAsync(examScheduleId);
        if (schedule == null)
            return (false, "Exam schedule not found.");

        if (dashboardService.IsReExamType(schedule.ExamType?.Name))
            return await ValidateReExamSubjectSelectionAsync(examScheduleId, selection, userId);

        var subjectIds = selection.Keys.ToList();

        var offerings = await dashboardService.GetSubjectOfferingsForScheduleAsync(examScheduleId);
        var offeringLookup = offerings.ToDictionary(o => o.Id);
        foreach (var id in subjectIds)
        {
            if (!offeringLookup.ContainsKey(id))
                return (false, "Selected subject is not part of this exam schedule.");
        }

        var electiveOfferings = offerings
            .Where(o => !o.IsCompulsory
                && (o.SubjectCatalog?.SubjectTypeId ?? 0) > 0
                && !IsCompulsorySubjectTypeName(o.SubjectCatalog?.SubjectType?.Name, o.SubjectCatalog?.SubjectType?.Code))
            .ToList();

        var availableElectives = electiveOfferings.Count;
        var requiredElectives = Math.Max(0, schedule.MinElectiveSubjects);
        if (requiredElectives > availableElectives)
            requiredElectives = availableElectives;

        var selectedElectiveCount = electiveOfferings.Count(o => subjectIds.Contains(o.Id));
        if (requiredElectives == 0)
        {
            if (selectedElectiveCount != 0)
                return (false, "No elective subjects should be selected for this exam schedule.");
            return (true, null);
        }
        if (availableElectives > 0 && selectedElectiveCount != requiredElectives)
        {
            return (false, requiredElectives == 1
                ? "Please select exactly 1 elective subject."
                : $"Please select exactly {requiredElectives} elective subjects.");
        }

        return (true, null);
    }

    // Re-exam forms draw subjects from the student's failed history, which may
    // reference offerings of an older curriculum version than the schedule
    // resolves to. Membership is therefore validated against every offering of
    // the same program + semester number regardless of version. Each chosen leg
    // must actually be offered by that subject (HasTheory/HasPractical) and at
    // least one leg must be ticked per subject. When the student has recorded
    // failures, selection is restricted to failed subjects/legs only.
    private async Task<(bool Ok, string? Error)> ValidateReExamSubjectSelectionAsync(int examScheduleId, Dictionary<int, ReExamLegs> selection, string userId)
    {
        if (selection.Count == 0)
            return (false, "Please select at least one subject.");

        var info = await context.ExamSchedules.AsNoTracking()
            .Where(es => es.Id == examScheduleId)
            .Select(es => new { es.ProgramId, SemesterNumber = es.SemesterInstance!.Semester!.Number })
            .FirstOrDefaultAsync();
        if (info == null)
            return (false, "Exam schedule not found.");

        var offerings = await context.SubjectOfferings.AsNoTracking()
            .Where(so => so.ProgramId == info.ProgramId
                      && so.Semester != null && so.Semester.Number == info.SemesterNumber)
            .Select(so => new { so.Id, so.HasTheory, so.HasPractical })
            .ToListAsync();
        var offeringLookup = offerings.ToDictionary(o => o.Id);

        var failedOptions = await dashboardService.GetFailedSubjectOptionsForStudentAsync(examScheduleId, userId);
        var restrictToFailed = failedOptions.Count > 0;
        var failedLegsById = restrictToFailed
            ? failedOptions.ToDictionary(o => o.SubjectOfferingId, o => o.FailedLegs)
            : new Dictionary<int, ReExamLegs>();

        foreach (var (offeringId, legs) in selection)
        {
            if (!offeringLookup.TryGetValue(offeringId, out var offering))
                return (false, "Selected subject is not part of this exam schedule.");

            // Legacy plain-id tokens carry ReExamLegs.None meaning "both
            // available papers" (see ReExamSubjectSelection.Parse) — resolve
            // them instead of rejecting.
            var effectiveLegs = legs == ReExamLegs.None
                ? (offering.HasTheory ? ReExamLegs.Theory : ReExamLegs.None)
                  | (offering.HasPractical ? ReExamLegs.Practical : ReExamLegs.None)
                : legs;

            if (effectiveLegs == ReExamLegs.None || (!effectiveLegs.HasFlag(ReExamLegs.Theory) && !effectiveLegs.HasFlag(ReExamLegs.Practical)))
                return (false, $"Please select at least one exam paper (theory or practical) for every chosen subject.");

            if (effectiveLegs.HasFlag(ReExamLegs.Theory) && !offering.HasTheory)
                return (false, "One of the selected subjects does not offer a theory paper.");
            if (effectiveLegs.HasFlag(ReExamLegs.Practical) && !offering.HasPractical)
                return (false, "One of the selected subjects does not offer a practical paper.");

            if (restrictToFailed)
            {
                if (!failedLegsById.TryGetValue(offeringId, out var failedLegs) || failedLegs == ReExamLegs.None)
                    return (false, "Only failed subjects can be selected for this exam form.");

                if (effectiveLegs.HasFlag(ReExamLegs.Theory) && !failedLegs.HasFlag(ReExamLegs.Theory))
                    return (false, "Only failed exam papers can be selected for this subject.");
                if (effectiveLegs.HasFlag(ReExamLegs.Practical) && !failedLegs.HasFlag(ReExamLegs.Practical))
                    return (false, "Only failed exam papers can be selected for this subject.");
            }
        }

        return (true, null);
    }

    // Legacy plain-id tokens ("301") parse to ReExamLegs.None meaning "both
    // available papers". Upgrade them to explicit legs so validation, the
    // charge-delta math and every stored log carry unambiguous data.
    private async Task<Dictionary<int, ReExamLegs>> NormalizeLegacySelectionLegsAsync(
        int examScheduleId, Dictionary<int, ReExamLegs> selection)
    {
        var legacyIds = selection.Where(kvp => kvp.Value == ReExamLegs.None)
            .Select(kvp => kvp.Key)
            .ToList();
        if (legacyIds.Count == 0)
            return selection;

        var schedule = await dashboardService.GetExamScheduleByIdAsync(examScheduleId);
        if (schedule == null)
            return selection;

        Dictionary<int, (bool HasTheory, bool HasPractical)> availability;
        if (dashboardService.IsReExamType(schedule.ExamType?.Name))
        {
            // Same membership pool the re-exam validator uses: every offering
            // of the program + semester number regardless of curriculum version.
            var info = await context.ExamSchedules.AsNoTracking()
                .Where(es => es.Id == examScheduleId)
                .Select(es => new { es.ProgramId, SemesterNumber = es.SemesterInstance!.Semester!.Number })
                .FirstOrDefaultAsync();
            if (info == null)
                return selection;

            availability = await context.SubjectOfferings.AsNoTracking()
                .Where(so => so.ProgramId == info.ProgramId
                          && so.Semester != null && so.Semester.Number == info.SemesterNumber)
                .Select(so => new { so.Id, so.HasTheory, so.HasPractical })
                .ToDictionaryAsync(x => x.Id, x => (x.HasTheory, x.HasPractical));
        }
        else
        {
            availability = (await dashboardService.GetSubjectOfferingsForScheduleAsync(examScheduleId))
                .ToDictionary(o => o.Id, o => (o.HasTheory, o.HasPractical));
        }

        foreach (var offeringId in legacyIds)
        {
            if (!availability.TryGetValue(offeringId, out var flags))
                continue;

            var legs = ReExamLegs.None;
            if (flags.HasTheory) legs |= ReExamLegs.Theory;
            if (flags.HasPractical) legs |= ReExamLegs.Practical;
            selection[offeringId] = legs;
        }

        return selection;
    }

    private async Task<bool> RecordUnresolvedCallbackPaymentAsync(
        string gateway, int? examScheduleId, decimal amount, string transactionUuid,
        string responseData, string responseMessage, string? invoiceNumber = null)
    {
        try
        {
            var callbackUser = await userManager.GetUserAsync(User);
            if (callbackUser == null)
            {
                logger.LogWarning("RecordUnresolvedCallbackPaymentAsync: no authenticated user for gateway={Gateway}", gateway);
                return false;
            }

            var callbackRegistration = await dashboardService.GetStudentRegistrationByUserIdAsync(callbackUser.Id);
            if (callbackRegistration == null)
            {
                logger.LogWarning("RecordUnresolvedCallbackPaymentAsync: student registration not found for user={UserId}", callbackUser.Id);
                return false;
            }

            // Prefer to flag an existing pending log (the payment was initiated by
            // this student) rather than creating a duplicate orphan record.
            if (!examScheduleId.HasValue)
            {
                var existingPending = await dashboardService.MarkLatestPendingPaymentForVerificationAsync(
                    callbackRegistration.Id, transactionUuid, responseData, responseMessage);
                if (existingPending != null)
                {
                    logger.LogInformation("RecordUnresolvedCallbackPaymentAsync: marked pending logId={LogId} for verification (gateway={Gateway})",
                        existingPending.Id, gateway);
                    return true;
                }
            }

            var newLogId = await dashboardService.RecordUnresolvedCompletedPaymentAsync(
                examScheduleId, callbackRegistration.Id, amount, gateway, transactionUuid,
                responseData, responseMessage, invoiceNumber);

            logger.LogWarning("RecordUnresolvedCallbackPaymentAsync: created logId={LogId} flagged for verification (gateway={Gateway})",
                newLogId, gateway);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "RecordUnresolvedCallbackPaymentAsync: failed for gateway={Gateway}", gateway);
            return false;
        }
    }

    // Invoice numbers used to be the timestamp plus the registration id, so a double
    // click inside one second produced two logs with the same invoice. The random
    // suffix makes every payment attempt's invoice distinct.
    private static string NewInvoiceNumber(int studentRegistrationId) =>
        $"INV-{DateTime.Now:yyyyMMddHHmmss}-{studentRegistrationId}-{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(3))}";

    private async Task<int?> GetOwnStudentRegistrationIdAsync()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return null;

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        return registration?.Id;
    }

    private static bool IsOwnPaymentLog(PaymentRequestLog? log, int? ownStudentRegistrationId) =>
        log != null
        && ownStudentRegistrationId.HasValue
        && log.StudentRegistrationId == ownStudentRegistrationId.Value;

    // Returns the success redirect when the log is already paid, otherwise null.
    private async Task<IActionResult?> RedirectIfPaymentAlreadyCompletedAsync(int logId, string? gatewayReference)
    {
        var log = await dashboardService.GetPaymentLogByIdAsync(logId);
        if (log == null || log.PaymentRequestLogStatus != 1)
            return null;

        logger.LogInformation("Payment logId={LogId} is already completed; ignoring duplicate callback.", logId);
        TempData["ExamScheduleId"] = log.ExamScheduleId;
        TempData["TransactionCode"] = log.ProviderTransactionId ?? log.TransactionId;
        TempData["TransactionUuid"] = gatewayReference;
        return RedirectToAction(nameof(PaymentSuccess));
    }

    // The gateway reference already settled a different payment log. The money for
    // this log cannot be confirmed automatically, so it is parked for the exam office.
    private async Task<IActionResult> HoldDuplicateGatewayTransactionAsync(string gateway, int logId, string reference, string responseData)
    {
        logger.LogWarning("Gateway reference {Reference} ({Gateway}) already settled another payment; logId={LogId} held for verification.",
            reference, gateway, logId);
        await auditLogWriter.LogAsync(ActivityTypes.PaymentVerificationFailed,
            $"{gateway} transaction {reference} was already used to confirm another payment",
            new { gateway, reference, logId, reason = "duplicate_gateway_transaction" }, AuditSeverity.Warning,
            entityName: "PaymentRequestLog", entityId: logId.ToString());
        await dashboardService.MarkPaymentLogPendingVerificationAsync(logId, responseData,
            "Gateway transaction already settled another payment; held pending for exam office verification.");

        TempData["PaymentUnderVerification"] = true;
        TempData["SuccessMessage"] = PaymentUnderVerificationMessage;
        TempData["TransactionUuid"] = reference;
        return RedirectToAction(nameof(PaymentSuccess));
    }

    private async Task HandlePostPaymentRegistration(int logId)
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null)
        {
            logger.LogWarning("HandlePostPaymentRegistration: User not found for logId={LogId}", logId);
            return;
        }

        var paymentLog = await dashboardService.GetPaymentLogByIdAsync(logId);
        if (paymentLog == null)
        {
            logger.LogWarning("HandlePostPaymentRegistration: PaymentLog not found for logId={LogId}", logId);
            return;
        }

        // The registration below is created for the signed-in user from the log's data,
        // so the log has to be theirs. Callers check this first; throwing here rolls the
        // completion back if one ever forgets.
        if (!IsOwnPaymentLog(paymentLog, await GetOwnStudentRegistrationIdAsync()))
            throw new InvalidOperationException($"Payment log {logId} does not belong to the signed-in student.");

        // A confirmed payment while the form is rejected with an older confirmed
        // payment is a reapply top-up: revive the rejected registration with this
        // log's subject tokens rather than creating a duplicate registration.
        if (await dashboardService.TryCompleteApplyAgainTopUpAsync(logId, user.Id))
        {
            logger.LogInformation("HandlePostPaymentRegistration: Reapply top-up completed for logId={LogId}", logId);
            return;
        }

        if (!paymentLog.StudentRegistrationId.HasValue)
        {
            logger.LogWarning("HandlePostPaymentRegistration: StudentRegistrationId is null on logId={LogId}", logId);
            return;
        }

        var existingRegistration = await dashboardService.HasExistingExamRegistrationAsync(
            paymentLog.ExamScheduleId, user.Id);
        if (existingRegistration)
        {
            logger.LogWarning("HandlePostPaymentRegistration: Existing payment found for scheduleId={ScheduleId}, studentRegId={StudentRegId}. Skipping registration creation.",
                paymentLog.ExamScheduleId, paymentLog.StudentRegistrationId.Value);
            return;
        }

        var selection = ReExamSubjectSelection.Parse(paymentLog.SelectedSubjectIds);

        if (selection.Count == 0)
        {
            logger.LogWarning("HandlePostPaymentRegistration: No subject IDs on logId={LogId} (SelectedSubjectIds={SelectedSubjectIds}). Skipping registration creation.",
                logId, paymentLog.SelectedSubjectIds ?? "null");
            return;
        }

        logger.LogInformation("HandlePostPaymentRegistration: Creating ExamRegistration for logId={LogId}, scheduleId={ScheduleId}, userId={UserId}, subjects={SubjectCount}",
            logId, paymentLog.ExamScheduleId, user.Id, selection.Count);
        await dashboardService.CreateExamRegistrationAsync(paymentLog.ExamScheduleId, user.Id, paymentLog.Amount, selection.Keys.ToList(), paymentLog.StudentRegistrationId.Value, selection);
    }

    private async Task CompleteExamFormSubmissionAsync(int logId, string? reference)
    {
        var log = await dashboardService.GetPaymentLogByIdAsync(logId);
        if (log == null)
        {
            logger.LogWarning("CompleteExamFormSubmission: PaymentRequestLog not found for logId={LogId}", logId);
            return;
        }

        var schedule = await dashboardService.GetExamScheduleByIdAsync(log.ExamScheduleId);
        var scheduleName = schedule?.ExamScheduleName ?? $"Exam Schedule #{log.ExamScheduleId}";

        try
        {
            await notificationService.SendAsync(
                log.Email,
                log.MobileNumber,
                "exam_form_submitted",
                new Dictionary<string, string>
                {
                    ["StudentName"] = log.FullName,
                    ["ExamScheduleName"] = scheduleName,
                    ["Amount"] = log.Amount.ToString("N0"),
                    ["Reference"] = reference ?? string.Empty
                });
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send exam form submitted notification for logId={LogId}", log.Id);
        }

        TempData["ExamScheduleName"] = scheduleName;
        TempData["SuccessMessage"] = $"Your exam form for \"{scheduleName}\" has been submitted successfully.";
    }

    [RequirePermission(Permissions.StudentPortalMarksheet)]
    public async Task<IActionResult> MarksheetPrint(int? examScheduleId)
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration?.RegistrationNumber == null)
        {
            return View(new List<MarksheetViewModel>());
        }

        var resultRecords = await dashboardService.GetResultRecordsAsync(registration.RegistrationNumber);
        var examRegistrations = await dashboardService.GetStudentExamRegistrationsAsync(user.Id);
        var gradePointMap = await GetGradePointMapAsync(registration.ProgramId);

        var marksheets = new List<MarksheetViewModel>();

        foreach (var rr in resultRecords)
        {
            var scheduleId = rr.ExamScheduleId;
            if (scheduleId == null) continue;

            if (examScheduleId.HasValue && scheduleId.Value != examScheduleId.Value) continue;

            var subjects = GetMarksheetSubjects(examRegistrations, scheduleId.Value, gradePointMap);

            marksheets.Add(new MarksheetViewModel
            {
                RegistrationNumber = rr.RegistrationNumber,
                StudentName = rr.StudentName,
                Program = rr.Program?.ProgramName,
                Faculty = rr.Program?.Faculty?.Name,
                ExamSchedule = rr.ExamSchedule?.ExamScheduleName,
                Semester = rr.ExamSchedule?.SemesterInstance?.Semester?.Name,
                Level = rr.ExamSchedule?.Level?.LevelName,
                ExamType = rr.ExamType?.Name,
                AcademicYear = rr.AcademicYear?.AcademicYearName,
                College = registration.College?.Name,
                TotalGpa = rr.Gpa,
                Result = rr.Result,
                TheoryGrade = rr.TheoryObtainedGrade,
                PracticalGrade = rr.PracticalObtainedGrade,
                SymbolNumber = rr.SymbolNumber,
                ExamScheduleId = scheduleId.Value,
                Subjects = subjects
            });
        }

        foreach (var er in examRegistrations)
        {
            if (examScheduleId.HasValue && er.ExamScheduleId != examScheduleId.Value) continue;

            if (!marksheets.Any(m => m.ExamScheduleId == er.ExamScheduleId))
            {
                var subjects = GetMarksheetSubjects(examRegistrations, er.ExamScheduleId, gradePointMap);
                var computedResult = !subjects.Any() ? "Pending"
                    : subjects.Any(s => s.Status == "Fail") ? "Fail"
                    : subjects.All(s => s.Status == "Pass") ? "Pass"
                    : "Pending";
                var totalCredits = subjects.Sum(s => s.CreditHours ?? 0f);
                var totalGradePoints = subjects.Sum(s => s.GradePoint ?? 0m);
                var gpa = totalCredits > 0 ? (totalGradePoints / (decimal)totalCredits) : (decimal?)null;
                marksheets.Add(new MarksheetViewModel
                {
                    RegistrationNumber = registration.RegistrationNumber,
                    StudentName = registration.FirstName.GetFullName(registration.MiddleName, registration.LastName),
                    Program = er.ExamSchedule?.Program?.ProgramName,
                    Faculty = er.ExamSchedule?.Program?.Faculty?.Name,
                    AcademicYear = er.ExamSchedule?.SemesterInstance?.AcademicYear?.AcademicYearName,
                    College = registration.College?.Name,
                    ExamSchedule = er.ExamSchedule?.ExamScheduleName,
                    Semester = er.ExamSchedule?.SemesterInstance?.Semester?.Name,
                    Level = er.ExamSchedule?.Level?.LevelName,
                    ExamType = er.ExamSchedule?.ExamType?.Name,
                    ExamScheduleId = er.ExamScheduleId,
                    SymbolNumber = MarksheetSymbolNumber(er),
                    Result = computedResult,
                    TotalGpa = gpa?.ToString("0.00"),
                    Subjects = subjects
                });
            }
        }

        var sorted = marksheets.OrderByDescending(m => m.ExamScheduleId).ToList();

        ViewBag.StudentRegistration = registration;

        return View("Marksheet", sorted);
    }

    private static string? MarksheetSymbolNumber(ExamRegistration? er)
        => !string.IsNullOrEmpty(er?.ExamRollNumber) ? er.ExamRollNumber : er?.SymbolNumber;

    [RequirePermission(Permissions.StudentPortalMarksheet)]
    public async Task<IActionResult> Marksheet()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);

        // Show all marksheets for logged-in student
        if (registration?.RegistrationNumber == null)
        {
            return View(new List<MarksheetViewModel>());
        }

        var allResultRecords = await dashboardService.GetResultRecordsAsync(registration.RegistrationNumber);
        var allExamRegistrations = await dashboardService.GetStudentExamRegistrationsAsync(user.Id);
        var gradePointMap = await GetGradePointMapAsync(registration.ProgramId);

        var allMarksheets = new List<MarksheetViewModel>();

        foreach (var rr in allResultRecords)
        {
            var scheduleId = rr.ExamScheduleId;
            if (scheduleId == null) continue;

            var subjects = GetMarksheetSubjects(allExamRegistrations, scheduleId.Value, gradePointMap);

            allMarksheets.Add(new MarksheetViewModel
            {
                RegistrationNumber = rr.RegistrationNumber,
                StudentName = rr.StudentName,
                Program = rr.Program?.ProgramName,
                Faculty = rr.Program?.Faculty?.Name,
                ExamSchedule = rr.ExamSchedule?.ExamScheduleName,
                Semester = rr.ExamSchedule?.SemesterInstance?.Semester?.Name,
                SemesterId = rr.ExamSchedule?.SemesterInstance?.Semester?.Id,
                SemesterYear = rr.ExamSchedule?.SemesterInstance?.Semester?.Number ?? 0,
                SemesterNumber = rr.ExamSchedule?.SemesterInstance?.Semester?.Number ?? 0,
                Level = rr.ExamSchedule?.Level?.LevelName,
                ExamType = rr.ExamType?.Name,
                AcademicYear = rr.AcademicYear?.AcademicYearName,
                College = registration.College?.Name,
                TotalGpa = rr.Gpa,
                Result = rr.Result,
                TheoryGrade = rr.TheoryObtainedGrade,
                PracticalGrade = rr.PracticalObtainedGrade,
                SymbolNumber = rr.SymbolNumber,
                ExamScheduleId = scheduleId.Value,
                Subjects = subjects
            });
        }

        foreach (var er in allExamRegistrations)
        {
            if (!allMarksheets.Any(m => m.ExamScheduleId == er.ExamScheduleId))
            {
                var subjects = GetMarksheetSubjects(allExamRegistrations, er.ExamScheduleId, gradePointMap);
                var computedResult = !subjects.Any() ? "Pending"
                    : subjects.Any(s => s.Status == "Fail") ? "Fail"
                    : subjects.All(s => s.Status == "Pass") ? "Pass"
                    : "Pending";
                var totalCredits = subjects.Sum(s => s.CreditHours ?? 0f);
                var totalGradePoints = subjects.Sum(s => s.GradePoint ?? 0m);
                var gpa = totalCredits > 0 ? (totalGradePoints / (decimal)totalCredits) : (decimal?)null;
                allMarksheets.Add(new MarksheetViewModel
                {
                    RegistrationNumber = registration.RegistrationNumber,
                    StudentName = registration.FirstName.GetFullName(registration.MiddleName, registration.LastName),
                    Program = er.ExamSchedule?.Program?.ProgramName,
                    Faculty = er.ExamSchedule?.Program?.Faculty?.Name,
                    AcademicYear = er.ExamSchedule?.SemesterInstance?.AcademicYear?.AcademicYearName,
                    College = registration.College?.Name,
                    ExamSchedule = er.ExamSchedule?.ExamScheduleName,
                    Semester = er.ExamSchedule?.SemesterInstance?.Semester?.Name,
                    SemesterId = er.ExamSchedule?.SemesterInstance?.Semester?.Id,
                    SemesterYear = er.ExamSchedule?.SemesterInstance?.Semester?.Number ?? 0,
                    SemesterNumber = er.ExamSchedule?.SemesterInstance?.Semester?.Number ?? 0,
                    Level = er.ExamSchedule?.Level?.LevelName,
                    ExamType = er.ExamSchedule?.ExamType?.Name,
                    ExamScheduleId = er.ExamScheduleId,
                    SymbolNumber = MarksheetSymbolNumber(er),
                    Result = computedResult,
                    TotalGpa = gpa?.ToString("0.00"),
                    Subjects = subjects
                });
            }
        }

        var sorted = allMarksheets
            .OrderBy(m => m.SemesterYear)
            .ThenBy(m => m.SemesterNumber)
            .ThenBy(m => m.ExamScheduleId)
            .ToList();

        ViewBag.StudentRegistration = registration;

        return View(sorted);
    }

    [RequirePermission(Permissions.RetotalingView)]
    public async Task<IActionResult> RetotalRequests()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null)
            return View(new List<RetotalRequest>());

        var requests = await context.RetotalRequests
            .AsNoTracking()
            .Where(r => r.StudentRegistrationId == registration.Id && r.IsActive)
            .Include(r => r.ExamSubjectResult)
                .ThenInclude(esr => esr!.SubjectOffering)
                    .ThenInclude(so => so!.SubjectCatalog)
            .Include(r => r.ExamRegistration)
            .OrderByDescending(r => r.RequestedDate)
            .ToListAsync();

        var schedules = await dashboardService.GetExamSchedulesByIdsAsync(
            requests.Where(r => r.ExamRegistration != null).Select(r => r.ExamRegistration!.ExamScheduleId));
        foreach (var request in requests)
        {
            if (request.ExamRegistration != null)
                request.ExamRegistration.ExamSchedule = schedules.FirstOrDefault(s => s.Id == request.ExamRegistration.ExamScheduleId);
        }

        return View(requests);
    }

    [RequirePermission(Permissions.RetotalingView)]
    public async Task<IActionResult> RequestRetotal(int? examSubjectResultId)
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null) return RedirectToAction(nameof(Profile));

        if (examSubjectResultId.HasValue)
        {
            // Only one of the student's own published results; any other id is not found.
            var result = await dashboardService.GetOwnPublishedSubjectResultAsync(user.Id, examSubjectResultId.Value);
            if (result == null) return NotFound();

            ViewBag.SubjectName = result.SubjectOffering?.SubjectCatalog?.SubjectName;
            ViewBag.OriginalGrade = result.GradeLetter;
            ViewBag.OriginalMarks = result.ObtainedMarks;

            if (result.ExamRegistration != null)
            {
                var schedule = await dashboardService.GetExamScheduleByIdAsync(result.ExamRegistration.ExamScheduleId);
                result.ExamRegistration.ExamSchedule = schedule;
            }

            ViewBag.ExamScheduleName = result.ExamRegistration?.ExamSchedule?.ExamScheduleName;
        }

        ViewBag.ExamSubjectResultId = examSubjectResultId;
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission(Permissions.RetotalingView)]
    public async Task<IActionResult> SubmitRetotalRequest(int examSubjectResultId, string? reason)
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var registration = await dashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null) return RedirectToAction(nameof(Profile));

        // A request can only be raised against the student's own published result. It
        // copies the grade and marks, so anyone else's result must not be accepted.
        var result = await dashboardService.GetOwnPublishedSubjectResultAsync(user.Id, examSubjectResultId);

        if (result == null) return NotFound();

        var existingRequest = await context.RetotalRequests
            .AnyAsync(r => r.ExamSubjectResultId == examSubjectResultId
                && r.StudentRegistrationId == registration.Id
                && r.IsActive
                && r.Status != RetotalStatus.Rejected);

        if (existingRequest)
        {
            TempData["ErrorMessage"] = "A pending retotal request already exists for this subject.";
            return RedirectToAction(nameof(RetotalRequests));
        }

        var retotalRequest = new RetotalRequest
        {
            ExamSubjectResultId = examSubjectResultId,
            StudentRegistrationId = registration.Id,
            ExamRegistrationId = result.ExamRegistrationId,
            RequestedDate = DateTime.UtcNow,
            Reason = reason,
            Status = RetotalStatus.Pending,
            OriginalGradeLetter = result.GradeLetter,
            OriginalObtainedMarks = result.ObtainedMarks,
            FeeAmount = 500,
            FeePaid = false,
            IsActive = true
        };

        context.RetotalRequests.Add(retotalRequest);
        await context.SaveChangesAsync();

        TempData["SuccessMessage"] = "Retotal request submitted successfully. Please pay the fee to proceed.";
        return RedirectToAction(nameof(RetotalRequests));
    }

    private static List<MarksheetSubjectViewModel> GetMarksheetSubjects(
        List<ExamRegistration> examRegistrations,
        int examScheduleId,
        IReadOnlyDictionary<string, decimal> gradePointByLetter)
    {
        var results = examRegistrations
            .Where(er => er.ExamScheduleId == examScheduleId)
            .SelectMany(er => er.ExamSubjectResults ?? Enumerable.Empty<ExamSubjectResult>())
            .Where(esr => esr.IsActive)
            .GroupBy(esr => esr.SubjectOfferingId)
            .Select(g => g.OrderByDescending(esr => esr.Id).First())
            .ToList();

        if (results.Count == 0) return new();

        return results
            .Select(esr =>
            {
                var gradeLetter = esr.GradeLetter?.Trim().ToUpperInvariant();
                var isFailed = gradeLetter is "F" or "NG";
                var isSubmitted = esr.IsSubmitted;
                var hasGrade = !string.IsNullOrEmpty(gradeLetter);

                var creditHours = esr.SubjectOffering?.SubjectCatalog?.CreditHours;
                var gradeValue = hasGrade && gradePointByLetter.TryGetValue(gradeLetter!, out var gradeValueRaw)
                    ? gradeValueRaw
                    : (decimal?)null;
                var gradePoint = gradeValue.HasValue
                    ? (creditHours.HasValue ? gradeValue.Value * creditHours.Value : gradeValue.Value)
                    : (decimal?)null;

                var theoryLetter = esr.GradeLetterTheory?.Trim().ToUpperInvariant();
                var practicalLetter = esr.GradeLetterPractical?.Trim().ToUpperInvariant();
                var theoryGv = !string.IsNullOrEmpty(theoryLetter) && gradePointByLetter.TryGetValue(theoryLetter, out var tv) ? tv : (decimal?)null;
                var practicalGv = !string.IsNullOrEmpty(practicalLetter) && gradePointByLetter.TryGetValue(practicalLetter, out var pv) ? pv : (decimal?)null;

                return new MarksheetSubjectViewModel
                {
                    ExamSubjectResultId = esr.Id,
                    SubjectName = esr.SubjectOffering?.SubjectCatalog?.SubjectName,
                    SubjectCode = esr.SubjectOffering?.SubjectCatalog?.SubjectCode,
                    CreditHours = creditHours,
                    TheoryMarks = esr.ObtainedMarksTheory,
                    PracticalMarks = esr.ObtainedMarksPractical,
                    InternalMarks = esr.ObtainedMarksTheoryInternal,
                    TotalMarks = esr.ObtainedMarks,
                    Grade = gradeLetter,
                    GradeValue = gradeValue,
                    GradePoint = gradePoint,
                    TheoryGrade = theoryLetter,
                    TheoryGradePoint = theoryGv,
                    PracticalGrade = practicalLetter,
                    PracticalGradePoint = practicalGv,
                    IsPassed = hasGrade && !isFailed,
                    Status = !hasGrade ? "Pending"
                        : isSubmitted && isFailed ? "Fail"
                        : isSubmitted && !isFailed ? "Pass"
                        : "Pending"
                };
            })
            .OrderBy(s => s.SubjectName)
            .ToList();
    }

    private async Task<Dictionary<string, decimal>> GetGradePointMapAsync(int? programId)
    {
        var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        if (programId.HasValue)
        {
            var scheme = gradeCalculationService.ResolveSchemeForProgram(programId.Value);

            if (scheme?.GradeDefinitions != null)
            {
                foreach (var gd in scheme.GradeDefinitions.OrderBy(gd => gd.DisplayOrder))
                {
                    var letter = gd.GradeLetter?.Trim().ToUpperInvariant();
                    if (!string.IsNullOrEmpty(letter))
                    {
                        map.TryAdd(letter, gd.GradePoint);
                    }
                }
            }
        }

        foreach (var standard in StandardGradePoints)
        {
            map.TryAdd(standard.Key, standard.Value);
        }

        return map;
    }

    private static readonly IReadOnlyDictionary<string, decimal> StandardGradePoints = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
    {
        ["A+"] = 4.0m,
        ["A"] = 3.7m,
        ["B+"] = 3.3m,
        ["B"] = 3.0m,
        ["C+"] = 2.7m,
        ["C"] = 2.3m,
        ["D"] = 2.0m,
        ["F"] = 0.0m,
        ["NG"] = 0.0m
    };

    private static bool IsCompulsorySubjectTypeName(string? name, string? code)
    {
        var n = (name ?? string.Empty).Trim();
        var c = (code ?? string.Empty).Trim();
        return n.Equals("Compulsory", StringComparison.OrdinalIgnoreCase)
            || n.Equals("Comp", StringComparison.OrdinalIgnoreCase)
            || c.Equals("COMP", StringComparison.OrdinalIgnoreCase)
            || c.Equals("C", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Compulsory", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsScheduleDeadlinePassed(ExamSchedule schedule)
    {
        var effectiveDate = schedule.ExtendedDate?.Date
            ?? schedule.EndDate?.ToDateTime(TimeOnly.MinValue).Date;

        return effectiveDate.HasValue && DateTime.Now.Date > effectiveDate.Value;
    }
}
