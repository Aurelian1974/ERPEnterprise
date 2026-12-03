using Erp.Core.Contracts;
using Erp.Inventory.Contracts;
using Erp.Sales.Contracts;
using FluentValidation;

namespace Erp.Sales.Application.Agents;

/// <summary>O zona comerciala (V1 3.7), cu nivelul in arbore (1–3). IsUsed: codul nu se mai schimba (52014).</summary>
public sealed record SalesZoneDto(int Id, string Code, string Name, int? ParentZoneId, string? CountyCode, bool IsActive, byte Level, bool IsUsed, byte[] RowVersion);

/// <summary>Un agent de vanzari al firmei (V1 3.7).</summary>
public sealed record SalesAgentDto(int Id, string Code, string Name, int? UserId, string? UserName, int? EmployeeId, int? PartnerId, string? PartnerName,
    AgentKind AgentKind, int? ManagerAgentId, string? ManagerName, int? DefaultWarehouseId, decimal? MaxDiscountPct, int? CommissionSchemeId,
    DateOnly ValidFrom, DateOnly? ValidTo, bool IsActive, int OpenPortfolioRows, bool IsUsed, byte[] RowVersion);

/// <summary>Un rand de portofoliu: agentul si exact unul dintre client, zona sau grupa (V1 3.7).</summary>
public sealed record AgentPortfolioDto(int Id, int AgentId, string AgentCode, string AgentName, int? PartnerId, string? PartnerName, int? SalesZoneId,
    string? SalesZoneName, int? CustomerGroupId, string? CustomerGroupName, bool IsPrimary, int? SubstituteAgentId, string? SubstituteAgentName,
    DateOnly? SubstituteFrom, DateOnly? SubstituteTo, DateOnly ValidFrom, DateOnly? ValidTo, byte[] RowVersion);

public interface ISalesAgentStore
{
    Task<IReadOnlyList<SalesZoneDto>> ListZonesAsync(int companyId, CancellationToken ct);

    Task<SalesSaved> SaveZoneAsync(int companyId, SaveSalesZone zone, int userId, CancellationToken ct);

    Task<IReadOnlyList<SalesAgentDto>> ListAgentsAsync(int companyId, CancellationToken ct);

    Task<SalesSaved> SaveAgentAsync(int companyId, SaveSalesAgent agent, int userId, CancellationToken ct);

    Task<IReadOnlyList<AgentPortfolioDto>> ListPortfolioAsync(int companyId, int? agentId, int? partnerId, CancellationToken ct);

    Task<SalesSaved> SavePortfolioAsync(int companyId, SaveAgentPortfolio row, DateOnly today, int userId, CancellationToken ct);

    Task<int> ReassignAsync(int companyId, int fromAgentId, int toAgentId, DateOnly onDate, DateOnly today, int userId, CancellationToken ct);

    Task<AgentProposal> ProposeAsync(int companyId, int partnerId, int? deliveryPointId, int? userId, DateOnly onDate, CancellationToken ct);
}

/// <summary>Zonele comerciale ale firmei; le citesc toate ecranele care le propun.</summary>
[Module(SalesModule.Code)]
[AuthenticatedUser]
public sealed record GetSalesZones : IQuery<IReadOnlyList<SalesZoneDto>>;

/// <summary>Salveaza o zona comerciala (cel mult 3 niveluri, V1 3.7); nimic nu se sterge, o zona se dezactiveaza.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.AgentManage)]
[Audited("Sales.Zone.Save")]
public sealed record SaveSalesZone(int? Id, string Code, string Name, int? ParentZoneId, string? CountyCode, bool IsActive, byte[]? RowVersion)
    : ICommand<SalesSaved>;

/// <summary>Agentii de vanzari ai firmei; ii citesc toate ecranele care ii propun.</summary>
[Module(SalesModule.Code)]
[AuthenticatedUser]
public sealed record GetSalesAgents : IQuery<IReadOnlyList<SalesAgentDto>>;

/// <summary>Salveaza un agent (V1 3.7); un agent folosit nu se sterge, se dezactiveaza sau i se inchide perioada.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.AgentManage)]
[Audited("Sales.Agent.Save")]
public sealed record SaveSalesAgent(int? Id, string Code, string Name, int? UserId, int? EmployeeId, int? PartnerId, AgentKind AgentKind, int? ManagerAgentId,
    int? DefaultWarehouseId, decimal? MaxDiscountPct, int? CommissionSchemeId, DateOnly ValidFrom, DateOnly? ValidTo, bool IsActive, byte[]? RowVersion)
    : ICommand<SalesSaved>;

/// <summary>Randurile de portofoliu ale firmei, optional ale unui agent (titular sau inlocuitor) sau ale unui client.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.CustomerTermsView)]
public sealed record GetAgentPortfolio(int? AgentId = null, int? PartnerId = null) : IQuery<IReadOnlyList<AgentPortfolioDto>>;

