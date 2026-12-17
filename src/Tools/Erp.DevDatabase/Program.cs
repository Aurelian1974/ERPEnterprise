using System.Text;
using Erp.DevDatabase.Sync;
using Erp.Setup.Core.Checks;
using Erp.Setup.Sql;
using Erp.Setup.Sql.Administrator;
using Erp.Setup.Sql.Probes;
using Microsoft.Data.SqlClient;
using Serilog;

// Baza de dezvoltare, fara installer, cu contul Windows al dezvoltatorului: aceeasi sincronizare ca Erp.Host in Development
// (Erp.DevDatabase.Sync, 07 „Mediul de dezvoltare”) — creeaza baza daca lipseste, aplica scripturile schimbate, o reface cand
// o migrare aplicata s-a modificat —, apoi optional administratorul, utilizatorii E2E si datele demonstrative. Doar pentru
// dezvoltare: nu creeaza loginurile aplicatiei, joburile SQL Agent si nu incarca licenta. Pornire: build/dev-database.ps1.
Console.OutputEncoding = Encoding.UTF8;
var options = DevOptions.Parse(args);
if (options is null)
{
    Console.Error.WriteLine("Utilizare: Erp.DevDatabase --server <server> --database <bază> --repo <rădăcina depozitului> [--instance DEV] [--create-admin] [--e2e-user e2e.<nume> --password-file <fișier> [--e2e-role STANDARD|ADMIN]] [--sample-data <script>] [--dev-smtp <server:port>] [--dev-anaf <adresa simulatorului>]");
    return 3;
}

using var log = new LoggerConfiguration().MinimumLevel.Information().WriteTo.Console(formatProvider: System.Globalization.CultureInfo.InvariantCulture).CreateLogger();
var ct = CancellationToken.None;
var target = new SqlTarget(options.Server, options.Database, options.Instance, TrustServerCertificate: true);
var sqlLogin = DevSqlConnection.FromEnvironment();
var sql = new SqlOperator(target, log, sqlLogin);

