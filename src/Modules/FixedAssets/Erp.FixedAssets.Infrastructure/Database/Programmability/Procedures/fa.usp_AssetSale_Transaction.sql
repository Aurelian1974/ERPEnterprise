CREATE OR ALTER PROCEDURE fa.usp_AssetSale_Transaction
    @CompanyId  int,
    @PartnerId  int = NULL
AS
BEGIN
    -- Tranzactia iesirii facturii FV-MF (02.15 M5 3.2, 3.6; pasii M5.3, M5.4): catre o firma a grupului (core.Partner.IntraGroupCompanyId) transferul
    -- in grup Disposal.IntraGroup (IMF-GRP), altfel vanzarea Disposal.Sale (IMF-VZ); activa, a firmei sau comuna, cea a firmei inaintea celei comune.
    -- Nu depinde de drepturile operatorului de facturare: iesirea e efectul validarii facturii. 65650: partenerul de grup este chiar firma vanzatoare.
    -- Intoarce tranzactia, felul iesirii si firma primitoare; nimic daca tranzactia lipseste.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @GroupCompanyId int = (SELECT IntraGroupCompanyId FROM core.Partner WHERE Id = @PartnerId);
    IF @GroupCompanyId = @CompanyId
        THROW 65650, N'Partenerul facturii este chiar firma vânzătoare: transferul în grup se face către altă firmă a grupului.', 1;

    SELECT TOP (1) Id, CASE WHEN @GroupCompanyId IS NULL THEN 'SALE' ELSE 'GROUP' END AS DisposalKind, @GroupCompanyId AS GroupCompanyId
    FROM core.TransactionType
    WHERE DocumentType = 'FixedAssets.AssetDisposal' AND IsActive = 1 AND (CompanyId IS NULL OR CompanyId = @CompanyId)
      AND Behavior = CASE WHEN @GroupCompanyId IS NULL THEN 'Disposal.Sale' ELSE 'Disposal.IntraGroup' END
    ORDER BY CompanyKey DESC, Id;
END;
