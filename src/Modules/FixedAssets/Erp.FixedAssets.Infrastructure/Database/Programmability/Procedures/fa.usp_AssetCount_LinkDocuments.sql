CREATE OR ALTER PROCEDURE fa.usp_AssetCount_LinkDocuments
    @CompanyId  int,
    @Id         bigint,
    @Links      fa.AssetCountDocumentLinkList READONLY
AS
BEGIN
    -- Leaga ciornele generate la validare de rezolvarile lor (02.15 M7 2 regula 5; pasul M7.3), in tranzactia validarii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE r SET DocumentType = l.DocumentType, DocumentId = l.DocumentId
    FROM fa.AssetCountResolution AS r
    JOIN @Links AS l ON l.ResolutionId = r.Id
    JOIN fa.AssetCount AS a ON a.Id = r.AssetCountId
    WHERE r.AssetCountId = @Id AND a.CompanyId = @CompanyId;
END;