try
{
    // Aceeasi sincronizare ca Erp.Host: o baza creata aici nu mai e refacuta la prima pornire a aplicatiei.
    var sync = new DevDatabaseSync(sql, new DevSyncOptions(options.Database, options.Instance, options.Repo, ReadAdminPasswordSecret(),
        Path.Combine(options.Repo, "build", "dev-sample-data.sql")));
    var result = await sync.SyncAsync(ct);
    if (!result.Succeeded)
    {
        return 30;
    }

    // Structura e gata, dar datele demonstrative au esuat: pasii urmatori ruleaza, iar codul de iesire spune ca ceva lipseste.
    var exitCode = result.SampleDataError is null ? 0 : 31;

    await sync.ApplyAdministratorPasswordAsync(ct);

    var connection = SqlServerConnector.BuildOperatorConnectionString(target, options.Database, sqlLogin);

    if (options.CreateAdmin)
    {
        await using var database = new SqlConnection(connection.ConnectionString);
        await database.OpenAsync(ct);
        var admin = await new InitialAdminCreator(sql).CreateAsync(database,
            new InitialAdminRequest("administrator", "Administrator ERP", null, "dev", Environment.MachineName), ct);
        if (admin.Created)
        {
            // Afisata o singura data, doar pe ecran (R6); in jurnal nu ajunge.
            Console.WriteLine();
            Console.WriteLine($"Administrator: {admin.UserName}, parola temporară: {admin.TemporaryPassword}");
        }
    }

    if (options.E2EUser is { } e2eUser)
    {
        await using var database = new SqlConnection(connection.ConnectionString);
        await database.OpenAsync(ct);
        var password = Erp.Setup.Core.Secrets.InitialPasswordGenerator.Generate();
        await ResetE2EUserAsync(database, e2eUser, password, options.E2ERole, ct);
        // Parola temporara ajunge doar in fisierul cerut de testele E2E (Playwright), nu in jurnal.
        await File.WriteAllTextAsync(options.PasswordFile!, password, ct);
        log.Information("Utilizatorul E2E {User} are o parolă temporară nouă (schimbare obligatorie).", e2eUser);
    }

    if (options.SampleData is { } sampleData)
    {
        await using var database = new SqlConnection(connection.ConnectionString);
        await database.OpenAsync(ct);
        await using var command = new SqlCommand(await File.ReadAllTextAsync(sampleData, ct), database) { CommandTimeout = 120 };
        await using var counts = await command.ExecuteReaderAsync(ct);
        exitCode = 0;
        if (await counts.ReadAsync(ct))
        {
            // Dupa numele coloanelor din build/dev-sample-data.sql, nu dupa pozitie.
            log.Information("Date demonstrative: {Groups} grupuri, {Companies} firme, {Branches} sedii secundare, {Shareholdings} participații, {Locations} locații, {Accounts} conturi bancare, {Series} serii",
                counts["Grupuri"], counts["Firme"], counts["SediiSecundare"], counts["Participatii"], counts["Locatii"], counts["ConturiBancare"], counts["Serii"]);
        }
    }

    if (options.DevSmtp is { } smtp)
    {
        // Serverul SMTP de test (Mailpit in Docker, build/test-e2e.ps1): fara autentificare si fara criptare; parola veche se sterge.
        var colon = smtp.LastIndexOf(':');
        var (host, port) = (smtp[..colon], int.Parse(smtp[(colon + 1)..], System.Globalization.CultureInfo.InvariantCulture));
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            host, port, security = 0, userName = (string?)null, fromAddress = "erp-dev@localhost", fromName = "Valyan ERP (dezvoltare)", replyTo = (string?)null,
        });
        await using var database = new SqlConnection(connection.ConnectionString);
        await database.OpenAsync(ct);
        await using var command = new SqlCommand("""
            DELETE FROM core.Setting WHERE Scope = 'Installation' AND [Key] IN ('Smtp.Settings', 'Smtp.Password');
            INSERT INTO core.Setting (Scope, ScopeId, [Key], Value, CreatedBy)
            VALUES ('Installation', NULL, 'Smtp.Settings', @Value, (SELECT MIN(Id) FROM core.[User]));
            """, database);
        command.Parameters.AddWithValue("@Value", json);
        await command.ExecuteNonQueryAsync(ct);
        log.Information("SMTP-ul de dezvoltare: {Host}:{Port}, fără autentificare.", host, port);
    }

    if (options.DevAnaf is { } anafUrl)
    {
        // Simulatorul ANAF (WireMock in Docker, build/test-e2e.ps1) in locul serviciului real de verificare a contribuabililor.
        await using var database = new SqlConnection(connection.ConnectionString);
        await database.OpenAsync(ct);
        await using var command = new SqlCommand("""
            DELETE FROM core.Setting WHERE Scope = 'Installation' AND [Key] = 'Anaf.VatRegistryUrl';
            INSERT INTO core.Setting (Scope, ScopeId, [Key], Value, CreatedBy)
            VALUES ('Installation', NULL, 'Anaf.VatRegistryUrl', @Value, (SELECT MIN(Id) FROM core.[User]));
            """, database);
        command.Parameters.AddWithValue("@Value", anafUrl);
        await command.ExecuteNonQueryAsync(ct);
        log.Information("Serviciul ANAF de dezvoltare: {Url}.", anafUrl);
    }

    if (exitCode != 0)
    {
        log.Error("Baza de dezvoltare {Database} are structura la zi, dar fără datele demonstrative: {Error}", options.Database, result.SampleDataError);
        return exitCode;
    }

    log.Information("Baza de dezvoltare {Database} pe {Server} este gata.", options.Database, options.Server);
    return 0;
}
catch (Exception ex) when (ex is SqlException or SqlSetupException or InvalidOperationException or IOException)
{
    log.Error(ex, "Pregătirea bazei de dezvoltare a eșuat");
    return 30;
}

// Aceleasi user-secrets ca Erp.Host (UserSecretsId erp-development): DevDatabase:AdminPassword.
static string? ReadAdminPasswordSecret()
{
    var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "UserSecrets", "erp-development", "secrets.json");
    if (!File.Exists(path))
    {
        return null;
    }

    using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
    return document.RootElement.TryGetProperty("DevDatabase:AdminPassword", out var value) ? value.GetString() : null;
}

