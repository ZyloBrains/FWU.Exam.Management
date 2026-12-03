using System.Reflection;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Exceptions;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure.Data.Models;
using FWU.Exam.Management.Infrastructure.Interceptor;
using FWU.Exam.Management.Infrastructure.Services;
using FWU.Exam.Management.Web.Areas.Students.Controllers;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// A student's login name is their registration number (or, for older accounts, their
/// email), registration numbers are unique across the whole system, and login accounts are
/// not scoped to a tenant. Saving a registration must never reach an account that belongs
/// to someone else, whatever login name is posted or imported.
/// </summary>
public sealed class StudentRegistrationAccountBindingTests : IDisposable
{
    // The other tenant's student: registration number REG-B-1 in tenant 2, with an account.
    private const int OtherTenantId = 2;
    private const int OtherRegistrationId = 200;
    private const string SharedNumber = "REG-B-1";
    private const string OtherEmail = "bidur@example.com";
    private const string MustChangePasswordClaim = "must_change_password";

    // What the generator produces first for a registration made by TestData.StudentRegistration:
    // no faculty, academic year 2081, level 1, program 1, index 1.
    private const string FirstGeneratedNumber = "00-2081-1-1-0001";

    private readonly StudentRegistrationHarness app = new();

    public void Dispose() => app.Dispose();

    // ---- creating a registration

    [Fact]
    public async Task Create_WithANumberThatIsAnotherTenantsStudents_IsRefused_AndTheirAccountIsUntouched()
    {
        var victim = await app.SeedOtherTenantStudentAsync();

        var attack = NewRegistration("Mallory", "mallory@example.com", SharedNumber);
        var error = await Assert.ThrowsAsync<StudentAccountConflictException>(() => app.CreateAsync(attack));

        Assert.Contains(SharedNumber, error.Message);
        await AssertUntouchedAsync(victim);
        Assert.Equal(1, await app.Context.StudentRegistrations.IgnoreQueryFilters().CountAsync(r => r.RegistrationNumber == SharedNumber));
        Assert.Null(await app.UserManager.FindByEmailAsync("mallory@example.com"));
    }

    [Fact]
    public async Task Create_WithTheLoginNameOfAnAccountNamedAfterItsEmail_IsRefused_AndThatAccountIsUntouched()
    {
        // An account created before its registration had a number is named after the email.
        var victim = await app.SeedOtherTenantStudentAsync(registrationNumber: null, loginName: OtherEmail);

        // Column 7 of an import row.
        var attack = NewRegistration("Mallory", "mallory@example.com", OtherEmail);
        var error = await Assert.ThrowsAsync<StudentAccountConflictException>(() => app.CreateAsync(attack));

        Assert.Equal(nameof(StudentRegistration.RegistrationNumber), error.Field);

        await AssertUntouchedAsync(victim, expectedUserName: OtherEmail);
        Assert.Equal(0, await app.Context.StudentRegistrations.IgnoreQueryFilters().CountAsync(r => r.RegistrationNumber == OtherEmail));
        Assert.Null(await app.UserManager.FindByEmailAsync("mallory@example.com"));
    }

    [Fact]
    public async Task Create_WithTheLoginNameOfAnAccountWhoseRegistrationIsGone_IsRefused()
    {
        // Deleting a registration leaves its account behind, so no registration carries this name.
        var orphan = await app.SeedAccountAsync("REG-OLD-9", "old@example.com", "Old Student");

        var attack = NewRegistration("Mallory", "mallory@example.com", "REG-OLD-9");
        await Assert.ThrowsAsync<StudentAccountConflictException>(() => app.CreateAsync(attack));

        var account = await app.UserManager.FindByIdAsync(orphan.Id);
        Assert.NotNull(account);
        Assert.Equal("old@example.com", account.Email);
        Assert.Equal("Old Student", account.FullName);
        Assert.Null(await app.UserManager.FindByEmailAsync("mallory@example.com"));
    }

    [Fact]
    public async Task Create_WithACaseVariantOfAnotherTenantsNumber_IsRefused()
    {
        var victim = await app.SeedOtherTenantStudentAsync();

        var attack = NewRegistration("Mallory", "mallory@example.com", SharedNumber.ToLowerInvariant());
        await Assert.ThrowsAsync<StudentAccountConflictException>(() => app.CreateAsync(attack));

        await AssertUntouchedAsync(victim);
        Assert.Null(await app.UserManager.FindByEmailAsync("mallory@example.com"));
    }

