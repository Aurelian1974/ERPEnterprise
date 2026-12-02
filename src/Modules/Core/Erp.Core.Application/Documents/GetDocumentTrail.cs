using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Core.Application.Documents;

// Drumul documentului (02.01, 3.6.5; Achizitii A1, ecranul a1-03): documentele din amonte si din aval, din core.DocumentLink, pe firma curenta.

/// <summary>Drumul unui document in ambele sensuri. Numerele si datele documentelor le completeaza ecranul modulului care le detine.</summary>
[Module("Core")]
[AuthenticatedUser]
public sealed record GetDocumentTrail(string Module, string DocumentType, long DocumentId, bool IncludeInactive = false) : IQuery<DocumentTrail>;

public sealed class GetDocumentTrailValidator : AbstractValidator<GetDocumentTrail>
{
    public GetDocumentTrailValidator()
    {
        RuleFor(x => x.Module).NotEmpty().MaximumLength(10);
        RuleFor(x => x.DocumentType).NotEmpty().MaximumLength(40);
        RuleFor(x => x.DocumentId).GreaterThan(0);
    }
}

internal sealed class GetDocumentTrailHandler(IDocumentLinkService links) : IQueryHandler<GetDocumentTrail, DocumentTrail>
{
    public Task<DocumentTrail> Handle(GetDocumentTrail request, CancellationToken cancellationToken) =>
        links.GetTrailAsync(new DocumentRef(request.Module, request.DocumentType, request.DocumentId), cancellationToken, request.IncludeInactive);
}
