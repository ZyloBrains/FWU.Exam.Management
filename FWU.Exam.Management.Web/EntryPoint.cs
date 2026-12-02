using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Services;
using FWU.Exam.Management.Infrastructure.Services.Permissions;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Web.Data.Seeders;
using FWU.Exam.Management.Web.Helpers;
using FWU.Exam.Management.Web.Authorization;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.EntityFrameworkCore;
using FWU.Exam.Management.Infrastructure.Interceptor;
using FWU.Exam.Management.Infrastructure.Data.Models;
using FWU.Exam.Management.Web.Middleware;
using FWU.Exam.Management.Web.Identity;

using System.IO.Compression;
using Serilog;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using QuestPDF.Infrastructure;

public partial class EntryPoint
{
    private static async Task Main(string[] args)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        Log.Logger = new LoggerConfiguration()
            .WriteTo.Console()
            .WriteTo.File("logs/log-.txt", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30)
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", Serilog.Events.LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .CreateLogger();

        var builder = WebApplication.CreateBuilder(args);

        builder.Host.UseSerilog();

        builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedFor;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        // Add services to the container.
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<IAuditUserProvider, HttpContextAuditUserProvider>();
        builder.Services.AddScoped<ITenantContext, TenantContext>();
        builder.Services.AddScoped<IUserContext, UserContext>();
        builder.Services.AddScoped<AuditableSaveChangesInterceptor>();
        builder.Services.AddScoped<TenantSaveChangesInterceptor>();
        builder.Services.AddScoped<AuditLogInterceptor>();

        var defaultConnection = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

        // Database:CommandTimeoutSeconds - how long one command may run (default 120).
        // Database:RetryOnTransientFaults - retry Azure SQL's transient faults (default on).
        var commandTimeoutSeconds = builder.Configuration.GetValue<int?>("Database:CommandTimeoutSeconds") is > 0 and var seconds
            ? seconds
            : 120;
        var retryOnTransientFaults = builder.Configuration.GetValue<bool?>("Database:RetryOnTransientFaults") ?? true;

