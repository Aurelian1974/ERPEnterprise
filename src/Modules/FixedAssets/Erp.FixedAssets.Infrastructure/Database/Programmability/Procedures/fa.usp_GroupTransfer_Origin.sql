CREATE OR ALTER PROCEDURE fa.usp_GroupTransfer_Origin
    @CompanyId      int,
    @AssetIntakeId  bigint
AS
BEGIN
    -- Originea liniilor unei intrari MFI-GRP a firmei (02.15 M5 3.6, pasul M5.4; plan 5.1, E13): firma vanzatoare, iesirea IMF-GRP si fisa
    -- vanzatorului (numarul de inventar si denumirea). Numai citire; liniile fara sursa o linie de iesire lipsesc.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT il.Id AS IntakeLineId, c.Name AS SellerCompanyName, d.Number AS DisposalNumber, a.InventoryNumber, a.Name AS AssetName
    FROM fa.AssetIntakeLine AS il
    JOIN fa.AssetIntake AS i ON i.Id = il.AssetIntakeId
    JOIN fa.AssetDisposalLine AS dl ON dl.Id = il.SourceLineId AND dl.AssetDisposalId = il.SourceDocumentId
    JOIN fa.AssetDisposal AS d ON d.Id = dl.AssetDisposalId
    JOIN fa.Asset AS a ON a.Id = dl.AssetId
    JOIN core.Company AS c ON c.Id = d.CompanyId
    WHERE i.Id = @AssetIntakeId AND i.CompanyId = @CompanyId AND il.SourceDocumentType = 'FixedAssets.AssetDisposal'
    ORDER BY il.LineNumber;
END;
