using Erp.Core.Contracts;
using Erp.Integrations.Domain;
using FluentValidation;

namespace Erp.Integrations.Application.Connections;

/// <summary>Conexiunea ANAF fara secrete (02.14, 3.1, regula 2): secretul si token-urile nu ies niciodata prin API.</summary>
public sealed record AnafConnectionDto(int Id, string Name, AnafEnvironment Environment, string ClientId, string RedirectUri, AnafConnectionStatus Status,
    bool IsAuthorized, DateTime? AccessTokenExpiresAt, DateTime? RefreshTokenExpiresAt, string? AuthorizedByName, DateTime? AuthorizedAt, int CompanyCount,
    byte[] RowVersion);

/// <summary>Datele de autentificare decriptate, doar pentru clientul OAuth si clientul HTTP ANAF (Infrastructure). ToString nu arata secretele.</summary>
public sealed record AnafCredentials(int Id, AnafEnvironment Environment, string ClientId, string ClientSecret, string RedirectUri, string? AccessToken,
    DateTime? AccessTokenExpiresAt, string? RefreshToken, DateTime? RefreshTokenExpiresAt, AnafConnectionStatus Status)
{
    public override string ToString() => $"AnafCredentials {{ Id = {Id}, Environment = {Environment}, Status = {Status} }}";
}

/// <summary>Token-urile primite de la ANAF (4.1 pasii 3-4). AuthorizedByName: din token, daca e prezent. ToString nu arata token-urile.</summary>
public sealed record AnafTokenSet(string AccessToken, DateTime AccessTokenExpiresAt, string RefreshToken, DateTime RefreshTokenExpiresAt, string? AuthorizedByName)
{
    public override string ToString() => $"AnafTokenSet {{ AccessTokenExpiresAt = {AccessTokenExpiresAt:O}, RefreshTokenExpiresAt = {RefreshTokenExpiresAt:O} }}";
}

/// <summary>O conexiune autorizata pentru jobul de reimprospatare, cu firma in contextul careia ruleaza.</summary>
public sealed record AnafConnectionDue(int Id, string Name, AnafConnectionStatus Status, DateTime? AccessTokenExpiresAt, DateTime? RefreshTokenExpiresAt,
    int? CompanyId);

/// <summary>Accesul la conexiuni (intg.usp_AnafConnection_*). Implementarea cripteaza si decripteaza secretele cu Data Protection (regula 2).</summary>
public interface IAnafConnectionStore
{
    Task<IReadOnlyList<AnafConnectionDto>> ListAsync(int? id, CancellationToken ct);

    Task<int> SaveAsync(SaveAnafConnection connection, int userId, CancellationToken ct);

    Task<AnafCredentials?> GetCredentialsAsync(int id, CancellationToken ct);

    Task SetTokensAsync(int id, AnafTokenSet tokens, DateTime? authorizedAt, AnafConnectionStatus status, int userId, CancellationToken ct);

    Task SetStatusAsync(int id, AnafConnectionStatus status, int userId, CancellationToken ct);

    Task<IReadOnlyList<AnafConnectionDue>> DueAsync(CancellationToken ct);
}

/// <summary>Serverul OAuth ANAF (logincert.anaf.ro, 4.1, 9.1); implementat in Infrastructure, apelat doar in afara tranzactiilor.</summary>
public interface IAnafOAuthClient
{
    /// <summary>Adresa la care e trimis browserul pentru alegerea certificatului (4.1 pasul 2).</summary>
    Uri AuthorizeUrl(AnafCredentials credentials, string state);

    /// <summary>Schimba codul pe token-uri (4.1 pasul 3); refuzul ANAF: 55003, ANAF indisponibil: 55009.</summary>
    Task<AnafTokenSet> ExchangeCodeAsync(AnafCredentials credentials, string code, CancellationToken ct);

    /// <summary>Token-uri noi cu token-ul de reimprospatare (4.1 pasul 4); refuzul ANAF: 55003.</summary>
    Task<AnafTokenSet> RefreshAsync(AnafCredentials credentials, CancellationToken ct);
}

[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.ConnectionView)]
public sealed record ListAnafConnections : IQuery<IReadOnlyList<AnafConnectionDto>>;

/// <summary>
/// Creeaza (Id null) sau modifica conexiunea (4.1 pasul 1). ClientSecret null la modificare = pastreaza secretul; alt secret, client, mediu sau adresa
/// de callback anuleaza autorizarea. Nume folosit: 55005; versiune diferita: 55006.
/// </summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.ConnectionManage)]
[Audited("Intg.AnafConnection.Save")]
public sealed record SaveAnafConnection(int? Id, string Name, AnafEnvironment Environment, string ClientId, string? ClientSecret, string RedirectUri,
    byte[]? RowVersion) : ICommand<AnafConnectionDto>
{
    public override string ToString() => $"SaveAnafConnection {{ Id = {Id}, Name = {Name}, Environment = {Environment} }}";
}

