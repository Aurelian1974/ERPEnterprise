using Erp.Core.Contracts;

namespace Erp.Purchasing.Application;

/// <summary>
/// Tranzactia unui document creat direct, fara surse (comanda, avizul, NIR-ul manual): aceleasi reguli ca la generare (Nucleu 3.6.5, 50041/50042),
/// plus modul manual. Generarea le verifica in validatorul comun al Nucleului; salvarea directa trecea doar prin procedura, care nu stie de drepturile
/// pe roluri, deci un utilizator putea folosi o tranzactie restransa pentru el sau una „din surse” fara legaturi.
/// </summary>
public static class ManualTransactions
{
    /// <summary>Tranzacția livrată cu un cod anume (FF-EF, FF-REC, NIR-FF), dacă e activă și permisă utilizatorului; altfel 53009.</summary>
    public static async Task<TransactionTypeDto> ByCodeAsync(ITransactionTypeService transactions, int companyId, string documentType, string code, CancellationToken ct) =>
        (await transactions.ListForUserAsync(companyId, documentType, ct).ConfigureAwait(false)).FirstOrDefault(t => t.Code == code && t.IsActive)
        ?? throw new ErpException(ErpErrorKind.Conflict, "PURCH_NO_ACTIVE_TRANSACTION", $"Tranzacția {code} nu este activă sau nu vă este permisă.");

    /// <summary>
    /// Tranzactia aleasa, daca e activa in firma, manuala, pe tipul de document si permisa utilizatorului; fara alegere, implicita lui (sau prima manuala
    /// permisa). Nicio tranzactie manuala permisa: 53009.
    /// </summary>
    public static async Task<TransactionTypeDto> RequireAsync(ITransactionTypeService transactions, int companyId, int? transactionTypeId, string documentType,
        CancellationToken ct)
    {
        var visible = await transactions.ListForUserAsync(companyId, documentType, ct).ConfigureAwait(false);
        if (transactionTypeId is not { } id)
        {
            var manual = visible.Where(t => t.Mode == TransactionMode.Manual).ToList();
            return manual.FirstOrDefault(t => t.IsDefault) ?? manual.FirstOrDefault()
                ?? throw new ErpException(ErpErrorKind.Conflict, "PURCH_NO_ACTIVE_TRANSACTION",
                    "Nu aveți nicio tranzacție manuală activă pentru acest tip de document.");
        }

        var transaction = await transactions.GetAsync(id, ct).ConfigureAwait(false);
        if (!transaction.IsActive || (transaction.CompanyId is { } owner && owner != companyId))
        {
            throw ErpException.Conflict(DocumentLinkErrorCodes.TransactionTypeInactive, $"Tranzacția {transaction.Code} este inactivă sau nu aparține firmei curente.");
        }

        if (!string.Equals(transaction.DocumentType, documentType, StringComparison.Ordinal) || transaction.Mode != TransactionMode.Manual)
        {
            throw ErpException.Conflict(DocumentLinkErrorCodes.SourceTypeNotAllowed,
                $"Tranzacția {transaction.Code} nu este o tranzacție manuală pentru acest document; documentele din surse se creează prin generare.");
        }

        if (visible.All(t => t.Id != transaction.Id))
        {
            throw new ErpException(ErpErrorKind.Forbidden, DocumentLinkErrorCodes.TransactionNotAllowed, $"Nu aveți dreptul să folosiți tranzacția {transaction.Code}.");
        }

        return transaction;
    }
}