    [Theory]
    [InlineData("REG B 1")]          // a space
    [InlineData("REG/B/1")]          // not allowed in a login name
    [InlineData("-REG-B-1")]         // must start with a letter or digit
    [InlineData("B\u017fC-2081-1")] // LATIN SMALL LETTER LONG S, which upper-cases to S
    [InlineData("REG\u2010B\u20101")] // Unicode hyphens
    public async Task Create_WithAMalformedNumber_IsRefusedBeforeAnythingIsSaved(string number)
    {
        var error = await Assert.ThrowsAsync<StudentAccountConflictException>(() =>
            app.CreateAsync(NewRegistration("Mallory", "mallory@example.com", number)));

        Assert.Equal(nameof(StudentRegistration.RegistrationNumber), error.Field);
        Assert.False(await app.Context.StudentRegistrations.IgnoreQueryFilters().AnyAsync(r => r.Email == "mallory@example.com"));
        Assert.Null(await app.UserManager.FindByEmailAsync("mallory@example.com"));
    }

    [Fact]
    public async Task Create_WithNoNumber_SkipsANumberAnotherTenantAlreadyUses()
    {
        var victim = await app.SeedOtherTenantStudentAsync(registrationNumber: FirstGeneratedNumber);

        var id = await app.CreateAsync(NewRegistration("Asha", "asha@example.com", registrationNumber: null));

        var number = (await app.StoredAsync(id)).RegistrationNumber;
        Assert.Equal("00-2081-1-1-0002", number);
        var account = await app.UserManager.FindByNameAsync(number);
        Assert.NotNull(account);
        Assert.Equal("asha@example.com", account.Email);
        await AssertUntouchedAsync(victim, expectedUserName: FirstGeneratedNumber);
    }

    [Fact]
    public async Task Create_WithNoNumber_SkipsANumberALeftoverAccountIsNamedAfter()
    {
        var orphan = await app.SeedAccountAsync(FirstGeneratedNumber, "old@example.com", "Old Student");

        var id = await app.CreateAsync(NewRegistration("Asha", "asha@example.com", registrationNumber: null));

        Assert.Equal("00-2081-1-1-0002", (await app.StoredAsync(id)).RegistrationNumber);
        var leftover = await app.UserManager.FindByIdAsync(orphan.Id);
        Assert.NotNull(leftover);
        Assert.Equal("old@example.com", leftover.Email);
        Assert.Equal("Old Student", leftover.FullName);
    }

    [Fact]
    public async Task Create_WithANumberNobodyHolds_CreatesTheStudentsAccountNamedByIt()
    {
        var id = await app.CreateAsync(NewRegistration("Asha", "asha@example.com", "REG-A-7"));

        var account = await app.UserManager.FindByNameAsync("REG-A-7");
        Assert.NotNull(account);
        Assert.Equal("asha@example.com", account.Email);
        Assert.True(await app.UserManager.IsInRoleAsync(account, Role.Student));
        Assert.Equal("REG-A-7", (await app.StoredAsync(id)).RegistrationNumber);
    }

    [Fact]
    public async Task Create_WithNoNumber_GeneratesOneAndNamesTheAccountByIt()
    {
        var id = await app.CreateAsync(NewRegistration("Asha", "asha@example.com", registrationNumber: null));

        var number = (await app.StoredAsync(id)).RegistrationNumber;
        Assert.False(string.IsNullOrWhiteSpace(number));
        var account = await app.UserManager.FindByNameAsync(number);
        Assert.NotNull(account);
        Assert.Equal("asha@example.com", account.Email);
        Assert.True(await app.UserManager.IsInRoleAsync(account, Role.Student));
        Assert.Contains(await app.UserManager.GetClaimsAsync(account), c => c.Type == MustChangePasswordClaim);
    }

    // ---- editing a registration

