CREATE OR ALTER PROCEDURE core.usp_DocumentLink_DeactivatedBy
    @CompanyId                 int,
    @DeactivatedByDocumentType varchar(40),
    @DeactivatedByDocumentId   bigint
AS
BEGIN
    -- Legaturile inactive (State = 0) dezactivate de un document (02.01, 3.6.2; R210): cele pe care core.usp_DocumentLink_Reactivate le-ar readuce.
    -- Serviciul le citeste ca sa blocheze sursele si sa ceara modulelor cantitatile liniilor sursa, inaintea verificarii disponibilului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id, d.SourceModule, d.SourceDocumentType, d.SourceDocumentId, d.SourceLineId, d.DestModule, d.DestDocumentType, d.DestDocumentId, d.DestLineId,
           d.TransactionTypeId, d.ConsumptionGroup, d.Qty, d.Amount, d.AmountRon
    FROM core.DocumentLink AS d
    WHERE d.CompanyId = @CompanyId AND d.DeactivatedByDocumentType = @DeactivatedByDocumentType AND d.DeactivatedByDocumentId = @DeactivatedByDocumentId
      AND d.State = 0
    ORDER BY d.SourceDocumentType, d.SourceDocumentId, d.SourceLineId, d.Id;
END;
