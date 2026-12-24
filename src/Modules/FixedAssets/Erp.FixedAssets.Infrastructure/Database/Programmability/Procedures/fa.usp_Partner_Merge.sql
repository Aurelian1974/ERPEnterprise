CREATE OR ALTER PROCEDURE fa.usp_Partner_Merge
    @KeptPartnerId   int,
    @MergedPartnerId int,
    @UserId          int
AS
BEGIN
    -- SP-25, exceptie: unificare sau consumator de eveniment: lucreaza declarat pe toate firmele.
    -- Consumatorul PartenerUnificat in Mijloace fixe (02.01, 3.6 punctul 7, decizia D6; N5.4): intrarile, iesirile si operatiile cu obiecte de inventar
    -- ciorna (cu fisele lor ciorna si imputarile), plus proprietarul bunurilor tertilor aflate in evidenta, trec pe partenerul pastrat. Documentele
    -- validate, fisele inregistrate, costurile investitiilor si bunurile restituite raman pe cel unit. Idempotent: a doua rulare nu mai gaseste nimic.
    -- Cifrele (SP-29): Status = 1 ciorna (intrare, iesire, operatie), dar la fisa (fa.Asset) ciorna e 0; la bunul tertului 1 = in evidenta.
    -- Filtrul pe firme (core.Company, cateva randuri) lasa cautarea pe indecsii (CompanyId, partener, ...) (SQL-16c, migrarea 2026.12.287).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @K int = @KeptPartnerId, @M int = @MergedPartnerId, @Now datetime2(3) = SYSUTCDATETIME();

    UPDATE fa.AssetIntake SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] = 1;
    UPDATE fa.Asset SET SupplierPartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE CompanyId IN (SELECT Id FROM core.Company) AND SupplierPartnerId = @M AND [Status] = 0;
    UPDATE fa.AssetDisposal SET PartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE CompanyId IN (SELECT Id FROM core.Company) AND PartnerId = @M AND [Status] = 1;
    UPDATE c SET PartnerId = @K
    FROM fa.AssetDisposalCharge AS c
    JOIN fa.AssetDisposal AS d ON d.Id = c.AssetDisposalId
    WHERE c.PartnerId = @M AND d.[Status] = 1;
    UPDATE l SET ChargePartnerId = @K
    FROM fa.InUseOperationLine AS l
    JOIN fa.InUseOperation AS o ON o.Id = l.OperationId
    WHERE l.ChargePartnerId = @M AND o.[Status] = 1;
    UPDATE fa.ThirdPartyAsset SET OwnerPartnerId = @K, ModifiedAt = @Now, ModifiedBy = @UserId WHERE CompanyId IN (SELECT Id FROM core.Company) AND OwnerPartnerId = @M AND [Status] = 1;
END;