    [Fact]
    public async Task Edit_OfTheStudentsOwnRegistration_SyncsTheirAccount()
    {
        var id = await app.CreateAsync(NewRegistration("Asha", "asha@example.com", "REG-A-7"));
        var before = await app.UserManager.FindByNameAsync("REG-A-7");
        Assert.NotNull(before);
        app.Detach();

        var posted = NewRegistration("Asha", "asha.new@example.com", registrationNumber: null);
        posted.Id = id;
        posted.LastName = "Thapa";
        await app.UpdateAsync(posted);

        var account = await app.UserManager.FindByIdAsync(before.Id);
        Assert.NotNull(account);
        Assert.Equal("asha.new@example.com", account.Email);
        Assert.False(account.EmailConfirmed);
        Assert.Contains("Thapa", account.FullName);
        Assert.Equal(before.PasswordHash, account.PasswordHash);
        Assert.Equal("REG-A-7", account.UserName);
        Assert.True(await app.UserManager.IsInRoleAsync(account, Role.Student));
    }

    [Fact]
    public async Task Edit_OfARegistrationWhoseNumberAnotherTenantAlsoHolds_IsRefused_AndTheirAccountIsUntouched()
    {
        app.AllowDuplicateNumbersAsBeforeTheUniqueIndex();
        var victim = await app.SeedOtherTenantStudentAsync();
        var ours = await app.SeedOwnRegistrationAsync("Ours", "ours@example.com", SharedNumber);

        var posted = NewRegistration("Ours", "changed@example.com", registrationNumber: null);
        posted.Id = ours.Id;
        var error = await Assert.ThrowsAsync<StudentAccountConflictException>(() => app.UpdateAsync(posted));

        Assert.Contains(SharedNumber, error.Message);
        Assert.Null(error.Field);
        await AssertUntouchedAsync(victim);
        Assert.Equal("ours@example.com", (await app.StoredAsync(ours.Id)).Email);
    }

    [Fact]
    public async Task Edit_StillWorks_WhenTheRegistrationsAdmissionNamesItsAccount_AndTheNumberIsShared()
    {
        app.AllowDuplicateNumbersAsBeforeTheUniqueIndex();
        var victim = await app.SeedOtherTenantStudentAsync();
        var own = await app.SeedAccountAsync("OURS-LOGIN", "ours@example.com", "Ours Student");
        var ours = await app.SeedOwnRegistrationAsync("Ours", "ours@example.com", SharedNumber, admissionAccountId: own.Id);

        var posted = NewRegistration("Ours", "ours.new@example.com", registrationNumber: null);
        posted.Id = ours.Id;
        await app.UpdateAsync(posted);

        var account = await app.UserManager.FindByIdAsync(own.Id);
        Assert.NotNull(account);
        Assert.Equal("ours.new@example.com", account.Email);
        Assert.Equal("OURS-LOGIN", account.UserName); // not renamed to the shared number
        await AssertUntouchedAsync(victim);
    }

    // ---- status

    [Fact]
    public async Task DeactivatingARegistration_WhoseNumberAnotherTenantAlsoHolds_LeavesTheirAccountActive()
    {
        app.AllowDuplicateNumbersAsBeforeTheUniqueIndex();
        var victim = await app.SeedOtherTenantStudentAsync();
        var ours = await app.SeedOwnRegistrationAsync("Ours", "ours@example.com", SharedNumber);

        await app.Service.UpdateStatusAsync(ours.Id, isActive: false);

        var account = await app.UserManager.FindByIdAsync(victim.Id);
        Assert.NotNull(account);
        Assert.True(account.IsActive);
        Assert.False((await app.StoredAsync(ours.Id)).IsActive);
    }

    [Fact]
    public async Task DeactivatingTheStudentsOwnRegistration_DeactivatesTheirAccount()
    {
        var id = await app.CreateAsync(NewRegistration("Asha", "asha@example.com", "REG-A-7"));
        app.Detach();

        await app.Service.UpdateStatusAsync(id, isActive: false);

        var account = await app.UserManager.FindByNameAsync("REG-A-7");
        Assert.NotNull(account);
        Assert.False(account.IsActive);
    }

    // ---- generating a number

    [Fact]
    public async Task GeneratingANumber_RenamesTheAccountThatWasNamedAfterTheEmail()
    {
        var own = await app.SeedAccountAsync("legacy@example.com", "legacy@example.com", "Legacy Student");
        var ours = await app.SeedOwnRegistrationAsync("Legacy", "legacy@example.com", registrationNumber: null);

        var number = await app.Service.GenerateRegistrationNumberAsync(ours.Id);

        Assert.False(string.IsNullOrWhiteSpace(number));
        var account = await app.UserManager.FindByIdAsync(own.Id);
        Assert.NotNull(account);
        Assert.Equal(number, account.UserName);
    }

    // ---- admissions

