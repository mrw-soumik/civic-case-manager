using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using CaseManager.Api.Auth;
using CaseManager.Api.Data;
using CaseManager.Api.Domain;
using CaseManager.Api.Endpoints;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Database: SQLite for local development and tests; SQL Server (with migrations) when deployed.
builder.Services.AddDbContext<CaseDbContext>((sp, o) =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    if (string.Equals(config["Database:Provider"], "SqlServer", StringComparison.OrdinalIgnoreCase))
        o.UseSqlServer(config.GetConnectionString("SqlServer")
            ?? throw new InvalidOperationException("ConnectionStrings:SqlServer is required for SQL Server."));
    else
        o.UseSqlite(config.GetConnectionString("Sqlite") ?? "Data Source=casemanager.db");
});

// Authentication: JWT bearer tokens carrying the user name, role and department.
builder.Services.AddOptions<DemoLoginOptions>().BindConfiguration("DemoLogin");
builder.Services.AddOptions<JwtOptions>().BindConfiguration("Jwt")
    .PostConfigure<IHostEnvironment, IOptions<DemoLoginOptions>>((jwt, env, demo) =>
    {
        if (string.IsNullOrEmpty(jwt.SigningKey))
        {
            if (!env.IsDevelopment() && !demo.Value.Enabled)
                throw new InvalidOperationException("Jwt:SigningKey must be set (at least 32 characters).");
            // Demo and development only: a fresh key per run, so no key is ever committed.
            jwt.SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        }
        if (jwt.SigningKey.Length < 32)
            throw new InvalidOperationException("Jwt:SigningKey must be at least 32 characters.");
    })
    .ValidateOnStart();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>, TimeProvider>((o, jwt, clock) =>
    {
        var skew = TimeSpan.FromMinutes(1);
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Value.Issuer,
            ValidAudience = jwt.Value.Audience,
            IssuerSigningKey = jwt.Value.Key(),
            NameClaimType = "sub",
            RoleClaimType = "role",
            // Check expiry against the app's clock (the same one that issues tokens), not the machine's.
            LifetimeValidator = (notBefore, expires, _, _) =>
            {
                var now = clock.GetUtcNow().UtcDateTime;
                return (notBefore is null || notBefore <= now + skew) && expires is not null && expires > now - skew;
            },
        };
    });
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.Supervisor, p => p.RequireRole(Roles.Supervisor));

// Sign-in attempts are rate-limited per client address.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(Policies.Login, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = ctx.RequestServices.GetRequiredService<IConfiguration>().GetValue("RateLimit:LoginPerMinute", 10),
            Window = TimeSpan.FromMinutes(1),
        }));
});

builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddSingleton<UserDirectory>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();

var app = builder.Build();

// Behind the bundled nginx (the API isn't published directly), trust X-Forwarded-For so the
// sign-in rate limit sees each client's address rather than the proxy's.
if (app.Configuration.GetValue<bool>("ForwardedHeaders:Enabled"))
{
    var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor };
    forwarded.KnownIPNetworks.Clear();
    forwarded.KnownProxies.Clear();
    app.UseForwardedHeaders(forwarded);
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<CaseDbContext>();
    if (db.Database.IsSqlServer()) db.Database.Migrate();
    else db.Database.EnsureCreated();
    if (app.Configuration.GetValue<bool>("Seed:SampleData"))
        SampleData.Seed(db, app.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);
}

app.MapOpenApi();
app.MapGet("/health", async (CaseDbContext db) => await db.Database.CanConnectAsync()
    ? Results.Ok(new { status = "ok" })
    : Results.Problem(statusCode: 503, title: "Database unavailable"));
app.MapAuthEndpoints(app.Configuration.GetValue<bool>("DemoLogin:Enabled"));
app.MapCaseEndpoints();
app.MapReportEndpoints();

app.Run();

public partial class Program;
