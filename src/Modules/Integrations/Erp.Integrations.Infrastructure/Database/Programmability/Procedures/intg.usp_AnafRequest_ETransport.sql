CREATE OR ALTER PROCEDURE intg.usp_AnafRequest_ETransport
    @Id        bigint = NULL,
    @CompanyId int = NULL,
    @Uit       varchar(16) = NULL
AS
BEGIN
    -- Cererile e-Transport (02.14, 4.7): cu @Id, cererea; cu firma si UIT, ultima notificare sau corectie prelucrata a UIT-ului (declaratia in vigoare,
    -- baza corectiei urmatoare), cu fisierul ei.
    -- SP-25, exceptie: cu @Id, cererea o citesc consumatorii si joburile ANAF, care lucreaza pe toate firmele si isi iau firma din rezultat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Id IS NOT NULL
        SELECT r.Id, r.RequestId, r.CompanyId, r.Kind, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.Uit, r.UitValidUntil, r.PayloadAttachmentId
        FROM intg.AnafRequest AS r
        WHERE r.Id = @Id AND r.Kind BETWEEN 3 AND 7;
    ELSE
        SELECT TOP (1) r.Id, r.RequestId, r.CompanyId, r.Kind, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.Uit, r.UitValidUntil,
               r.PayloadAttachmentId
        FROM intg.AnafRequest AS r
        WHERE r.CompanyId = @CompanyId AND r.Uit = @Uit AND r.Kind IN (3, 4) AND r.Status = 3
        ORDER BY r.Id DESC;
END;