/// <summary>Dezactiveaza conexiunea (trimiterile raman in coada) sau o reactiveaza.</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.ConnectionManage)]
[Audited("Intg.AnafConnection.SetEnabled")]
public sealed record SetAnafConnectionEnabled(int Id, bool Enabled) : ICommand<AnafConnectionDto>;

/// <summary>Inceputul autorizarii (4.1 pasul 2): adresa ANAF cu „state” semnat, valabil 10 minute, legat de utilizator si conexiune.</summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.ConnectionManage)]
public sealed record StartAnafAuthorization(int ConnectionId) : IQuery<AnafAuthorizationStartDto>;

public sealed record AnafAuthorizationStartDto(string AuthorizeUrl);

/// <summary>
/// Callback-ul autorizarii (4.1 pasul 3): verifica „state” (55002), schimba codul pe token-uri la ANAF si le salveaza prin <see cref="StoreAnafTokens"/>.
/// Este interogare pentru ca apelul HTTP nu are voie in tranzactia comenzii (regula 3); scrierea are propria tranzactie si propriul audit.
/// </summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.ConnectionManage)]
public sealed record CompleteAnafAuthorization(string? Code, string? State) : IQuery<AnafConnectionDto>
{
    public override string ToString() => "CompleteAnafAuthorization { }";
}

/// <summary>
/// Salveaza token-urile noi, criptate, si starea dupa expirarea refresh-ului (4.1 pasii 3-4). Authorization: la autorizare se retine cine si cand.
/// Auditul arata doar expirarile, niciodata token-urile (I1-A1).
/// </summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.ConnectionManage)]
[Audited("Intg.AnafConnection.Tokens")]
public sealed record StoreAnafTokens(int ConnectionId, AnafTokenSet Tokens, bool Authorization) : ICommand<AnafConnectionDto>
{
    public override string ToString() => $"StoreAnafTokens {{ ConnectionId = {ConnectionId}, Authorization = {Authorization} }}";
}

/// <summary>
/// Starea conexiunii dupa expirarea refresh-ului (3.1, 4.8): sub ReauthorizeAlertDays „Expira curand”, dupa expirare „Expirata”; administratorii firmei curente
/// primesc notificarea o data pe zi, iar trecerea in alta stare publica <c>ConexiuneAnafExpira</c>. Intoarce starea.
/// </summary>
[Module(IntegrationsModule.Code)]
[RequiresPermission(IntegrationsPermissions.ConnectionManage)]
public sealed record EvaluateAnafConnection(int ConnectionId) : ICommand<AnafConnectionStatus>;

internal sealed class SaveAnafConnectionValidator : AbstractValidator<SaveAnafConnection>
{
    public SaveAnafConnectionValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Environment).IsInEnum();
        RuleFor(x => x.ClientId).NotEmpty().MaximumLength(200);
        RuleFor(x => x.ClientSecret).NotEmpty().When(x => x.Id is null).WithMessage("Secretul clientului este obligatoriu la crearea conexiunii.");
        RuleFor(x => x.ClientSecret).MaximumLength(500);
        RuleFor(x => x.RedirectUri).NotEmpty().MaximumLength(400)
            .Must(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            .WithMessage("Adresa de callback trebuie să fie o adresă https completă, exact cea declarată la ANAF.");
        RuleFor(x => x.RowVersion).NotEmpty().When(x => x.Id is not null);
    }
}

internal sealed class ListAnafConnectionsHandler(IAnafConnectionStore store) : IQueryHandler<ListAnafConnections, IReadOnlyList<AnafConnectionDto>>
{
    public Task<IReadOnlyList<AnafConnectionDto>> Handle(ListAnafConnections request, CancellationToken cancellationToken) =>
        store.ListAsync(null, cancellationToken);
}