// Utilizatorul testelor E2E: cont de sistem (angajatii si externii vin in etapele 6 si 8, CK_User_Kind), rolul cerut (STANDARD sau
// ADMIN, la nivel de instalare), parola temporara noua, schimbare obligatorie, fara 2FA (exceptie doar pentru baza de dezvoltare),
// deblocat, sesiuni inchise. Adresa de email e pe .invalid: un SMTP real nu are unde sa o livreze, Mailpit o prinde.
static async Task ResetE2EUserAsync(SqlConnection database, string userName, string password, string role, CancellationToken ct)
{
    await using var command = new SqlCommand("""
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;
        DECLARE @SubjectId uniqueidentifier = (SELECT SubjectId FROM ids.UserAccount WHERE UserName = @UserName);
        IF @SubjectId IS NULL
        BEGIN
            SET @SubjectId = NEWID();
            INSERT INTO core.[User] (SubjectId, UserName, DisplayName, IsActive, IsSystem, CreatedBy)
            VALUES (@SubjectId, @UserName, N'Utilizator E2E', 1, 1, 1);
            INSERT INTO ids.UserAccount (SubjectId, UserName, NormalizedUserName, PasswordHash, PasswordChangedAt, SecurityStamp, ConcurrencyStamp, CreatedBy)
            VALUES (@SubjectId, @UserName, UPPER(@UserName), @PasswordHash, SYSUTCDATETIME(), @SecurityStamp, @ConcurrencyStamp, 1);
        END;
        DECLARE @UserId int = (SELECT Id FROM core.[User] WHERE SubjectId = @SubjectId);
        DELETE FROM core.UserRoleAssignment WHERE UserId = @UserId;
        INSERT INTO core.UserRoleAssignment (UserId, RoleId, CompanyId, CreatedBy)
        SELECT @UserId, Id, NULL, 1 FROM core.Role WHERE Code = @Role;
        UPDATE ids.UserAccount
        SET PasswordHash = @PasswordHash, PasswordChangedAt = SYSUTCDATETIME(), MustChangePassword = 1, TwoFactorRequired = 0,
            TwoFactorEnabled = 0, AuthenticatorKeyEncrypted = NULL, Email = @UserName + N'@e2e.invalid', NormalizedEmail = UPPER(@UserName + N'@e2e.invalid'), AccessFailedCount = 0, LockoutEndAt = NULL, IsActive = 1,
            SecurityStamp = @SecurityStamp, ConcurrencyStamp = @ConcurrencyStamp
        WHERE SubjectId = @SubjectId;
        DELETE FROM ids.PasswordHistory WHERE UserAccountId = (SELECT Id FROM ids.UserAccount WHERE SubjectId = @SubjectId);
        UPDATE core.[User] SET IsActive = 1 WHERE SubjectId = @SubjectId;
        COMMIT;
        """, database);
    command.Parameters.AddWithValue("@UserName", userName);
    command.Parameters.AddWithValue("@Role", role);
    command.Parameters.AddWithValue("@PasswordHash", Erp.Security.Passwords.IdentityPasswordHasher.Hash(password));
    command.Parameters.AddWithValue("@SecurityStamp", Erp.Security.Passwords.AccountStamps.NewSecurityStamp());
    command.Parameters.AddWithValue("@ConcurrencyStamp", Erp.Security.Passwords.AccountStamps.NewConcurrencyStamp());
    await command.ExecuteNonQueryAsync(ct);
}

internal sealed record DevOptions(string Server, string Database, string Repo, string Instance, bool CreateAdmin, string? E2EUser, string? PasswordFile,
    string E2ERole, string? SampleData, string? DevSmtp = null, string? DevAnaf = null)
{
    public static DevOptions? Parse(string[] args)
    {
        string? Value(string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        var server = Value("--server");
        var database = Value("--database");
        var repo = Value("--repo");
        var e2eUser = Value("--e2e-user");
        var passwordFile = Value("--password-file");
        var e2eRole = Value("--e2e-role") ?? "STANDARD";
        var devSmtp = Value("--dev-smtp");
        if (devSmtp is not null && !System.Text.RegularExpressions.Regex.IsMatch(devSmtp, "^[A-Za-z0-9.-]+:[0-9]{1,5}$"))
        {
            return null;
        }

        // Doar un simulator local (http://localhost:<port>/...): baza de dezvoltare nu se indreapta spre alt server.
        var devAnaf = Value("--dev-anaf");
        if (devAnaf is not null && !System.Text.RegularExpressions.Regex.IsMatch(devAnaf, "^http://localhost:[0-9]{1,5}/[A-Za-z0-9/._-]+$"))
        {
            return null;
        }

        if (e2eUser is not null && (passwordFile is null || !System.Text.RegularExpressions.Regex.IsMatch(e2eUser, "^e2e\\.[a-z0-9.]+$")
            || e2eRole is not ("STANDARD" or "ADMIN")))
        {
            return null;
        }

        return server is null || database is null || repo is null
            ? null
            : new DevOptions(server, database, repo, Value("--instance") ?? "DEV", args.Contains("--create-admin"), e2eUser, passwordFile, e2eRole, Value("--sample-data"),
                devSmtp, devAnaf);
    }
}
