CREATE OR ALTER PROCEDURE fa.usp_AssetIntakeLine_SetIfrsExtra
    @CompanyId  int,
    @IntakeId   bigint,
    @Lines      nvarchar(max)
AS
BEGIN
    -- Partea din dobanda doar IFRS a investitiei pe fisele decontarii MFI-INC (02.15 M2 3.5, pasul M2.5b), scrisa de aplicatie chiar inaintea validarii, in tranzactia
    -- ei: liniile date primesc valoarea, celelalte 0. @Lines = JSON [{IntakeLineId, Amount}]. Intrarea e ciorna a firmei (65115).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM fa.AssetIntake WITH (UPDLOCK, HOLDLOCK) WHERE Id = @IntakeId AND CompanyId = @CompanyId AND [Status] = 1)
        THROW 65115, N'Intrarea nu mai este ciornă.', 1;

    UPDATE l SET IfrsExtraValue = ISNULL(r.Amount, 0)
    FROM fa.AssetIntakeLine AS l
    LEFT JOIN OPENJSON(@Lines) WITH (IntakeLineId bigint, Amount decimal(19,4)) AS r ON r.IntakeLineId = l.Id
    WHERE l.AssetIntakeId = @IntakeId;
END;
