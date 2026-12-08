using System.Data;
using System.Text;
using Dapper;
using Erp.Core.Contracts;
using Erp.Integrations.Application.Companies;
using Erp.Integrations.Application.Connections;
using Erp.Integrations.Application.Settings;
using Erp.Integrations.Domain;
using Erp.Integrations.Infrastructure.Anaf;
using Microsoft.AspNetCore.DataProtection;

namespace Erp.Integrations.Infrastructure.Connections;

/// <summary>
/// Secretele conexiunilor ANAF (02.14, regula 2): criptate cu inelul de chei Data Protection al instalarii (cheile in baza, protejate cu certificatul
/// instalarii, Instalare 5.12). Scopul e versionat; un secret necitibil (alt inel de chei) se trateaza ca lipsa.
/// </summary>
public sealed class AnafSecretProtector(IDataProtectionProvider provider)
{
    private readonly IDataProtector protector = provider.CreateProtector("Erp.Integrations.AnafSecret.v1");

    public byte[] Protect(string value) => protector.Protect(Encoding.UTF8.GetBytes(value));

    public string? Unprotect(byte[]? value)
    {
        if (value is null)
        {
            return null;
        }

        try
        {
            return Encoding.UTF8.GetString(protector.Unprotect(value));
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }
}

/// <summary>Conexiunile ANAF prin intg.usp_AnafConnection_* (02.14, 3.1).</summary>
public sealed class AnafConnectionStore(IDbSession session, AnafSecretProtector secrets) : IAnafConnectionStore
{
    public async Task<IReadOnlyList<AnafConnectionDto>> ListAsync(int? id, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(Command("intg.usp_AnafConnection_List", new { Id = id }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AnafConnectionDto(r.Id, r.Name, (AnafEnvironment)r.Environment, r.ClientId, r.RedirectUri, (AnafConnectionStatus)r.Status,
            r.IsAuthorized, Utc(r.AccessTokenExpiresAt), Utc(r.RefreshTokenExpiresAt), r.AuthorizedByName, Utc(r.AuthorizedAt), r.CompanyCount, r.RowVersion))];
    }

    public Task<int> SaveAsync(SaveAnafConnection connection, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return session.Connection.QuerySingleAsync<int>(Command("intg.usp_AnafConnection_Save", new
        {
            connection.Id, Name = connection.Name.Trim(), Environment = (byte)connection.Environment, ClientId = connection.ClientId.Trim(),
            ClientSecretProtected = string.IsNullOrEmpty(connection.ClientSecret) ? null : secrets.Protect(connection.ClientSecret),
            RedirectUri = connection.RedirectUri.Trim(), connection.RowVersion, UserId = userId,
        }, ct));
    }

    public async Task<AnafCredentials?> GetCredentialsAsync(int id, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleOrDefaultAsync<CredentialsRow>(Command("intg.usp_AnafConnection_Credentials", new { Id = id }, ct))
            .ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        var access = secrets.Unprotect(row.AccessTokenProtected);
        var refresh = secrets.Unprotect(row.RefreshTokenProtected);
        return new AnafCredentials(row.Id, (AnafEnvironment)row.Environment, row.ClientId, secrets.Unprotect(row.ClientSecretProtected) ?? string.Empty,
            row.RedirectUri, access, access is null ? null : Utc(row.AccessTokenExpiresAt), refresh, refresh is null ? null : Utc(row.RefreshTokenExpiresAt),
            (AnafConnectionStatus)row.Status);
    }

    public Task SetTokensAsync(int id, AnafTokenSet tokens, DateTime? authorizedAt, AnafConnectionStatus status, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        return session.Connection.ExecuteAsync(Command("intg.usp_AnafConnection_SetTokens", new
        {
            Id = id, AccessTokenProtected = secrets.Protect(tokens.AccessToken), tokens.AccessTokenExpiresAt,
            RefreshTokenProtected = secrets.Protect(tokens.RefreshToken), tokens.RefreshTokenExpiresAt, tokens.AuthorizedByName, AuthorizedAt = authorizedAt,
            Status = (byte)status, UserId = userId,
        }, ct));
    }

