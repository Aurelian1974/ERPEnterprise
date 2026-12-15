CREATE OR ALTER PROCEDURE intg.usp_AnafRequest_SetPayload
    @Id                  bigint,
    @PayloadAttachmentId int
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Fisierul de trimis al cererii (02.14, 3.3), ca atasament al cererii, in aceeasi tranzactie cu punerea in coada. 55102 cerere inexistenta.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE intg.AnafRequest SET PayloadAttachmentId = @PayloadAttachmentId WHERE Id = @Id;
    IF @@ROWCOUNT = 0
        THROW 55102, N'Cererea către ANAF nu există.', 1;
END;
