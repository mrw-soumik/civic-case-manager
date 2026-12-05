using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CaseManager.Api.Auth;
using CaseManager.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CaseManager.Tests;

public sealed class FakeClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; private set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>
/// Runs the real API in memory. Uses a throwaway SQLite file, or SQL Server when TEST_SQLSERVER
/// holds a connection string (CI), in which case the real migrations are applied.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public static readonly string? SqlServer = Environment.GetEnvironmentVariable("TEST_SQLSERVER");
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _sqlitePath = Path.Combine(Path.GetTempPath(), $"casemanager-test-{Guid.NewGuid():N}.db");
    private readonly string _database = $"CaseManagerTest_{Guid.NewGuid():N}";

    public FakeClock Clock { get; } = new(new DateTimeOffset(2026, 3, 2, 14, 0, 0, TimeSpan.Zero));
    public int LoginPerMinute { get; init; } = 1000;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Jwt:SigningKey", "test-signing-key-that-is-long-enough-0123456789");
        builder.UseSetting("DemoLogin:Enabled", "true");
        builder.UseSetting("DemoLogin:Password", "test-password");
        builder.UseSetting("Seed:SampleData", "false");
        builder.UseSetting("RateLimit:LoginPerMinute", LoginPerMinute.ToString());
        if (SqlServer is not null)
        {
            builder.UseSetting("Database:Provider", "SqlServer");
            builder.UseSetting("ConnectionStrings:SqlServer", $"{SqlServer};Database={_database}");
        }
        else
        {
            builder.UseSetting("Database:Provider", "Sqlite");
            builder.UseSetting("ConnectionStrings:Sqlite", $"Data Source={_sqlitePath}");
        }
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        });
    }

    public HttpClient ClientFor(string userName)
    {
        var user = Services.GetRequiredService<UserDirectory>().Find(userName)
                   ?? throw new ArgumentException($"No demo user {userName}");
        var (token, _) = Services.GetRequiredService<TokenService>().Issue(user);
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && SqlServer is not null)
        {
            using var scope = Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<CaseDbContext>().Database.EnsureDeleted();
        }
        base.Dispose(disposing);
        if (disposing && SqlServer is null)
        {
            SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { "", "-shm", "-wal" }) File.Delete(_sqlitePath + suffix);
        }
    }
}

public static class HttpExtensions
{
    public static Task<HttpResponseMessage> PostJson(this HttpClient client, string url, object body) =>
        client.PostAsJsonAsync(url, body, ApiFactory.Json);

    public static async Task<T> Read<T>(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(ApiFactory.Json))!;
}
