CREATE OR ALTER PROCEDURE core.usp_Notification_DigestMarkSent
    @Ids nvarchar(max)
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Notificarile (JSON cu id-uri) intrate intr-un rezumat trimis trec din „in asteptare” (2) in „trimis” (3), in aceeasi tranzactie cu emailul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE core.Notification SET EmailMode = 3
    WHERE EmailMode = 2 AND Id IN (SELECT CAST(j.value AS bigint) FROM OPENJSON(@Ids) AS j);
    SELECT @@ROWCOUNT AS Changed;
END;