internal sealed class SaveAnafConnectionHandler(IAnafConnectionStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveAnafConnection, AnafConnectionDto>
{
    public async Task<AnafConnectionDto> Handle(SaveAnafConnection request, CancellationToken cancellationToken)
    {
        var id = await store.SaveAsync(request, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Intg.AnafConnection", id, new
        {
            request.Name, request.Environment, request.ClientId, request.RedirectUri, SecretChanged = !string.IsNullOrEmpty(request.ClientSecret),
        });
        return await AnafConnectionLookup.GetAsync(store, id, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SetAnafConnectionEnabledHandler(IAnafConnectionStore store, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SetAnafConnectionEnabled, AnafConnectionDto>
{
    public async Task<AnafConnectionDto> Handle(SetAnafConnectionEnabled request, CancellationToken cancellationToken)
    {
        await store.SetStatusAsync(request.Id, request.Enabled ? AnafConnectionStatus.Active : AnafConnectionStatus.Disabled, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        audit.Describe("Intg.AnafConnection", request.Id, new { request.Enabled });
        return await AnafConnectionLookup.GetAsync(store, request.Id, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class StartAnafAuthorizationHandler(IAnafConnectionStore store, IAnafOAuthClient oauth, IPayloadSigner signer, ICurrentContext context,
    TimeProvider clock) : IQueryHandler<StartAnafAuthorization, AnafAuthorizationStartDto>
{
    public async Task<AnafAuthorizationStartDto> Handle(StartAnafAuthorization request, CancellationToken cancellationToken)
    {
        var credentials = await store.GetCredentialsAsync(request.ConnectionId, cancellationToken).ConfigureAwait(false)
            ?? throw AnafConnectionLookup.NotFound();
        if (credentials.Status == AnafConnectionStatus.Disabled)
        {
            throw new ErpException(ErpErrorKind.Conflict, IntegrationsErrors.ConnectionExpired, "Conexiunea ANAF este dezactivată; activați-o înainte de autorizare.");
        }

        var state = AnafAuthorizationState.Create(signer, credentials.Id, context.UserId, clock.GetUtcNow().UtcDateTime.Add(AnafTokenRules.StateLifetime));
        return new AnafAuthorizationStartDto(oauth.AuthorizeUrl(credentials, state).AbsoluteUri);
    }
}

internal sealed class CompleteAnafAuthorizationHandler(IAnafConnectionStore store, IAnafOAuthClient oauth, IPayloadSigner signer, ICurrentContext context,
    TimeProvider clock, MediatR.ISender sender) : IQueryHandler<CompleteAnafAuthorization, AnafConnectionDto>
{
    public async Task<AnafConnectionDto> Handle(CompleteAnafAuthorization request, CancellationToken cancellationToken)
    {
        var connectionId = AnafAuthorizationState.Read(signer, request.State, context.UserId, clock.GetUtcNow().UtcDateTime);
        if (string.IsNullOrWhiteSpace(request.Code))
        {
            throw new ErpException(ErpErrorKind.Conflict, IntegrationsErrors.OAuthRefused, "ANAF nu a trimis codul de autorizare (autorizarea a fost anulată).");
        }

        var credentials = await store.GetCredentialsAsync(connectionId, cancellationToken).ConfigureAwait(false) ?? throw AnafConnectionLookup.NotFound();
        var tokens = await oauth.ExchangeCodeAsync(credentials, request.Code, cancellationToken).ConfigureAwait(false);
        return await sender.Send(new StoreAnafTokens(connectionId, tokens, Authorization: true), cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class StoreAnafTokensHandler(IAnafConnectionStore store, Settings.IIntegrationSettingsStore settings, ICurrentContext context, IAuditScope audit,
    IOutbox outbox, TimeProvider clock) : ICommandHandler<StoreAnafTokens, AnafConnectionDto>
{
    public async Task<AnafConnectionDto> Handle(StoreAnafTokens request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var current = await settings.GetAsync(cancellationToken).ConfigureAwait(false);
        var before = await AnafConnectionLookup.GetAsync(store, request.ConnectionId, cancellationToken).ConfigureAwait(false);
        var status = AnafTokenRules.StatusFor(request.Tokens.RefreshTokenExpiresAt, now, current.ReauthorizeAlertDays);
        await store.SetTokensAsync(request.ConnectionId, request.Tokens, request.Authorization ? now : null, status, context.UserId, cancellationToken)
            .ConfigureAwait(false);
        // Reimprospatarea fara refresh nou poate duce conexiunea direct in „Expira curand”: trecerea se anunta aici, ca in EvaluateAnafConnection.
        if (status != AnafConnectionStatus.Active && status != before.Status)
        {
            await outbox.EnqueueAsync(new Contracts.ConexiuneAnafExpira(request.ConnectionId, request.Tokens.RefreshTokenExpiresAt), cancellationToken)
                .ConfigureAwait(false);
        }

        audit.Describe("Intg.AnafConnection", request.ConnectionId, new
        {
            request.Authorization, request.Tokens.AccessTokenExpiresAt, request.Tokens.RefreshTokenExpiresAt, Status = status,
        });
        return await AnafConnectionLookup.GetAsync(store, request.ConnectionId, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class EvaluateAnafConnectionHandler(IAnafConnectionStore store, Settings.IIntegrationSettingsStore settings, ICurrentContext context,
    INotificationService notifications, IOutbox outbox, TimeProvider clock) : ICommandHandler<EvaluateAnafConnection, AnafConnectionStatus>
{
    /// <summary>Tipul notificarii din catalogul Nucleului (Erp.Core.Application NotificationTypes.AnafConnectionExpiring).</summary>
    internal const string NotificationType = "Intg.ConnectionExpiring";

    public async Task<AnafConnectionStatus> Handle(EvaluateAnafConnection request, CancellationToken cancellationToken)
    {
        var connection = await AnafConnectionLookup.GetAsync(store, request.ConnectionId, cancellationToken).ConfigureAwait(false);
        if (!connection.IsAuthorized || connection.RefreshTokenExpiresAt is not { } refreshExpiresAt
            || connection.Status is AnafConnectionStatus.Disabled or AnafConnectionStatus.Unauthorized)
        {
            return connection.Status;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var current = await settings.GetAsync(cancellationToken).ConfigureAwait(false);
        var status = AnafTokenRules.StatusFor(refreshExpiresAt, now, current.ReauthorizeAlertDays);
        // Inapoi la „Activa” se ajunge doar prin token-uri noi (StoreAnafTokens), nu prin evaluare.
        if (status != connection.Status && status != AnafConnectionStatus.Active)
        {
            await store.SetStatusAsync(connection.Id, status, context.UserId, cancellationToken).ConfigureAwait(false);
            await outbox.EnqueueAsync(new Contracts.ConexiuneAnafExpira(connection.Id, refreshExpiresAt), cancellationToken).ConfigureAwait(false);
        }

        if (status != AnafConnectionStatus.Active)
        {
            var days = Math.Max(0, (int)Math.Ceiling((refreshExpiresAt - now).TotalDays));
            var title = status == AnafConnectionStatus.Expired
                ? $"Conexiunea ANAF „{connection.Name}” a expirat"
                : $"Conexiunea ANAF „{connection.Name}” expiră în {days} zile";
            await notifications.NotifyRoleAsync(context.CompanyId, "ADMIN", new NotificationDto(NotificationType, title,
                "Reautorizați aplicația din Configurare › Integrări ANAF, cu certificatul SPV al reprezentantului.", "/admin/config/integrari-anaf",
                "Intg.AnafConnection", connection.Id, $"intg-connection-{connection.Id}-{DateOnly.FromDateTime(now):yyyyMMdd}"), cancellationToken)
                .ConfigureAwait(false);
        }

        return status;
    }
}

internal static class AnafConnectionLookup
{
    public static ErpException NotFound() => new(ErpErrorKind.NotFound, IntegrationsErrors.ConnectionNotFound, "Conexiunea ANAF nu există.");

    public static async Task<AnafConnectionDto> GetAsync(IAnafConnectionStore store, int id, CancellationToken ct) =>
        (await store.ListAsync(id, ct).ConfigureAwait(false)).FirstOrDefault() ?? throw NotFound();
}

/// <summary>„state” al autorizarii (4.1 pasul 2): conexiunea, utilizatorul si expirarea, semnate cu Data Protection; altul, expirat sau alterat: 55002.</summary>
internal static class AnafAuthorizationState
{
    public const string Purpose = "Intg.AnafOAuthState.v1";

    public static string Create(IPayloadSigner signer, int connectionId, int userId, DateTime expiresAt) =>
        signer.Protect(Purpose, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{connectionId}|{userId}|{expiresAt.Ticks}"));

    public static int Read(IPayloadSigner signer, string? state, int userId, DateTime now)
    {
        var payload = string.IsNullOrEmpty(state) ? null : signer.Unprotect(Purpose, state);
        var parts = payload?.Split('|');
        if (parts is not { Length: 3 }
            || !int.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out var connectionId)
            || !int.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var stateUser) || stateUser != userId
            || !long.TryParse(parts[2], System.Globalization.CultureInfo.InvariantCulture, out var ticks) || new DateTime(ticks, DateTimeKind.Utc) < now)
        {
            throw new ErpException(ErpErrorKind.Validation, IntegrationsErrors.OAuthStateInvalid,
                "Autorizarea ANAF nu poate fi verificată (cerere expirată sau începută de alt utilizator). Reluați „Conectează la ANAF”.");
        }

        return connectionId;
    }
}
