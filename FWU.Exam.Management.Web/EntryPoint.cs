using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Services;
using FWU.Exam.Management.Infrastructure.Services.Permissions;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Application.DTOs;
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
    // Readiness audit (PERF-11): longest wait for the SMS, email and payment gateways before
    // the call is given up.
    private static readonly TimeSpan OutboundHttpTimeout = TimeSpan.FromSeconds(30);

    private static async Task Main(string[] args)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        Log.Logger = new LoggerConfiguration()
            .WriteTo.Console()
            .WriteTo.File("logs/log-.txt", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30)
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
            // Keep the startup lines ("Now listening on: ...", "Application started"); dotnet watch
            // and the VS Code serverReadyAction wait for them before opening the browser.
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", Serilog.Events.LogEventLevel.Information)
            .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", Serilog.Events.LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .CreateLogger();

        var builder = WebApplication.CreateBuilder(args);

        // Maintenance runs (--legacy-result-compare) may name another database on the command line.
        var connectionOverride = ArgumentValue(args, "--connection");
        if (!string.IsNullOrWhiteSpace(connectionOverride))
            builder.Configuration["ConnectionStrings:DefaultConnection"] = connectionOverride;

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

        // The sign-in cookie, and the checks that end or refresh a session when its
        // account is disabled, deleted, demoted or has its password reset.
        builder.Services.AddSignInSessionChecks(builder.Configuration, isDevelopment);

        builder.Services.AddControllersWithViews(options =>
            // A list opened with page 0 (the "Previous" link on page one) must not fail.
            options.Filters.Add<PagingArgumentsFilter>());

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

            options.AddPolicy("login", context => !AccountActionRateLimitKey.Counts(context.Request.Method)
                ? RateLimitPartition.GetNoLimiter("page-view")
                : RateLimitPartition.GetFixedWindowLimiter(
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

            options.AddPolicy("account-recovery", context => !AccountActionRateLimitKey.Counts(context.Request.Method)
                ? RateLimitPartition.GetNoLimiter("page-view")
                : RateLimitPartition.GetFixedWindowLimiter(
                    AccountActionRateLimitKey.Build(context),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 3,
                        Window = TimeSpan.FromMinutes(15),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

            options.AddPolicy("password-reset", context => !AccountActionRateLimitKey.Counts(context.Request.Method)
                ? RateLimitPartition.GetNoLimiter("page-view")
                : RateLimitPartition.GetFixedWindowLimiter(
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
        // Readiness audit (OPS-3): /healthz/live and /healthz/ready (mapped below, ahead of the
        // tenant and sign-in middleware).
        builder.Services.AddHealthChecks()
            .AddCheck<FWU.Exam.Management.Web.Health.DatabaseHealthCheck>("database", tags: ["ready"]);

        builder.Services.AddScoped<ISemesterEnrollmentService, SemesterEnrollmentService>();
        builder.Services.AddHostedService<SemesterPromotionBackgroundService>();
        builder.Services.AddScoped<IPaymentReconciliationService, PaymentReconciliationService>();
        builder.Services.AddHostedService<PaymentReconciliationBackgroundService>();
        builder.Services.AddScoped<ISmtpConfigurationService, SmtpConfigurationService>();
        builder.Services.AddScoped<IEmailService, EmailService>();
        builder.Services.AddScoped<ISmsConfigurationService, SmsConfigurationService>();
        // Readiness audit (PERF-11): outbound calls get a bounded wait. The HttpClient default
        // is 100 seconds, which a slow gateway turns into a request held for that long
        // (twice, on a retry).
        builder.Services.AddHttpClient<ISmsService, SmsService>(client => client.Timeout = OutboundHttpTimeout);
        builder.Services.AddScoped<IGumpNowEmailConfigurationService, GumpNowEmailConfigurationService>();
        builder.Services.AddHttpClient<IGumpNowEmailService, GumpNowEmailService>(client => client.Timeout = OutboundHttpTimeout);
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
        // Readiness audit (PERF-5): the cached page-header lookup that _Layout.cshtml uses.
        builder.Services.AddScoped<ILayoutHeaderProvider, LayoutHeaderProvider>();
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
        // Readiness audit (PERF-11): the same limit for the two payment gateways. The line
        // AddScoped<IESewaService, ESewaService>() that stood here was removed: the
        // typed-client registration below came after it and already took its place.
        builder.Services.AddHttpClient<IESewaService, ESewaService>(client => client.Timeout = OutboundHttpTimeout);
        builder.Services.AddHttpClient<IKhaltiService, KhaltiService>(client => client.Timeout = OutboundHttpTimeout);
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
        builder.Services.AddScoped<IExamResultImportService, ExamResultImportService>();
        builder.Services.AddScoped<ICollegeAdminSubjectAssignmentService, CollegeAdminSubjectAssignmentService>();
        builder.Services.AddScoped<IGradeCalculationService, GradeCalculationService>();
        builder.Services.AddScoped<IPublishResultsService, PublishResultsService>();
        builder.Services.AddScoped<ICertificateRegisterService, CertificateRegisterService>();
        builder.Services.AddScoped<IConvocationService, ConvocationService>();
        builder.Services.AddScoped<IMarksLedgerReportService, MarksLedgerReportService>();
        builder.Services.AddScoped<IResultSummaryReportService, ResultSummaryReportService>();
        builder.Services.AddScoped<ITenantSettingsService, TenantSettingsService>();
        builder.Services.AddScoped<IFeeResolver, FeeResolver>();
        builder.Services.AddScoped<IAuditLogService, AuditLogService>();
        builder.Services.AddScoped<IAuditLogWriter, AuditLogWriter>();
        builder.Services.AddScoped<IExamRollNumberService, ExamRollNumberService>();
        builder.Services.AddScoped<IBackupRestoreService, BackupRestoreService>();
        builder.Services.AddScoped<IBulkUserCreationService, BulkUserCreationService>();
        builder.Services.AddScoped<IPaymentVerificationService, PaymentVerificationService>();
        builder.Services.AddScoped<ISubjectTriplicateService, SubjectTriplicateService>();
        builder.Services.AddScoped<IAttendanceSheetService, AttendanceSheetService>();
        builder.Services.AddScoped<IDuplicateRecordsReportService, DuplicateRecordsReportService>();
        builder.Services.AddScoped<ILegacyResultComparisonService, LegacyResultComparisonService>();
        var app = builder.Build();

        // FWUEMIS import, Phase 5 step 4 and 5: compare the computed results of the legacy forms
        // with what FWUEMIS recorded and, with --publish-missing, publish the pairs that have no
        // result record. Runs before the seeders and never starts the web server.
        if (args.Contains("--legacy-result-compare", StringComparer.OrdinalIgnoreCase))
        {
            await RunLegacyResultCompareAsync(app.Services, args);
            return;
        }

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
            await RunSeederAsync(services, DivisionRuleSeeder.SeedDivisionRulesAsync);
            await RunSeederAsync(services, BillTitleSeeder.SeedBillTitlesAsync);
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

        // Readiness audit (OPS-3): health probes for the hosting platform, the deploy workflow
        // and uptime monitors.
        // They answer here, before the tenant, sign-in and rate-limit middleware, so a probe
        // is never redirected to the login page. The body is only "Healthy" or "Unhealthy".
        //   /healthz/live   the process is up; nothing else is checked
        //   /healthz/ready  the process can also reach its database
        app.UseHealthChecks("/healthz/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false });
        app.UseHealthChecks("/healthz/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

        app.UseMiddleware<TenantResolutionMiddleware>();

        app.UseResponseCompression();
        app.UseStaticFiles(new StaticFileOptions
        {
            // Site images and libraries only. Uploaded documents get no public caching.
            OnPrepareResponse = ctx =>
            {
                var path = ctx.Context.Request.Path;
                if (path.StartsWithSegments("/images") || path.StartsWithSegments("/lib"))
                    ctx.Context.Response.Headers.CacheControl = "public,max-age=86400";
                // Readiness audit: the site's own CSS and JS are linked with a content hash
                // (?v=...), so a changed file gets a new URL and the browser can keep the old
                // one for a year.
                else if ((path.StartsWithSegments("/css") || path.StartsWithSegments("/js"))
                         && ctx.Context.Request.Query.ContainsKey("v"))
                    ctx.Context.Response.Headers.CacheControl = "public,max-age=31536000,immutable";
            }
        });

        app.UseRouting();

        // Must run after routing so [EnableRateLimiting] endpoint metadata is visible.
        app.UseRateLimiter();

        app.UseAuthentication();

        // Rejects URL/cookie tenant switches after the user principal is known.
        app.UseMiddleware<TenantAuthorizationMiddleware>();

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

    /// <summary>The value after a named argument, or null.</summary>
    private static string? ArgumentValue(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return null;
    }

    /// <summary>
    /// Runs the legacy result comparison over every schedule and college that holds FWUEMIS
    /// forms, under the central office's tenant context (as the seeders run), and writes two
    /// CSV files under Plan/import-runs: the per-pair summaries and the per-form differences.
    /// The files name no student. --publish-missing also publishes the pairs without records;
    /// --published-by names the user recorded on them (default "fwuemis-import"); --limit N stops
    /// after the first N pairs (a smoke run); --connection names another database.
    /// </summary>
    private static async Task RunLegacyResultCompareAsync(IServiceProvider appServices, string[] args)
    {
        var publishMissing = args.Contains("--publish-missing", StringComparer.OrdinalIgnoreCase);
        var publishedBy = ArgumentValue(args, "--published-by") ?? "fwuemis-import";
        int? limit = int.TryParse(ArgumentValue(args, "--limit"), out var parsedLimit) && parsedLimit > 0 ? parsedLimit : null;

        using var scope = appServices.CreateScope();
        var serviceProvider = scope.ServiceProvider;
        var tenantContext = serviceProvider.GetRequiredService<ITenantContext>();
        tenantContext.SetTenant(1, "OCE", TenantType.Central);

        var service = serviceProvider.GetRequiredService<ILegacyResultComparisonService>();
        var started = DateTime.Now;
        Console.WriteLine($"Legacy result comparison started {started:yyyy-MM-dd HH:mm}; publish missing: {publishMissing}.");

        var run = await service.RunAllAsync(publishMissing, publishedBy, message => Console.WriteLine($"  {message}"), limit);

        var runsDir = FindImportRunsDirectory();
        var stamp = $"{started:yyyy-MM-dd-HHmm}-legacy-result-compare";
        var summaryPath = Path.Combine(runsDir, $"{stamp}-summary.csv");
        var differencesPath = Path.Combine(runsDir, $"{stamp}-differences.csv");

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var summary = new System.Text.StringBuilder();
        summary.AppendLine("ExamScheduleId,CollegeId,ExamScheduleName,CollegeName,FormsCompared,SgpaEqual,SgpaDiffers,ResultEqual,ResultDiffers,WithoutLegacyValues,NotInPreview,WithoutMarks,ConfirmedCount,NotPublishedHereCount,HasPublishedRecords,PublishAttempted,Published,RecordsCreated,PublishMessage,Error");
        foreach (var s in run.Summaries)
            summary.AppendLine(string.Join(",", Csv(s.ExamScheduleId), Csv(s.CollegeId), Csv(s.ExamScheduleName), Csv(s.CollegeName),
                Csv(s.FormsCompared), Csv(s.SgpaEqual), Csv(s.SgpaDiffers), Csv(s.ResultEqual), Csv(s.ResultDiffers), Csv(s.WithoutLegacyValues),
                Csv(s.NotInPreview), Csv(s.WithoutMarks), Csv(s.ConfirmedCount), Csv(s.NotPublishedHereCount), Csv(s.HasPublishedRecords), Csv(s.PublishAttempted),
                Csv(s.Published), Csv(s.RecordsCreated), Csv(s.PublishMessage), Csv(s.Error)));
        await File.WriteAllTextAsync(summaryPath, summary.ToString());

        var differences = new System.Text.StringBuilder();
        differences.AppendLine("ExamRegistrationId,LegacyExamRegistrationId,ExamScheduleId,CollegeId,SymbolNumber,LegacySgpa,ComputedGpa,LegacyResultStatus,ComputedResult,Reason");
        foreach (var d in run.Differences)
            differences.AppendLine(string.Join(",", Csv(d.ExamRegistrationId), Csv(d.LegacyExamRegistrationId), Csv(d.ExamScheduleId), Csv(d.CollegeId),
                Csv(d.SymbolNumber), Csv(d.LegacySgpa), Csv(d.ComputedGpa?.ToString("0.00", inv)), Csv(d.LegacyResultStatus), Csv(d.ComputedResult), Csv(d.Reason)));
        await File.WriteAllTextAsync(differencesPath, differences.ToString());

        Console.WriteLine($"Pairs: {run.Targets}; forms compared: {run.FormsCompared}; SGPA equal {run.SgpaEqual}, differs {run.SgpaDiffers}; " +
                          $"status equal {run.ResultEqual}, differs {run.ResultDiffers}; without legacy values {run.WithoutLegacyValues}; " +
                          $"not in preview {run.NotInPreview}; without marks {run.WithoutMarks}; errors {run.Errors}.");
        if (publishMissing)
            Console.WriteLine($"Published {run.Published} pair(s), {run.RecordsCreated} record(s); refused {run.PublishRefused}.");
        Console.WriteLine($"Summary: {summaryPath}");
        Console.WriteLine($"Differences: {differencesPath}");
        Console.WriteLine($"Finished {DateTime.Now:yyyy-MM-dd HH:mm}, {(DateTime.Now - started).TotalMinutes:0.0} min.");

        static string Csv(object? value)
        {
            if (value == null) return "";
            var text = value is IFormattable f ? f.ToString(null, System.Globalization.CultureInfo.InvariantCulture) : value.ToString() ?? "";
            return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
        }
    }

    /// <summary>Plan/import-runs of the repository, found by walking up from the working directory; created when missing.</summary>
    private static string FindImportRunsDirectory()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Plan")))
            dir = dir.Parent;
        var runs = Path.Combine((dir ?? new DirectoryInfo(Directory.GetCurrentDirectory())).FullName, "Plan", "import-runs");
        Directory.CreateDirectory(runs);
        return runs;
    }

    private static async Task RunSeederAsync(IServiceProvider appServices, Func<IServiceProvider, Task> seeder)
    {
        using var scope = appServices.CreateScope();
        var serviceProvider = scope.ServiceProvider;

        var tenantContext = serviceProvider.GetRequiredService<ITenantContext>();
        tenantContext.SetTenant(1, "OCE", TenantType.Central);

        await seeder(serviceProvider);
    }

}
