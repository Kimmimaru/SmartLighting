
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SmartLighting.Domain.Entities;
using SmartLighting.Infrastructure.Data;
using SmartLighting.Infrastructure.Identity;
using SmartLighting.Application.Cascades;
using SmartLighting.Infrastructure.Cascades;
using SmartLighting.Infrastructure.Repairs;

var builder = WebApplication.CreateBuilder(args);

// MVC
builder.Services.AddControllersWithViews(o => o.Filters.Add<SmartLighting.Web.PageErrors>());

// Database connection
var connectionString = builder.Configuration
    .GetConnectionString("SmartLightingDb")
    ?? throw new InvalidOperationException(
        "Database connection string not found.");

// Domain database context
builder.Services.AddDbContext<SmartLightingDbContext>(options =>
    options.UseSqlServer(connectionString));

// Identity database context
builder.Services.AddDbContext<SmartLightingIdentityDbContext>(options =>
    options.UseSqlServer(connectionString));

// ASP.NET Core Identity
builder.Services
    .AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
    {
        options.Stores.SchemaVersion =
            IdentitySchemaVersions.Version1;

        options.Stores.MaxLengthForKeys = 128;

        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;

        options.Lockout.DefaultLockoutTimeSpan =
            TimeSpan.FromMinutes(5);

        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.AllowedForNewUsers = true;

        options.User.RequireUniqueEmail = true;
        options.SignIn.RequireConfirmedAccount = false;
    })
    .AddEntityFrameworkStores<SmartLightingIdentityDbContext>()
    .AddDefaultTokenProviders();

// Authentication cookie
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";

    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;

    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
});


builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy =
        new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();
});

builder.Services.ConfigureApplicationCookie(options =>
{
    var originalValidator =
        options.Events.OnValidatePrincipal;

    options.Events.OnValidatePrincipal = async context =>
    {
        await originalValidator(context);

        if (context.Principal?.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var userManager = context.HttpContext.RequestServices
            .GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager
            .GetUserAsync(context.Principal);

        if (user is null || !user.IsActive)
        {
            context.RejectPrincipal();

            await context.HttpContext.SignOutAsync(
                IdentityConstants.ApplicationScheme);
        }
    };
});

builder.Services.Configure<SecurityStampValidatorOptions>(
    options =>
    {
        options.ValidationInterval = TimeSpan.Zero;
    });

builder.Services.AddScoped<AuditService>();

builder.Services.AddScoped<DomainAuditService>();
builder.Services.AddScoped<RepairService>();
var stand=string.Equals(builder.Configuration["urls"], "https://localhost:7163", StringComparison.OrdinalIgnoreCase);
builder.Services.AddScoped<ICascadeService, CascadeService>();
builder.Services.AddScoped<RemovalService>();
builder.Services.AddSingleton<SmartLighting.Infrastructure.Lighting.LiveCache>();
builder.Services.AddScoped<SmartLighting.Infrastructure.Lighting.LiveService>();
if(stand) builder.Services.AddHostedService<SmartLighting.Web.Controllers.MonitorWorker>();


builder.Services.ConfigureApplicationCookie(options =>
{
    var login = options.Events.OnRedirectToLogin;
    options.Events.OnRedirectToLogin = context =>
    {
        if (!SmartLighting.Web.PageErrors.Machine(context.Request)) return login(context);
        context.Response.StatusCode = 401;
        return Task.CompletedTask;
    };

    options.Events.OnRedirectToAccessDenied = async context =>
    {
        if (stand && context.HttpContext.User.Identity?.IsAuthenticated == true)
        {
            try
            {
                var audit = context.HttpContext.RequestServices
                    .GetRequiredService<AuditService>();

                await audit.WriteForPrincipalAsync(
                    context.HttpContext.User,
                    "AccessDenied",
                    "Denied",
                    "Resource",
                    reason: "Недостатньо прав доступу.");
            }
            catch (Exception ex)
            {
                var logger = context.HttpContext.RequestServices
                    .GetRequiredService<ILogger<AuditService>>();

                logger.LogError(ex,
                    "Failed to record access denial.");
            }
        }

        context.Response.StatusCode = 403;
    };
});

// Build application
var app = builder.Build();

// Verify the actual SQL target before starting the monitoring worker on the test endpoint.
if (stand)
{
    await using var scope = app.Services.CreateAsyncScope();
    var service = scope.ServiceProvider.GetRequiredService<SmartLighting.Infrastructure.Lighting.LiveService>();
    await service.RequireTest();
    var db = scope.ServiceProvider.GetRequiredService<SmartLightingDbContext>();
    if (!await db.HasTasks())
        throw new InvalidOperationException("Перевірте таблицю призначень IncidentAssignments у тестовій базі даних.");
    app.Logger.LogInformation("Перевірено фактичне з’єднання з локальною SmartLightingDb_Test.");
}

// Administrator bootstrap
var bootstrapPassword =
    Environment.GetEnvironmentVariable(
        "SMARTLIGHTING_BOOTSTRAP_PASSWORD");

if (stand && app.Environment.IsDevelopment() &&
    !string.IsNullOrWhiteSpace(bootstrapPassword))
{
    await IdentitySeeder.CreateAdministratorAsync(
        app.Services, bootstrapPassword);

    return;
}

// Error handling
if (!app.Environment.IsDevelopment())
{

    app.UseHsts();
}

app.UseExceptionHandler(handler => handler.Run(SmartLighting.Web.PageErrors.Render));
app.UseStatusCodePages(ctx => SmartLighting.Web.PageErrors.Render(ctx.HttpContext));
app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.Use(async (context, next) =>
{
    if (!stand && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
    {
        context.Response.StatusCode=403;
        await context.Response.WriteAsync("Режим лише для читання. Для змін запустіть тестовий стенд на 7163.");
        return;
    }
    var endpoint = context.GetEndpoint();
    if (endpoint == null) { context.Response.StatusCode = 404; return; }
    // Routing generated a method rejection, not a controller. Preserve its Allow header before cookie challenges.
    if (endpoint is not RouteEndpoint && endpoint.DisplayName == "405 HTTP Method Not Supported" &&
        endpoint.Metadata.Count == 0 && endpoint.RequestDelegate != null)
    {
        await endpoint.RequestDelegate(context);
        return;
    }
    await next();
});
app.UseAuthentication();
app.UseAuthorization();

// MVC routes
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

// Development database diagnostic
if (app.Environment.IsDevelopment())
{
    app.MapGet("/api/test-db", async (SmartLightingDbContext db) =>
    {
        return Results.Ok(new
        {
            DatabaseConnected =
                await db.Database.CanConnectAsync(),

            Cities = await db.Set<City>().CountAsync(),

            Zones = await db.Set<Zone>().CountAsync(),

            LightingGroups =
                await db.Set<LightingGroup>().CountAsync(),

            Controllers =
                await db.Set<Controller>().CountAsync(),

            Luminaires =
                await db.Set<Luminaire>().CountAsync(),

            Sensors = await db.Set<Sensor>().Supported().CountAsync(),

            Devices = await db.Set<Device>().Supported().CountAsync(),

            Telemetry = await db.Set<Telemetry>().CountAsync()
        });
    });
}

app.Run();