    [Fact]
    public async Task Admission_IsNotLinkedToAnAccount_ThroughANumberAnotherTenantAlsoHolds()
    {
        app.AllowDuplicateNumbersAsBeforeTheUniqueIndex();
        await app.SeedOtherTenantStudentAsync();
        var ours = await app.SeedOwnRegistrationAsync("Ours", "ours@example.com", SharedNumber);

        Assert.Null(await app.AdmissionService.ResolveStudentUserIdAsync(ours));
    }

    [Fact]
    public async Task Admission_IsLinkedToTheStudentsOwnAccount_WhenTheNumberIsTheirsAlone()
    {
        var id = await app.CreateAsync(NewRegistration("Asha", "asha@example.com", "REG-A-7"));
        var account = await app.UserManager.FindByNameAsync("REG-A-7");

        Assert.NotNull(account);
        Assert.Equal(account.Id, await app.AdmissionService.ResolveStudentUserIdAsync(await app.StoredAsync(id)));
    }

    // ---- the database

    [Fact]
    public void RegistrationNumbers_AreUniqueAcrossAllTenants()
    {
        var indexes = app.Context.Model.FindEntityType(typeof(StudentRegistration))!.GetIndexes();

        Assert.Contains(indexes, i => i.IsUnique
            && i.Properties.Select(p => p.Name).SequenceEqual([nameof(StudentRegistration.RegistrationNumber)]));
        Assert.DoesNotContain(indexes, i => i.IsUnique
            && i.Properties.Any(p => p.Name == nameof(StudentRegistration.TenantId))
            && i.Properties.Any(p => p.Name == nameof(StudentRegistration.RegistrationNumber)));
    }

    // ---- the forms

    [Fact]
    public void RegistrationNumber_IsNotBoundFromTheCreateOrEditForm()
    {
        foreach (var action in new[] { "Create", "Edit" })
        {
            var post = typeof(StudentRegistrationsController).GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Single(m => m.Name == action && m.GetCustomAttribute<HttpPostAttribute>() != null);
            var bound = post.GetParameters()
                .Select(p => p.GetCustomAttribute<BindAttribute>())
                .Single(b => b != null)!;

            Assert.DoesNotContain(nameof(StudentRegistration.RegistrationNumber), bound.Include);
        }
    }

    private static StudentRegistration NewRegistration(string firstName, string email, string? registrationNumber)
    {
        var registration = TestData.StudentRegistration(0, email);
        registration.FirstName = firstName;
        registration.RegistrationNumber = registrationNumber;
        return registration;
    }

    private async Task AssertUntouchedAsync(AppUser victim, string expectedUserName = SharedNumber)
    {
        var account = await app.UserManager.FindByIdAsync(victim.Id);
        Assert.NotNull(account);
        Assert.Equal(expectedUserName, account.UserName);
        Assert.Equal(OtherEmail, account.Email);
        Assert.Equal("Bidur Student", account.FullName);
        Assert.Equal(OtherTenantId, account.CollegeId);
        Assert.True(account.IsActive);
    }

    /// <summary>
    /// The real registration and admission services on in-memory SQLite, with Identity's
    /// user manager on the same database, acting as a SuperAdmin in tenant 1.
    /// </summary>
    private sealed class StudentRegistrationHarness : IDisposable
    {
        private readonly SqliteConnection connection = new("DataSource=:memory:;Foreign Keys=False");
        private readonly ServiceProvider provider;
        private readonly IServiceScope scope;

        public StudentRegistrationHarness()
        {
            connection.Open();

            var tenant = TestTenantContext.Standard();
            var userContext = new TestUserContext();
            userContext.SetUser("admin-1", null, null, [], [Role.SuperAdmin]);

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<AppDbContext>(o => o
                .UseSqlite(connection)
                .AddInterceptors(new TenantSaveChangesInterceptor(tenant, NullLogger<TenantSaveChangesInterceptor>.Instance)));
            services.AddScoped<ITenantContext>(_ => tenant);
            services.AddScoped<IUserContext>(_ => userContext);
            services.AddIdentityCore<AppUser>()
                .AddRoles<IdentityRole>()
                .AddEntityFrameworkStores<AppDbContext>();

            provider = services.BuildServiceProvider();
            scope = provider.CreateScope();

            Context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Context.Database.EnsureCreated();
            TestData.SeedBase(Context);
            TestData.SeedCollegeForStandardTenant(Context);
            Context.SaveChanges();

            UserManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>()
                .CreateAsync(new IdentityRole(Role.Student)).GetAwaiter().GetResult();

            Service = new StudentRegistrationService(Context, UserManager, NullLogger<StudentRegistrationService>.Instance,
                new NoEmail(), new NoSms(), userContext);
            AdmissionService = new StudentAdmissionService(Context, UserManager, userContext, semesterEnrollmentService: null!);
        }

