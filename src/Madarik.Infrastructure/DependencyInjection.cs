using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.Infrastructure.Caching;
using Madarik.Infrastructure.Certificates;
using Madarik.Infrastructure.Email;
using Madarik.Infrastructure.Hubs;
using Madarik.Infrastructure.HumanCheck;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Persistence.Interceptors;
using Madarik.Infrastructure.Realtime;
using Madarik.Infrastructure.Repositories;
using Madarik.Infrastructure.Resilience;
using Madarik.Infrastructure.Security;
using Madarik.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Madarik.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
        => AddInfrastructureServices(services, configuration);

    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

        services.AddHttpContextAccessor();

        // Register the original interceptor as Scoped
        services.AddScoped<AuditAndOutboxInterceptor>();

        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            options.AddInterceptors(sp.GetRequiredService<AuditAndOutboxInterceptor>());

            options.UseSqlServer(connectionString, sqlOptions =>
            {
                sqlOptions.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
                sqlOptions.CommandTimeout(30);
                sqlOptions.EnableRetryOnFailure(
                    maxRetryCount: 3,
                    maxRetryDelay: TimeSpan.FromSeconds(5),
                    errorNumbersToAdd: null);
            });
        });

        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddIdentity<ApplicationUser, IdentityRole>(options =>
        {
            options.Password.RequireDigit = true;
            options.Password.RequiredLength = PasswordRules.MinLength; // NIST/OWASP: password length matters more than complexity
            options.Password.RequiredUniqueChars = 4;
            options.Password.RequireNonAlphanumeric = true;
            options.Password.RequireUppercase = true;
            options.Password.RequireLowercase = true;

            options.Lockout.DefaultLockoutTimeSpan = ISignInAttemptCounter.Lockout; // the sign-in page counts with the same numbers
            options.Lockout.MaxFailedAccessAttempts = ISignInAttemptCounter.MaxAttempts;
            options.Lockout.AllowedForNewUsers = true;
            options.User.RequireUniqueEmail = true;

            // A student cannot sign in before confirming the email (the confirmation link is sent through the outbox)
            options.SignIn.RequireConfirmedEmail = true;
        })
        .AddEntityFrameworkStores<AppDbContext>()
        .AddUserStore<ProtectedUserStore>()   // the authenticator key and recovery codes are encrypted in AspNetUserTokens
        .AddDefaultTokenProviders()
        // The person's name in the cookie, so the dashboard shell shows it instead of the email.
        .AddClaimsPrincipalFactory<PersonNameClaimsPrincipalFactory>()
        // Staff never skip the code on a browser remembered before they became staff.
        .AddSignInManager<StaffAwareSignInManager>()
        // Replaces the default authenticator provider: a code is accepted once (ReplayProtectedAuthenticatorTokenProvider).
        .AddTokenProvider<ReplayProtectedAuthenticatorTokenProvider>(TokenOptions.DefaultAuthenticatorProvider)
        .AddPasswordValidator<PasswordStrengthValidator>();

        // Reset, confirmation and email-change links (Identity's default is 1 day): a leaked inbox or forwarded mail stays useful for 2 hours only.
        services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = AccountLinkRules.Lifetime);

        services.Configure<SecurityStampValidatorOptions>(options =>
        {
            options.ValidationInterval = TimeSpan.FromMinutes(2);
            // The rebuilt principal keeps the session start time: only a real sign-in starts a new session.
            options.OnRefreshingPrincipal = context =>
            {
                SessionStartClaim.CopyTo(context.CurrentPrincipal, context.NewPrincipal);
                return Task.CompletedTask;
            };
        });

        // "Trust this browser" lasts the 30 days the 2FA page promises (Identity's default would be 14); never offered to staff.
        services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorRememberMeScheme, options =>
            options.ExpireTimeSpan = TimeSpan.FromDays(30));

        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "Madarik.Identity.Session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = true;
            options.LoginPath = "/account/login";
            options.LogoutPath = "/account/logout";
            options.AccessDeniedPath = "/error/403";
            // Session start time, compared with the user's cutoff on every request (ActiveSessionTrackingMiddleware).
            // A refresh of the same user's cookie keeps it (SessionStartOnSignIn).
            options.Events.OnSigningIn = context =>
            {
                var clock = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>();
                SessionStartOnSignIn.Stamp(context.HttpContext, context.Principal, clock.GetUtcNow());
                return Task.CompletedTask;
            };
        });

        // Register the original read, access and security services in your project
        // The system clock, replaceable in tests (SignalRNotificationService and others need it)
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ICurrentUser, CurrentUserService>();
        services.AddScoped<IActivityLogger, ActivityLogger>();
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.AddScoped<IUserProfileWriter, UserProfileWriter>();
        services.AddScoped<IIdentityRoleService, IdentityRoleService>();
        services.AddScoped<IIdentityAccountAdminService, IdentityAccountAdminService>();
        services.AddSingleton<TwoFactorStatusCache>();
        services.AddScoped<TwoFactorService>();
        services.AddScoped<AccountSessionEnder>();
        services.AddScoped<IIdentityRegistrationService, IdentityRegistrationService>();

        // A distributed store for time limits: in memory by default; AddRedisSharedState (ConnectionStrings:Redis) registers Redis after it, so Redis wins
        services.AddDistributedMemoryCache();
        services.AddSingleton<IRequestThrottle, DistributedRequestThrottle>();
        services.AddSingleton<ISignInAttemptCounter, DistributedSignInAttemptCounter>();
        // Used authenticator codes: this server's memory, and the same object as the shared store until Redis replaces it.
        services.AddSingleton<LocalUsedOneTimeCodes>();
        services.TryAddSingleton<IUsedOneTimeCodes>(sp => sp.GetRequiredService<LocalUsedOneTimeCodes>());
        services.AddSingleton<INetworkKeyHasher>(sp => NetworkKeyHasher.FromConfiguration(sp.GetRequiredService<IConfiguration>()));
        services.AddSingleton<IEmailKeyHasher>(sp => EmailKeyHasher.FromConfiguration(sp.GetRequiredService<IConfiguration>()));
        services.AddSingleton<ICouponCodeSigner, CouponCodeSigner>();
        services.AddSingleton<IMailSendTokenSigner, MailSendTokenSigner>();
        services.AddSingleton<IMailboxAddressCheck, MimeMailboxAddressCheck>();
        services.AddSingleton<IRepeatedPostKeyHasher>(sp => RepeatedPostKeyHasher.FromConfiguration(sp.GetRequiredService<IConfiguration>()));
        services.TryAddSingleton<ICacheTagBroadcaster, NoOpCacheTagBroadcaster>();

        // HybridCache is required by CourseReadRepository, DashboardReadRepository and CouponsAndOutboxController
        services.AddHybridCache(options =>
        {
            options.DefaultEntryOptions = new Microsoft.Extensions.Caching.Hybrid.HybridCacheEntryOptions
            {
                Expiration = TimeSpan.FromMinutes(5),
                LocalCacheExpiration = TimeSpan.FromMinutes(5)
            };
        });

        services.AddScoped<ICourseReadRepository, CourseReadRepository>();
        services.AddScoped<IDashboardReadRepository, DashboardReadRepository>();
        services.AddScoped<IInstructorReadRepository, InstructorReadRepository>();
        services.AddScoped<IBlogReadRepository, BlogReadRepository>();

        // Singleton: configured once in the constructor, and HtmlSanitizer.Sanitize is thread-safe on a shared instance;
        // the singleton ArticleOutlineCache sanitizes blog bodies again when they are shown.
        services.AddSingleton<IHtmlSanitizerService, HtmlSanitizerService>();
        services.AddScoped<ISecureFileStorageService, SecureFileStorageService>();
        // Singleton: the per-minute generation limit and the concurrency gate are internal state; Scoped used to reset them on every request.
        // All dependencies are Singleton (IHostEnvironment, TimeProvider, ILogger). The cleanup pass gets the same instance.
        services.AddSingleton<QuestPdfCertificateGenerator>();
        services.AddSingleton<ICertificatePdfGenerator>(sp => sp.GetRequiredService<QuestPdfCertificateGenerator>());
        services.AddScoped<IRealtimeNotificationService, SignalRNotificationService>();
        services.AddSingleton<ILiveSessionTerminator, LiveSessionTerminator>();
        services.AddSessionCutoffs();
        services.TryAddSingleton<ICourseChatConnections, InMemoryCourseChatConnections>();
        services.AddSingleton<CourseChatMembership>();
        services.AddSingleton<ICourseChatMembership>(sp => sp.GetRequiredService<CourseChatMembership>());
        services.AddSingleton<ICourseLoungeModeration>(sp => sp.GetRequiredService<CourseChatMembership>());

        // Validated at startup: a wrong SMTP setting used to show up only at the first email in the outbox
        services.AddOptions<EmailOptions>()
            .Bind(configuration.GetSection(EmailOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddHumanCheckVerification(configuration);

        services.AddSingleton(sp => new ExternalServiceCircuitBreaker(3, 60, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<ISmtpTransportFactory, MailKitSmtpTransportFactory>();
        services.AddScoped<IEmailSenderService, MailKitEmailSenderService>();

        services.AddHostedService<OutboxProcessorBackgroundService>();
        services.AddHostedService<DatabaseHousekeepingBackgroundService>();
        services.AddHostedService<SensitiveDataProtectionUpgrade>();
        services.AddHostedService<PersonNameBidiCleanup>();
        // Open hub connections get the same security stamp check as page requests (a WebSocket is never re-validated).
        services.AddSingleton<Realtime.HubSecurityStampSweep>();
        services.AddHostedService(sp => sp.GetRequiredService<Realtime.HubSecurityStampSweep>());

        // Course share images: the store answers the pages, the worker draws in the background.
        services.AddSingleton<ShareImages.CourseShareImageStore>();
        services.AddSingleton<ICourseShareImages>(sp => sp.GetRequiredService<ShareImages.CourseShareImageStore>());
        services.AddHostedService<ShareImages.CourseShareImageWorker>();

        return services;
    }

    /// <summary>
    /// The human check: its settings, validated on start, and the verifier,
    /// one attempt with a short timeout, no retry handler and no redirects. The live-deployment start refusal is added in
    /// WebUI, which knows the environment.
    /// </summary>
    public static IServiceCollection AddHumanCheckVerification(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<TurnstileOptions>()
            .Bind(configuration.GetSection(TurnstileOptions.SectionName))
            .Validate(o => o.Enabled != true || o.HasKeys,
                "Security:Turnstile:Enabled is true but Security:Turnstile:SiteKey or SecretKey is missing.")
            .ValidateOnStart();
        services.AddSingleton<HumanCheckHealth>();
        services.AddHttpClient<IHumanCheckVerifier, TurnstileVerifier>(client => client.Timeout = TurnstileVerifier.Timeout)
            .ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.SocketsHttpHandler { AllowAutoRedirect = false });
        return services;
    }
}