    public Task SetStatusAsync(int id, AnafConnectionStatus status, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("intg.usp_AnafConnection_SetStatus", new { Id = id, Status = (byte)status, UserId = userId }, ct));

    public async Task<IReadOnlyList<AnafConnectionDue>> DueAsync(CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<DueRow>(Command("intg.usp_AnafConnection_Due", null, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AnafConnectionDue(r.Id, r.Name, (AnafConnectionStatus)r.Status, Utc(r.AccessTokenExpiresAt), Utc(r.RefreshTokenExpiresAt),
            r.CompanyId))];
    }

    internal static DateTime? Utc(DateTime? value) => value is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record ListRow(int Id, string Name, byte Environment, string ClientId, string RedirectUri, byte Status, bool IsAuthorized,
        DateTime? AccessTokenExpiresAt, DateTime? RefreshTokenExpiresAt, string? AuthorizedByName, DateTime? AuthorizedAt, int CompanyCount, byte[] RowVersion);

    private sealed record CredentialsRow(int Id, byte Environment, string ClientId, byte[] ClientSecretProtected, string RedirectUri, byte[]? AccessTokenProtected,
        DateTime? AccessTokenExpiresAt, byte[]? RefreshTokenProtected, DateTime? RefreshTokenExpiresAt, byte Status);

    private sealed record DueRow(int Id, string Name, byte Status, DateTime? AccessTokenExpiresAt, DateTime? RefreshTokenExpiresAt, int? CompanyId);
}

/// <summary>Firmele deservite prin intg.usp_AnafCompany_* (02.14, 3.2).</summary>
public sealed class AnafCompanyStore(IDbSession session) : IAnafCompanyStore
{
    public async Task<IReadOnlyList<AnafServedCompanyDto>> ListAsync(CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<Row>(new CommandDefinition("intg.usp_AnafCompany_List", null, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AnafServedCompanyDto(r.CompanyId, r.CompanyName, r.FiscalCode, r.ConnectionId, r.ConnectionName, r.EInvoiceSendEnabled,
            r.EInvoiceInboxEnabled, r.ETransportEnabled, AnafConnectionStore.Utc(r.InboxSyncedUntil), r.RowVersion))];
    }

    public Task SaveAsync(int companyId, SaveAnafCompany company, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(company);
        return session.Connection.ExecuteAsync(new CommandDefinition("intg.usp_AnafCompany_Save", new
        {
            CompanyId = companyId, company.ConnectionId, company.EInvoiceSendEnabled, company.EInvoiceInboxEnabled, company.ETransportEnabled,
            company.RowVersion, UserId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }

    private sealed record Row(int CompanyId, string CompanyName, string FiscalCode, int? ConnectionId, string? ConnectionName, bool EInvoiceSendEnabled,
        bool EInvoiceInboxEnabled, bool ETransportEnabled, DateTime? InboxSyncedUntil, byte[]? RowVersion);
}

/// <summary>Setarile Integrarilor prin intg.usp_IntegrationSettings_* (02.14, 7).</summary>
public sealed class IntegrationSettingsStore(IDbSession session) : IIntegrationSettingsStore
{
    public Task<IntegrationSettingsDto> GetAsync(CancellationToken ct) =>
        session.Connection.QuerySingleAsync<IntegrationSettingsDto>(new CommandDefinition("intg.usp_IntegrationSettings_Get", null, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct));

    public Task SaveAsync(SaveIntegrationSettings settings, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return session.Connection.ExecuteAsync(new CommandDefinition("intg.usp_IntegrationSettings_Save", new
        {
            settings.CallsPerMinute, settings.AccessRefreshDays, settings.ReauthorizeAlertDays, settings.MaxAttempts, settings.JavaPath,
            settings.DukIntegratorFolder, settings.DukTimeoutSeconds, settings.RowVersion, UserId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }
}

/// <summary>Jurnalul apelurilor prin intg.usp_AnafCallLog_Add (4.2).</summary>
public sealed class AnafCallLog(IDbSession session) : IAnafCallLog
{
    public Task AddAsync(AnafCallRecord call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        return session.Connection.ExecuteAsync(new CommandDefinition("intg.usp_AnafCallLog_Add", call, session.Transaction,
            commandType: CommandType.StoredProcedure, cancellationToken: ct));
    }
}