/// <summary>Salveaza un rand de portofoliu (cel mult un principal pe client, zona si grupa in aceeasi perioada, 52010).</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.AgentManage)]
[Audited("Sales.Portfolio.Save")]
public sealed record SaveAgentPortfolio(int? Id, int AgentId, int? PartnerId, int? SalesZoneId, int? CustomerGroupId, bool IsPrimary, int? SubstituteAgentId,
    DateOnly? SubstituteFrom, DateOnly? SubstituteTo, DateOnly ValidFrom, DateOnly? ValidTo, byte[]? RowVersion) : ICommand<SalesSaved>;

/// <summary>Muta portofoliul deschis al unui agent la altul de la o data (istoricul ramane). Intoarce numarul de randuri mutate.</summary>
[Module(SalesModule.Code)]
[RequiresPermission(SalesPermissions.AgentManage)]
[Audited("Sales.Portfolio.Reassign")]
public sealed record ReassignAgentPortfolio(int FromAgentId, int ToAgentId, DateOnly OnDate) : ICommand<int>;

/// <summary>Agentul propus pe un document nou al clientului (V1 3.7); utilizatorul curent e luat in calcul daca e agent.</summary>
[Module(SalesModule.Code)]
[AuthenticatedUser]
public sealed record GetAgentProposal(int PartnerId, int? DeliveryPointId = null, DateOnly? OnDate = null) : IQuery<AgentProposal>;

