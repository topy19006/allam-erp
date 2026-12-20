using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// Integration tests run against a real SQL Server (LocalDB on the CI runner).
/// They are skipped with a recorded reason when no server is reachable, so the reason is visible
/// instead of silently passing as a fake in-memory database.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    public string? UnavailableReason { get; private set; }
    public string DatabaseName { get; } = $"AllamErpTest_{Guid.NewGuid():N}";
    public string ConnectionString { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        foreach (var candidate in new[]
                 {
                     @"Server=(localdb)\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=15",
                     @"Server=.;Database=master;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=15"
                 })
        {
            try
            {
                await using var connection = new SqlConnection(candidate);
                await connection.OpenAsync();
                ConnectionString = candidate.Replace("Database=master", $"Database={DatabaseName}");
                UnavailableReason = null;
                break;
            }
            catch (Exception ex)
            {
                UnavailableReason = ex.Message;
            }
        }

        if (UnavailableReason is not null) return;

        await using var db = CreateContext();
        if (db.Database.GetMigrations().Any())
            await db.Database.MigrateAsync();
        else
            await db.Database.EnsureCreatedAsync();
        var seeder = new DbSeeder(db, new Pbkdf2PasswordHasher(), new SystemClock());
        await seeder.SeedAsync();
    }

    public AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ConnectionString).Options);

    public async Task DisposeAsync()
    {
        if (UnavailableReason is not null) return;
        try
        {
            await using var db = CreateContext();
            await db.Database.EnsureDeletedAsync();
        }
        catch
        {
            // best effort cleanup
        }
    }
}

[CollectionDefinition("sqlserver")]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture> { }
