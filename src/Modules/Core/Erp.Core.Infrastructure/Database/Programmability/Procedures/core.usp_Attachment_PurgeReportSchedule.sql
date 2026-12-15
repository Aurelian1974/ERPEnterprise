CREATE OR ALTER PROCEDURE core.usp_Attachment_PurgeReportSchedule
    @Before datetime2(3),
    @Take   int
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Retentia (02.01, 4.9; A4.3): un lot din fisierele trimise de programarile de rapoarte (EntityType = 'ReportSchedule'), create inainte de
    -- @Before (durata din Retention.Policy, implicit 30 de zile). Sunt copii ale unor rapoarte, nu documente fiscale. Un fisier al unui email
    -- inca netrimis ramane. Emailurile raman in istoric, fara fisier: legatura EmailMessageAttachment se sterge inaintea atasamentului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Ids TABLE (Id int NOT NULL PRIMARY KEY);
    INSERT INTO @Ids (Id)
    SELECT TOP (@Take) a.Id
    FROM core.Attachment AS a
    WHERE a.EntityType = 'ReportSchedule' AND a.CreatedAt < @Before
      AND NOT EXISTS (SELECT 1 FROM core.EmailMessageAttachment AS ea JOIN core.EmailMessage AS m ON m.Id = ea.EmailMessageId
                      WHERE ea.AttachmentId = a.Id AND m.Status = 1);

    DELETE ea FROM core.EmailMessageAttachment AS ea WHERE ea.AttachmentId IN (SELECT Id FROM @Ids);
    DELETE a FROM core.Attachment AS a WHERE a.Id IN (SELECT Id FROM @Ids);
    SELECT @@ROWCOUNT AS Deleted;
END;