internal sealed class SaveSalesZoneValidator : AbstractValidator<SaveSalesZone>
{
    public SaveSalesZoneValidator()
    {
        RuleFor(x => x.Code).NotEmpty().Matches("^[A-Za-z0-9_-]{1,20}$").WithMessage("Codul are 1–20 litere, cifre, „-” sau „_”.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Denumirea este obligatorie.").MaximumLength(100);
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SaveSalesAgentValidator : AbstractValidator<SaveSalesAgent>
{
    public SaveSalesAgentValidator()
    {
        RuleFor(x => x.Code).NotEmpty().Matches("^[A-Za-z0-9_-]{1,20}$").WithMessage("Codul are 1–20 litere, cifre, „-” sau „_”.");
        RuleFor(x => x.Name).NotEmpty().WithMessage("Numele agentului este obligatoriu.").MaximumLength(150);
        RuleFor(x => x.AgentKind).IsInEnum().WithMessage("Alegeți felul agentului.");
        RuleFor(x => x.UserId).NotNull().When(x => x.AgentKind != AgentKind.External).WithMessage("Alegeți utilizatorul agentului.");
        RuleFor(x => x.PartnerId).NotNull().When(x => x.AgentKind == AgentKind.External).WithMessage("Agentul extern are partenerul lui.");
        RuleFor(x => x.MaxDiscountPct).InclusiveBetween(0m, 100m).When(x => x.MaxDiscountPct is not null).WithMessage("Plafonul de discount este între 0 și 100%.");
        RuleFor(x => x.ValidTo).GreaterThanOrEqualTo(x => x.ValidFrom).When(x => x.ValidTo is not null).WithMessage("Sfârșitul perioadei este după început.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class SaveAgentPortfolioValidator : AbstractValidator<SaveAgentPortfolio>
{
    public SaveAgentPortfolioValidator()
    {
        RuleFor(x => x.AgentId).GreaterThan(0).WithMessage("Alegeți agentul.");
        RuleFor(x => x).Must(x => (x.PartnerId is null ? 0 : 1) + (x.SalesZoneId is null ? 0 : 1) + (x.CustomerGroupId is null ? 0 : 1) == 1)
            .WithName("PartnerId").WithMessage("Alegeți exact un client, o zonă sau o grupă.");
        RuleFor(x => x.ValidTo).GreaterThanOrEqualTo(x => x.ValidFrom).When(x => x.ValidTo is not null).WithMessage("Sfârșitul perioadei este după început.");
        RuleFor(x => x.SubstituteAgentId).NotEqual(x => x.AgentId).When(x => x.SubstituteAgentId is not null).WithMessage("Înlocuitorul este alt agent.");
        RuleFor(x => x.SubstituteFrom).NotNull().When(x => x.SubstituteAgentId is not null).WithMessage("Alegeți perioada înlocuirii.");
        RuleFor(x => x.SubstituteTo).NotNull().GreaterThanOrEqualTo(x => x.SubstituteFrom).When(x => x.SubstituteAgentId is not null)
            .WithMessage("Sfârșitul înlocuirii este după început.");
        RuleFor(x => x.RowVersion).NotNull().When(x => x.Id is not null).WithMessage("Lipsește versiunea înregistrării.");
    }
}

internal sealed class ReassignAgentPortfolioValidator : AbstractValidator<ReassignAgentPortfolio>
{
    public ReassignAgentPortfolioValidator()
    {
        RuleFor(x => x.ToAgentId).NotEqual(x => x.FromAgentId).WithMessage("Alegeți alt agent.");
    }
}

internal sealed class GetSalesZonesHandler(ISalesAgentStore store, ICurrentContext context) : IQueryHandler<GetSalesZones, IReadOnlyList<SalesZoneDto>>
{
    public Task<IReadOnlyList<SalesZoneDto>> Handle(GetSalesZones request, CancellationToken cancellationToken) => store.ListZonesAsync(context.CompanyId, cancellationToken);
}

internal sealed class SaveSalesZoneHandler(ISalesAgentStore store, ICurrentContext context, IAuditScope audit) : ICommandHandler<SaveSalesZone, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveSalesZone request, CancellationToken cancellationToken)
    {
        var zone = request with { Code = request.Code.Trim().ToUpperInvariant(), Name = request.Name.Trim(), CountyCode = string.IsNullOrWhiteSpace(request.CountyCode) ? null : request.CountyCode.Trim() };
        var saved = await store.SaveZoneAsync(context.CompanyId, zone, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Zone", saved.Id, zone with { RowVersion = null });
        return saved;
    }
}

internal sealed class GetSalesAgentsHandler(ISalesAgentStore store, ICurrentContext context) : IQueryHandler<GetSalesAgents, IReadOnlyList<SalesAgentDto>>
{
    public Task<IReadOnlyList<SalesAgentDto>> Handle(GetSalesAgents request, CancellationToken cancellationToken) => store.ListAgentsAsync(context.CompanyId, cancellationToken);
}

internal sealed class SaveSalesAgentHandler(ISalesAgentStore store, IWarehouseLookup warehouses, ICurrentContext context, IAuditScope audit)
    : ICommandHandler<SaveSalesAgent, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveSalesAgent request, CancellationToken cancellationToken)
    {
        await SalesWarehouses.EnsureAsync(warehouses, request.DefaultWarehouseId, context.CompanyId, "Gestiunea agentului", cancellationToken).ConfigureAwait(false);
        var agent = request with { Code = request.Code.Trim().ToUpperInvariant(), Name = request.Name.Trim() };
        var saved = await store.SaveAgentAsync(context.CompanyId, agent, context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Agent", saved.Id, agent with { RowVersion = null });
        return saved;
    }
}

internal sealed class GetAgentPortfolioHandler(ISalesAgentStore store, ICurrentContext context) : IQueryHandler<GetAgentPortfolio, IReadOnlyList<AgentPortfolioDto>>
{
    public Task<IReadOnlyList<AgentPortfolioDto>> Handle(GetAgentPortfolio request, CancellationToken cancellationToken) =>
        store.ListPortfolioAsync(context.CompanyId, request.AgentId, request.PartnerId, cancellationToken);
}

internal sealed class SaveAgentPortfolioHandler(ISalesAgentStore store, ICurrentContext context, IAuditScope audit, IOutbox outbox, TimeProvider time)
    : ICommandHandler<SaveAgentPortfolio, SalesSaved>
{
    public async Task<SalesSaved> Handle(SaveAgentPortfolio request, CancellationToken cancellationToken)
    {
        var saved = await store.SavePortfolioAsync(context.CompanyId, request, SalesDays.Today(time), context.UserId, cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Portfolio", saved.Id, request with { RowVersion = null });
        if (request.IsPrimary)
        {
            await outbox.EnqueueAsync(new PortofoliuAgentModificat(request.AgentId, request.PartnerId, request.SalesZoneId, request.CustomerGroupId, request.ValidFrom)
                { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        }

        return saved;
    }
}

internal sealed class ReassignAgentPortfolioHandler(ISalesAgentStore store, ICurrentContext context, IAuditScope audit, IOutbox outbox, TimeProvider time)
    : ICommandHandler<ReassignAgentPortfolio, int>
{
    public async Task<int> Handle(ReassignAgentPortfolio request, CancellationToken cancellationToken)
    {
        var moved = await store.ReassignAsync(context.CompanyId, request.FromAgentId, request.ToAgentId, request.OnDate, SalesDays.Today(time), context.UserId,
            cancellationToken).ConfigureAwait(false);
        audit.Describe("Sales.Portfolio.Reassign", request.FromAgentId, new { request.FromAgentId, request.ToAgentId, request.OnDate, Moved = moved });
        if (moved > 0)
        {
            await outbox.EnqueueAsync(new PortofoliuAgentModificat(request.ToAgentId, null, null, null, request.OnDate)
                { CompanyId = context.CompanyId, CorrelationId = context.CorrelationId }, cancellationToken).ConfigureAwait(false);
        }

        return moved;
    }
}

internal sealed class GetAgentProposalHandler(ISalesAgentStore store, ICurrentContext context, TimeProvider time) : IQueryHandler<GetAgentProposal, AgentProposal>
{
    public Task<AgentProposal> Handle(GetAgentProposal request, CancellationToken cancellationToken) =>
        store.ProposeAsync(context.CompanyId, request.PartnerId, request.DeliveryPointId, context.UserId, request.OnDate ?? SalesDays.Today(time), cancellationToken);
}
