using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using PrototypeManager.Domain;

namespace PrototypeManager.Infrastructure;

internal static class DevelopmentSchemaUpdater
{
    public static async Task ApplyDevelopmentSchemaUpdatesAsync(
        this PrototypeManagerDbContext dbContext,
        IHostEnvironment environment,
        string connectionString)
    {
        if (!dbContext.Database.IsSqlite())
        {
            return;
        }

        var connection = dbContext.Database.GetDbConnection();

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync();
        }

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "ProvisioningJobSecrets" (
                "Reference" TEXT NOT NULL CONSTRAINT "PK_ProvisioningJobSecrets" PRIMARY KEY,
                "Secret" TEXT NOT NULL
            );
            """);

        await ImportLegacyFileSecretsAsync(dbContext, environment, connectionString);

        if (!await ColumnExistsAsync(connection, "Prototypes", "BusinessAreaId"))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""ALTER TABLE "Prototypes" ADD COLUMN "BusinessAreaId" TEXT NULL;""");
        }

        if (!await ColumnExistsAsync(connection, "Prototypes", "RequiresRepositoryScaffold"))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""ALTER TABLE "Prototypes" ADD COLUMN "RequiresRepositoryScaffold" INTEGER NOT NULL DEFAULT 0;""");
        }

        if (!await ColumnExistsAsync(connection, "Prototypes", "CompassWorkItemId"))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""ALTER TABLE "Prototypes" ADD COLUMN "CompassWorkItemId" INTEGER NULL;""");
        }

        if (!await ColumnExistsAsync(connection, "Prototypes", "CompassWorkItemTitle"))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""ALTER TABLE "Prototypes" ADD COLUMN "CompassWorkItemTitle" TEXT NOT NULL DEFAULT '';""");
        }

        if (!await ColumnExistsAsync(connection, "Prototypes", "CompassProductId"))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""ALTER TABLE "Prototypes" ADD COLUMN "CompassProductId" TEXT NULL;""");
        }

        if (!await ColumnExistsAsync(connection, "Prototypes", "CompassProductName"))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""ALTER TABLE "Prototypes" ADD COLUMN "CompassProductName" TEXT NOT NULL DEFAULT '';""");
        }

        if (!await ColumnExistsAsync(connection, "Prototypes", "BaselineSku"))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""ALTER TABLE "Prototypes" ADD COLUMN "BaselineSku" TEXT NOT NULL DEFAULT '';""");
        }

        if (!await ColumnExistsAsync(connection, "Prototypes", "TemporarySkuUntil"))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""ALTER TABLE "Prototypes" ADD COLUMN "TemporarySkuUntil" TEXT NULL;""");
        }

        if (!await ColumnExistsAsync(connection, "Prototypes", "Branding"))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""ALTER TABLE "Prototypes" ADD COLUMN "Branding" TEXT NOT NULL DEFAULT 'GOV.UK';""");
        }

        if (!await ColumnExistsAsync(connection, "Prototypes", "ScaffoldPages"))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""ALTER TABLE "Prototypes" ADD COLUMN "ScaffoldPages" TEXT NOT NULL DEFAULT '';""");
        }

        if (!await ColumnExistsAsync(connection, "ProvisioningJobs", "ForceAzureCleanup"))
        {
            await dbContext.Database.ExecuteSqlRawAsync(
                """ALTER TABLE "ProvisioningJobs" ADD COLUMN "ForceAzureCleanup" INTEGER NOT NULL DEFAULT 0;""");
        }

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "BusinessAreas" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_BusinessAreas" PRIMARY KEY,
                "Name" TEXT NOT NULL,
                "Slug" TEXT NOT NULL
            );
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_BusinessAreas_Name" ON "BusinessAreas" ("Name");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_BusinessAreas_Slug" ON "BusinessAreas" ("Slug");
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "AppUsers" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_AppUsers" PRIMARY KEY,
                "Email" TEXT NOT NULL,
                "DisplayName" TEXT NOT NULL,
                "EntraObjectId" TEXT NULL,
                "IsAdmin" INTEGER NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NOT NULL,
                "LastSignedInAt" TEXT NULL
            );
            """);

        if (!await ColumnExistsAsync(connection, "AppUsers", "EntraObjectId"))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""ALTER TABLE "AppUsers" ADD COLUMN "EntraObjectId" TEXT NULL;""");
        }

        if (!await ColumnExistsAsync(connection, "AppUsers", "LastSignedInAt"))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""ALTER TABLE "AppUsers" ADD COLUMN "LastSignedInAt" TEXT NULL;""");
        }

        if (!await ColumnExistsAsync(connection, "AppUsers", "BrowserAlertsTokenHash"))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""ALTER TABLE "AppUsers" ADD COLUMN "BrowserAlertsTokenHash" TEXT NULL;""");
        }

        if (!await ColumnExistsAsync(connection, "AppUsers", "BrowserAlertsTokenCreatedAt"))
        {
            await dbContext.Database.ExecuteSqlRawAsync("""ALTER TABLE "AppUsers" ADD COLUMN "BrowserAlertsTokenCreatedAt" TEXT NULL;""");
        }

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AppUsers_Email" ON "AppUsers" ("Email");
            CREATE INDEX IF NOT EXISTS "IX_AppUsers_EntraObjectId" ON "AppUsers" ("EntraObjectId");
            CREATE INDEX IF NOT EXISTS "IX_AppUsers_BrowserAlertsTokenHash" ON "AppUsers" ("BrowserAlertsTokenHash");
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "AppUserBusinessAreaAssignments" (
                "AppUserId" TEXT NOT NULL,
                "BusinessAreaId" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                CONSTRAINT "PK_AppUserBusinessAreaAssignments" PRIMARY KEY ("AppUserId", "BusinessAreaId")
            );
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "PrototypeContacts" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_PrototypeContacts" PRIMARY KEY,
                "PrototypeId" TEXT NOT NULL,
                "Email" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                "CreatedBy" TEXT NOT NULL
            );
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_PrototypeContacts_PrototypeId_Email"
            ON "PrototypeContacts" ("PrototypeId", "Email");
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "PrototypeAppSettings" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_PrototypeAppSettings" PRIMARY KEY,
                "PrototypeId" TEXT NOT NULL,
                "Key" TEXT NOT NULL,
                "Value" TEXT NOT NULL,
                "UpdatedAt" TEXT NOT NULL,
                "UpdatedBy" TEXT NOT NULL
            );
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_PrototypeAppSettings_PrototypeId_Key"
            ON "PrototypeAppSettings" ("PrototypeId", "Key");
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "GitHubOrganisations" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_GitHubOrganisations" PRIMARY KEY,
                "Name" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                "CreatedBy" TEXT NOT NULL
            );
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_GitHubOrganisations_Name"
            ON "GitHubOrganisations" ("Name");
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "TrackedGitHubRepositories" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_TrackedGitHubRepositories" PRIMARY KEY,
                "PrototypeId" TEXT NULL,
                "RepositoryUrl" TEXT NOT NULL,
                "Owner" TEXT NOT NULL,
                "RepositoryName" TEXT NOT NULL,
                "PrototypeName" TEXT NOT NULL,
                "CreatedBy" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                "ClearedAt" TEXT NULL,
                "ClearedBy" TEXT NULL
            );
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE INDEX IF NOT EXISTS "IX_TrackedGitHubRepositories_RepositoryUrl"
            ON "TrackedGitHubRepositories" ("RepositoryUrl");
            CREATE INDEX IF NOT EXISTS "IX_TrackedGitHubRepositories_PrototypeId"
            ON "TrackedGitHubRepositories" ("PrototypeId");
            CREATE INDEX IF NOT EXISTS "IX_TrackedGitHubRepositories_ClearedAt"
            ON "TrackedGitHubRepositories" ("ClearedAt");
            """);

        await BackfillTrackedGitHubRepositoriesAsync(dbContext);
    }

    private static async Task BackfillTrackedGitHubRepositoriesAsync(PrototypeManagerDbContext dbContext)
    {
        var existingUrls = await dbContext.TrackedGitHubRepositories
            .AsNoTracking()
            .Select(item => item.RepositoryUrl)
            .ToListAsync();

        var existingUrlSet = existingUrls.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var scaffolded = await dbContext.Prototypes
            .AsNoTracking()
            .Where(prototype =>
                prototype.RequiresRepositoryScaffold &&
                prototype.GitHubRepositoryUrl != string.Empty)
            .ToListAsync();

        foreach (var prototype in scaffolded)
        {
            var normalizedUrl = PrototypeGitHubRepositoryUrls.Normalize(prototype.GitHubRepositoryUrl);
            if (string.IsNullOrWhiteSpace(normalizedUrl) || existingUrlSet.Contains(normalizedUrl))
            {
                continue;
            }

            var owner = PrototypeGitHubRepositoryUrls.TryGetOwner(normalizedUrl) ?? string.Empty;
            var repositoryName = PrototypeGitHubRepositoryUrls.TryGetRepositoryName(normalizedUrl) ?? string.Empty;

            dbContext.TrackedGitHubRepositories.Add(new TrackedGitHubRepository
            {
                PrototypeId = prototype.Id,
                RepositoryUrl = normalizedUrl,
                Owner = owner,
                RepositoryName = repositoryName,
                PrototypeName = prototype.Name,
                CreatedBy = prototype.CreatedBy,
                CreatedAt = prototype.CreatedAt
            });

            existingUrlSet.Add(normalizedUrl);
        }

        if (dbContext.ChangeTracker.HasChanges())
        {
            await dbContext.SaveChangesAsync();
        }
    }

    public static async Task ApplySqlServerAppUserProfileUpdatesAsync(this PrototypeManagerDbContext dbContext)
    {
        if (!dbContext.Database.IsSqlServer())
        {
            return;
        }

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            IF COL_LENGTH('AppUsers', 'EntraObjectId') IS NULL
                ALTER TABLE AppUsers ADD EntraObjectId nvarchar(64) NULL;
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            IF COL_LENGTH('AppUsers', 'LastSignedInAt') IS NULL
                ALTER TABLE AppUsers ADD LastSignedInAt datetimeoffset NULL;
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            IF COL_LENGTH('AppUsers', 'BrowserAlertsTokenHash') IS NULL
                ALTER TABLE AppUsers ADD BrowserAlertsTokenHash nvarchar(64) NULL;
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            IF COL_LENGTH('AppUsers', 'BrowserAlertsTokenCreatedAt') IS NULL
                ALTER TABLE AppUsers ADD BrowserAlertsTokenCreatedAt datetimeoffset NULL;
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            IF NOT EXISTS (
                SELECT 1 FROM sys.indexes
                WHERE name = 'IX_AppUsers_EntraObjectId' AND object_id = OBJECT_ID('AppUsers'))
                CREATE INDEX IX_AppUsers_EntraObjectId ON AppUsers (EntraObjectId);
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            IF NOT EXISTS (
                SELECT 1 FROM sys.indexes
                WHERE name = 'IX_AppUsers_BrowserAlertsTokenHash' AND object_id = OBJECT_ID('AppUsers'))
                CREATE INDEX IX_AppUsers_BrowserAlertsTokenHash ON AppUsers (BrowserAlertsTokenHash);
            """);
    }

    public static async Task ApplySqlServerPrototypeOptionsUpdatesAsync(this PrototypeManagerDbContext dbContext)
    {
        if (!dbContext.Database.IsSqlServer())
        {
            return;
        }

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            IF COL_LENGTH('Prototypes', 'Branding') IS NULL
                ALTER TABLE Prototypes ADD Branding nvarchar(32) NOT NULL CONSTRAINT DF_Prototypes_Branding DEFAULT 'GOV.UK';
            """);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            IF COL_LENGTH('Prototypes', 'ScaffoldPages') IS NULL
                ALTER TABLE Prototypes ADD ScaffoldPages nvarchar(200) NOT NULL CONSTRAINT DF_Prototypes_ScaffoldPages DEFAULT '';
            """);
    }

    public static async Task ApplySqlServerProvisioningJobUpdatesAsync(this PrototypeManagerDbContext dbContext)
    {
        if (!dbContext.Database.IsSqlServer())
        {
            return;
        }

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            IF COL_LENGTH('ProvisioningJobs', 'ForceAzureCleanup') IS NULL
                ALTER TABLE ProvisioningJobs ADD ForceAzureCleanup bit NOT NULL CONSTRAINT DF_ProvisioningJobs_ForceAzureCleanup DEFAULT 0;
            """);
    }

    private static async Task<bool> ColumnExistsAsync(System.Data.Common.DbConnection connection, string tableName, string columnName)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"""PRAGMA table_info("{tableName}");""";

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            if (string.Equals(reader["name"]?.ToString(), columnName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task ImportLegacyFileSecretsAsync(
        PrototypeManagerDbContext dbContext,
        IHostEnvironment environment,
        string connectionString)
    {
        var legacyFilePath = JobSecretStorePaths.ResolveFilePath(connectionString, environment.ContentRootPath);

        if (!File.Exists(legacyFilePath))
        {
            return;
        }

        var json = await File.ReadAllTextAsync(legacyFilePath);
        var secrets = JsonSerializer.Deserialize<Dictionary<string, string>>(json);

        if (secrets is null || secrets.Count == 0)
        {
            File.Delete(legacyFilePath);
            return;
        }

        foreach (var (reference, secret) in secrets)
        {
            if (string.IsNullOrWhiteSpace(reference) || string.IsNullOrWhiteSpace(secret))
            {
                continue;
            }

            await dbContext.Database.ExecuteSqlRawAsync(
                """
                INSERT OR IGNORE INTO "ProvisioningJobSecrets" ("Reference", "Secret")
                VALUES ({0}, {1});
                """,
                reference,
                secret);
        }

        File.Delete(legacyFilePath);
    }
}