        public AppDbContext Context { get; }
        public UserManager<AppUser> UserManager { get; }
        public StudentRegistrationService Service { get; }
        public StudentAdmissionService AdmissionService { get; }

        public Task<int> CreateAsync(StudentRegistration registration) =>
            Service.CreateStudentRegistrationAsync(registration, null, null, null, null);

        public Task UpdateAsync(StudentRegistration posted) =>
            Service.UpdateStudentRegistrationAsync(posted, null, null, null, null);

        public Task<StudentRegistration> StoredAsync(int id) =>
            Context.StudentRegistrations.AsNoTracking().SingleAsync(r => r.Id == id);

        /// <summary>Forgets tracked entities, as a new request would.</summary>
        public void Detach() => Context.ChangeTracker.Clear();

        /// <summary>
        /// Drops the system-wide unique index, so a test can model data from before the
        /// migration that adds it, when two tenants could carry the same number.
        /// </summary>
        public void AllowDuplicateNumbersAsBeforeTheUniqueIndex() =>
            Context.Database.ExecuteSqlRaw("DROP INDEX \"IX_StudentRegistrations_RegistrationNumber\"");

        /// <summary>A student account in the Student role, with no registration attached by this method.</summary>
        public async Task<AppUser> SeedAccountAsync(string userName, string email, string fullName, int? collegeId = null)
        {
            var account = new AppUser
            {
                UserName = userName,
                Email = email,
                FullName = fullName,
                IsActive = true,
                CollegeId = collegeId
            };
            Assert.True((await UserManager.CreateAsync(account, "Old-Passw0rd!")).Succeeded);
            Assert.True((await UserManager.AddToRoleAsync(account, Role.Student)).Succeeded);
            return account;
        }

        /// <summary>
        /// A student in tenant 2 who owns an account. By default the registration carries
        /// <see cref="SharedNumber"/> and the account is named after it.
        /// </summary>
        public async Task<AppUser> SeedOtherTenantStudentAsync(string? registrationNumber = SharedNumber, string? loginName = null)
        {
            var registration = TestData.StudentRegistration(OtherRegistrationId, OtherEmail);
            registration.TenantId = OtherTenantId;
            registration.CollegeId = OtherTenantId;
            registration.FirstName = "Bidur";
            registration.RegistrationNumber = registrationNumber;
            Context.StudentRegistrations.Add(registration);
            await Context.SaveChangesAsync();
            Context.ChangeTracker.Clear();

            return await SeedAccountAsync(loginName ?? registrationNumber ?? OtherEmail, OtherEmail, "Bidur Student", OtherTenantId);
        }

        /// <summary>
        /// A registration in tenant 1 with no account bound through its number. With
        /// <paramref name="admissionAccountId"/>, it gets an admission that names that account.
        /// </summary>
        public async Task<StudentRegistration> SeedOwnRegistrationAsync(string firstName, string email, string? registrationNumber, string? admissionAccountId = null)
        {
            var registration = NewRegistration(firstName, email, registrationNumber);
            registration.Id = 300;
            if (admissionAccountId != null)
            {
                Context.StudentAdmissions.Add(TestData.Admission(500, admissionAccountId));
                registration.StudentAdmissionId = 500;
            }
            Context.StudentRegistrations.Add(registration);
            await Context.SaveChangesAsync();
            Context.ChangeTracker.Clear();
            return registration;
        }

        public void Dispose()
        {
            scope.Dispose();
            provider.Dispose();
            connection.Dispose();
        }

        private sealed class NoEmail : IGumpNowEmailService
        {
            public Task SendEmailAsync(string toAddr, string subject, string templateId, Dictionary<string, string> context) => Task.CompletedTask;
            public Task SendHtmlEmailAsync(string toAddr, string subject, string htmlContent) => Task.CompletedTask;
        }

        private sealed class NoSms : ISmsService
        {
            public Task SendSmsAsync(string toPhoneNumber, string message) => Task.CompletedTask;
        }
    }
}