        builder.Services.AddDbContext<AppDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(defaultConnection, sql =>
            {
                sql.CommandTimeout(commandTimeoutSeconds);
                if (retryOnTransientFaults)
                    sql.ExecutionStrategy(dependencies => new FWU.Exam.Management.Infrastructure.Data.TransactionAwareRetryStrategy(dependencies));
            });
            options.AddInterceptors(serviceProvider.GetRequiredService<AuditableSaveChangesInterceptor>());
            options.AddInterceptors(serviceProvider.GetRequiredService<TenantSaveChangesInterceptor>());
            options.AddInterceptors(serviceProvider.GetRequiredService<AuditLogInterceptor>());
        });

        builder.Services.AddDefaultIdentity<AppUser>(options =>
        {
            options.SignIn.RequireConfirmedAccount = true;
            options.Password.RequireLowercase = true;
            options.Password.RequireUppercase = true;
            options.Password.RequireDigit = true;
            options.Password.RequireNonAlphanumeric = true;
            options.Password.RequiredLength = 8;
            options.Password.RequiredUniqueChars = 1;
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        })
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddUserManager<AccountLockoutUserManager>();

        var isDevelopment = builder.Environment.IsDevelopment();

        if (!isDevelopment)
        {
            builder.Services.Configure<HstsOptions>(options =>
            {
                options.MaxAge = TimeSpan.FromDays(365);
                // Do not include subdomains until every subdomain is confirmed HTTPS.
                options.IncludeSubDomains = false;
                options.Preload = false;
            });
        }

        builder.Services.ConfigureApplicationCookie(options =>
        {
            // Explicit path is required: tenant routes set Request.PathBase, and
            // without this SignOut deletes the cookie at /tenant/{code} while
            // login sets it at /, leaving the session authenticated after logout.
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = isDevelopment ? CookieSecurePolicy.None : CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = TimeSpan.FromDays(14);
            options.SlidingExpiration = true;

            options.Events = new Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationEvents
            {
                OnRedirectToLogin = async ctx =>
                {
                    if (IsAjaxRequest(ctx.HttpContext.Request))
                    {
                        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        ctx.Response.ContentType = "application/json";
                        await ctx.Response.WriteAsJsonAsync(new { error = "Authentication required." });
                        return;
                    }

                    var currentPath = ctx.Request.Path.Value ?? "";
                    if (currentPath.StartsWith("/Identity/Account/Login", StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }

                    var returnUrl = ctx.HttpContext.Items["OriginalPath"] as string ?? ctx.Request.Path;
                    ctx.Response.Redirect($"/Identity/Account/Login?ReturnUrl={Uri.EscapeDataString(returnUrl!)}");
                },
                OnRedirectToAccessDenied = async ctx =>
                {
                    if (IsAjaxRequest(ctx.HttpContext.Request))
                    {
                        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                        ctx.Response.ContentType = "application/json";
                        await ctx.Response.WriteAsJsonAsync(new { error = "Access denied. You do not have permission to perform this action." });
                        return;
                    }

                    var currentPath = ctx.Request.Path.Value ?? "";
                    if (currentPath.StartsWith("/Identity/Account/AccessDenied", StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }

                    var returnUrl = ctx.HttpContext.Items["OriginalPath"] as string ?? ctx.Request.Path;
                    ctx.Response.Redirect($"/Identity/Account/AccessDenied?ReturnUrl={Uri.EscapeDataString(returnUrl!)}");
                }
            };
        });

        builder.Services.AddControllersWithViews();

        // The bulk subject-offerings form posts one field set per subject. Large
        // curricula can exceed the default 1,024 form-value limit, which makes
        // Kestrel reject the whole POST with a bare 400 before the action runs.
        builder.Services.Configure<FormOptions>(options =>
        {
            options.ValueCountLimit = 10_000;
        });

        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(c =>
        {
            c.SwaggerDoc("v1", new Microsoft.OpenApi.OpenApiInfo
            {
                Title = "FWU Examination Management API",
                Version = "v1",
                Description = "API for FWU Examination Management System"
            });
        });

        builder.Services.AddAntiforgery(options =>
        {
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = isDevelopment ? CookieSecurePolicy.None : CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
        });

        builder.Services.Configure<CookieTempDataProviderOptions>(options =>
        {
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = isDevelopment ? CookieSecurePolicy.None : CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
        });

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.OnRejected = async (rejected, cancellationToken) =>
            {
                var message = "Too many attempts. Please try again later.";
                if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    var retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
                    rejected.HttpContext.Response.Headers.RetryAfter =
                        retryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    message = $"Too many attempts. Please try again in {retryAfterSeconds} seconds.";
                }

                rejected.HttpContext.Response.ContentType = "text/plain; charset=utf-8";
                await rejected.HttpContext.Response.WriteAsync(message, cancellationToken);
            };

            options.AddPolicy("login", context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    AccountActionRateLimitKey.Build(context),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

            // Entrance applicants prove a payment with a short code plus name and phone.
            // Limit guesses per client; several applicants can share one address.
            options.AddPolicy("entrance-verify", context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    $"entrance-verify:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 20,
                        Window = TimeSpan.FromMinutes(5),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

            options.AddPolicy("account-recovery", context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    AccountActionRateLimitKey.Build(context),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 3,
                        Window = TimeSpan.FromMinutes(15),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

            options.AddPolicy("password-reset", context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    AccountActionRateLimitKey.Build(context),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 5,
                        Window = TimeSpan.FromMinutes(15),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));
        });

        // Private by default: an endpoint with no authorization attribute requires a
        // signed-in user. Anything public must say so with [AllowAnonymous] or be
        // listed in the Identity page conventions below.
        builder.Services.AddAuthorization(options =>
            options.FallbackPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build());
        builder.Services.Configure<Microsoft.AspNetCore.Mvc.RazorPages.RazorPagesOptions>(options =>
        {
            // Sign-in and account-recovery pages are used before the user has a session.
            // Listed here so pages served by the Identity UI library are covered as well
            // as the ones overridden in Areas/Identity.
            string[] publicIdentityPages =
            [
                "/Account/Login", "/Account/LoginWith2fa", "/Account/LoginWithRecoveryCode",
                "/Account/Lockout", "/Account/AccessDenied", "/Account/ExternalLogin",
                "/Account/ForgotPassword", "/Account/ForgotPasswordConfirmation",
                "/Account/ResetPassword", "/Account/ResetPasswordConfirmation",
                "/Account/ConfirmEmail", "/Account/ConfirmEmailChange",
                "/Account/ResendEmailConfirmation", "/Error"
            ];
            foreach (var page in publicIdentityPages)
                options.Conventions.AllowAnonymousToAreaPage("Identity", page);
        });
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        builder.Services.AddScoped<IAuthorizationHandler, PermissionHandler>();
        builder.Services.AddScoped<ISemesterEnrollmentService, SemesterEnrollmentService>();
        builder.Services.AddHostedService<SemesterPromotionBackgroundService>();
        builder.Services.AddScoped<IPaymentReconciliationService, PaymentReconciliationService>();
        builder.Services.AddHostedService<PaymentReconciliationBackgroundService>();
        builder.Services.AddScoped<ISmtpConfigurationService, SmtpConfigurationService>();
        builder.Services.AddScoped<IEmailService, EmailService>();
        builder.Services.AddScoped<ISmsConfigurationService, SmsConfigurationService>();
        builder.Services.AddHttpClient<ISmsService, SmsService>();
        builder.Services.AddScoped<IGumpNowEmailConfigurationService, GumpNowEmailConfigurationService>();
        builder.Services.AddHttpClient<IGumpNowEmailService, GumpNowEmailService>();
        builder.Services.AddScoped<INotificationTemplateService, NotificationTemplateService>();
        builder.Services.AddScoped<INotificationService, NotificationService>();

        builder.Services.AddScoped<IBoardService, BoardService>();
        builder.Services.AddScoped<ICollegeProgramService, CollegeProgramService>();
        builder.Services.AddScoped<IAcademicYearService, AcademicYearService>();
        builder.Services.AddScoped<ICollegeService, CollegeService>();
        builder.Services.AddScoped<IFacultyService, FacultyService>();
        builder.Services.AddScoped<IDashboardService, DashboardService>();
        builder.Services.AddScoped<IStudentRegistrationService, StudentRegistrationService>();
        builder.Services.AddScoped<IExamScheduleService, ExamScheduleService>();
        builder.Services.AddScoped<IProgramService, ProgramService>();
        builder.Services.AddScoped<ILevelService, LevelService>();
        builder.Services.AddScoped<IGenderService, GenderService>();
        builder.Services.AddScoped<IEthnicityService, EthnicityService>();
        builder.Services.AddScoped<INoticeService, NoticeService>();
        builder.Services.AddScoped<ICollegeTypeService, CollegeTypeService>();
        builder.Services.AddScoped<ISubjectTypeService, SubjectTypeService>();
        builder.Services.AddScoped<IExamTypeService, ExamTypeService>();
        builder.Services.AddScoped<IDistrictService, DistrictService>();
        builder.Services.AddScoped<IProvinceService, ProvinceService>();
        builder.Services.AddScoped<ILocalLevelService, LocalLevelService>();
        builder.Services.AddScoped<IEntranceExamApplicationService, EntranceExamApplicationService>();
        builder.Services.AddScoped<IFileUploadHelper, FileUploadHelper>();
        builder.Services.AddSingleton<IEntranceVoucherAccess, EntranceVoucherAccess>();
        builder.Services.AddSingleton<Ganss.Xss.IHtmlSanitizer>(_ => NoticeHtml.CreateSanitizer());
        builder.Services.AddScoped<IFacultyResolver, FacultyResolver>();
        builder.Services.AddScoped<ISubjectCatalogService, SubjectCatalogService>();
        builder.Services.AddScoped<ISubjectOfferingService, SubjectOfferingService>();
        builder.Services.AddScoped<ICurriculumVersionService, CurriculumVersionService>();
        builder.Services.AddScoped<IStudentCategoryService, StudentCategoryService>();
        builder.Services.AddScoped<ISemesterService, SemesterService>();
        builder.Services.AddScoped<IBankService, BankService>();
        builder.Services.AddScoped<IPaymentTypeService, PaymentTypeService>();
        builder.Services.AddScoped<IBillTitleService, BillTitleService>();
        builder.Services.AddScoped<IStudentDashboardService, StudentDashboardService>();
        builder.Services.AddScoped<IESewaService, ESewaService>();
        builder.Services.AddHttpClient<IESewaService, ESewaService>();
        builder.Services.AddHttpClient<IKhaltiService, KhaltiService>();
        builder.Services.AddScoped<IPaymentStateTokenService, PaymentStateTokenService>();
        builder.Services.AddScoped<IKhaltiLookupVerificationService, KhaltiLookupVerificationService>();
        builder.Services.AddScoped<IESewaVerificationService, ESewaVerificationService>();
        builder.Services.AddScoped<IStudentAdmissionService, StudentAdmissionService>();
        builder.Services.AddScoped<ICountryService, CountryService>();
        builder.Services.AddScoped<IPermissionService, PermissionService>();
        builder.Services.AddMemoryCache();
        builder.Services.AddDistributedMemoryCache();
        builder.Services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
        });
        builder.Services.Configure<BrotliCompressionProviderOptions>(options =>
            options.Level = CompressionLevel.Fastest);
        builder.Services.Configure<GzipCompressionProviderOptions>(options =>
            options.Level = CompressionLevel.SmallestSize);
        builder.Services.AddSession(options =>
        {
            options.IdleTimeout = TimeSpan.FromMinutes(30);
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = isDevelopment ? CookieSecurePolicy.None : CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
        });
        builder.Services.AddScoped<IGradingSchemeService, GradingSchemeService>();
        builder.Services.AddScoped<IExamRegistrationService, ExamRegistrationService>();
        builder.Services.AddScoped<IExamSubjectResultService, ExamSubjectResultService>();
        builder.Services.AddScoped<IResultRecordService, ResultRecordService>();
        builder.Services.AddScoped<IExamCenterService, ExamCenterService>();
        builder.Services.AddScoped<IAdmitCardService, AdmitCardService>();
        builder.Services.AddScoped<IExamCenterDistributionService, ExamCenterDistributionService>();
        builder.Services.AddScoped<ISymbolNumberService, SymbolNumberService>();
        builder.Services.AddScoped<IRetotalRequestService, RetotalRequestService>();
        builder.Services.AddScoped<ICollegeAdminMarksService, CollegeAdminMarksService>();
        builder.Services.AddScoped<ITheoryMarksService, TheoryMarksService>();
        builder.Services.AddScoped<IPracticalMarksService, PracticalMarksService>();
        builder.Services.AddScoped<ICollegeAdminSubjectAssignmentService, CollegeAdminSubjectAssignmentService>();
        builder.Services.AddScoped<IGradeCalculationService, GradeCalculationService>();
        builder.Services.AddScoped<IPublishResultsService, PublishResultsService>();
        builder.Services.AddScoped<IAuditLogService, AuditLogService>();
        builder.Services.AddScoped<IAuditLogWriter, AuditLogWriter>();
        builder.Services.AddScoped<IExamRollNumberService, ExamRollNumberService>();
        builder.Services.AddScoped<IBackupRestoreService, BackupRestoreService>();
        builder.Services.AddScoped<IBulkUserCreationService, BulkUserCreationService>();
        builder.Services.AddScoped<IPaymentVerificationService, PaymentVerificationService>();
        builder.Services.AddScoped<ISubjectTriplicateService, SubjectTriplicateService>();
        builder.Services.AddScoped<IAttendanceSheetService, AttendanceSheetService>();
        var app = builder.Build();

        if (app.Environment.IsDevelopment())
        {
            var services = app.Services;

            await RunSeederAsync(services, ReferenceDataSeeder.SeedTenantsAsync);
            await RunSeederAsync(services, UserSeeder.SeedRolesAsync);
            await RunSeederAsync(services, PermissionSeeder.SeedAllAsync);
            await RunSeederAsync(services, LocationSeeder.SeedLocationDataAsync);
            await RunSeederAsync(services, ReferenceDataSeeder.SeedReferenceDataAsync);
            await RunSeederAsync(services, ReferenceDataSeeder.SeedCollegeTypesAsync);
            await RunSeederAsync(services, AcademicYearSeeder.SeedAcademicYearsAsync);
            await RunSeederAsync(services, FacultySeeder.SeedFacultiesAsync);
            await RunSeederAsync(services, ProgramSeeder.SeedProgramsAsync);
            await RunSeederAsync(services, SemesterSeeder.SeedSemestersAsync);
            await RunSeederAsync(services, SemesterSeeder.SeedProgramSemestersAsync);
            await RunSeederAsync(services, SemesterSeeder.SeedSemesterInstancesAsync);
            await RunSeederAsync(services, CollegeSeeder.SeedCollegesAsync);
            await RunSeederAsync(services, CollegeProgramSeeder.SeedCollegeProgramsAsync);
            await RunSeederAsync(services, GradeGroupSeeder.SeedGradeGroupsAsync);
            await RunSeederAsync(services, GradingSeeder.SeedGradingDataAsync);
            await RunSeederAsync(services, ReferenceDataSeeder.SeedPaymentTypesAsync);
            await RunSeederAsync(services, ReferenceDataSeeder.SeedESewaConfigurationAsync);
            await RunSeederAsync(services, ReferenceDataSeeder.SeedKhaltiConfigurationAsync);
            await RunSeederAsync(services, ReferenceDataSeeder.SeedConnectIPSConfigurationAsync);
            await RunSeederAsync(services, ReferenceDataSeeder.SeedSmsConfigurationAsync);
            await RunSeederAsync(services, ReferenceDataSeeder.SeedNotificationTemplatesAsync);
            await RunSeederAsync(services, UserSeeder.SeedUsersAsync);
        }

        EmailTemplateHelper.LogoUrl = builder.Configuration["EmailSettings:LogoUrl"];
        EmailTemplateHelper.SiteUrl = builder.Configuration["EmailSettings:SiteUrl"];

        // Configure the HTTP request pipeline.
        app.UseForwardedHeaders();

        if (app.Environment.IsDevelopment())
        {
            app.UseMigrationsEndPoint();
            app.UseSwagger();
            app.UseSwaggerUI();
        }
        else
        {
            app.UseExceptionHandler("/Home/Error");
            app.UseHsts();
        }

        app.UseMiddleware<SecurityHeadersMiddleware>();

        app.UseMiddleware<TenantResolutionMiddleware>();

        app.UseResponseCompression();
        app.UseStaticFiles();

        app.UseRouting();

        // Must run after routing so [EnableRateLimiting] endpoint metadata is visible.
        app.UseRateLimiter();

        app.UseAuthentication();

        // Rejects URL/cookie tenant switches after the user principal is known.
        app.UseMiddleware<TenantAuthorizationMiddleware>();

        app.UseFacultyResolution();

        app.UseAuthorization();
        app.UseSession();

        app.UseMiddleware<UserContextMiddleware>();

        // Fingerprinted CSS/JS are endpoints too; the login page needs them before sign-in.
        app.MapStaticAssets().AllowAnonymous();

        app.MapControllerRoute(
            name: "areas",
            pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}")
            .WithStaticAssets();

        app.MapControllerRoute(
            name: "default",
            pattern: "{controller=Home}/{action=Index}/{id?}")
            .WithStaticAssets();

        app.MapRazorPages();

        app.Run();
    }

    private static async Task RunSeederAsync(IServiceProvider appServices, Func<IServiceProvider, Task> seeder)
    {
        using var scope = appServices.CreateScope();
        var serviceProvider = scope.ServiceProvider;

        var tenantContext = serviceProvider.GetRequiredService<ITenantContext>();
        tenantContext.SetTenant(1, "OCE", TenantType.Central);

        await seeder(serviceProvider);
    }

    private static bool IsAjaxRequest(HttpRequest request)
    {
        return string.Equals(request.Headers["X-Requested-With"], "XMLHttpRequest",
            StringComparison.OrdinalIgnoreCase)
            || string.Equals(request.ContentType, "application/json", StringComparison.OrdinalIgnoreCase);
    }

}
