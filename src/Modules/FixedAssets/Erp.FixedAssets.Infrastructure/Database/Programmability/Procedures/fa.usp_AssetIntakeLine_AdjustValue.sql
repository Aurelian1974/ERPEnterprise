CREATE OR ALTER PROCEDURE fa.usp_AssetIntakeLine_AdjustValue
    @CompanyId  int,
    @UserId     int,
    @Lines      nvarchar(max)
AS
BEGIN
    -- Diferenta de pret NIR -> factura pe o intrare inca in ciorna (02.15 M2.4b): valoarea de intrare a liniilor creste (sau scade) cu partea fiecarei fise; jurnalul se
    -- scrie abia la validare. @Lines = JSON [{IntakeLineId, Amount}].
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Rows TABLE (IntakeLineId bigint NOT NULL PRIMARY KEY, Amount decimal(19,4) NOT NULL);
    INSERT INTO @Rows (IntakeLineId, Amount)
    SELECT IntakeLineId, SUM(Amount)
    FROM OPENJSON(@Lines) WITH (IntakeLineId bigint, Amount decimal(19,4))
    GROUP BY IntakeLineId;

    IF EXISTS (SELECT 1 FROM @Rows AS r
               WHERE NOT EXISTS (SELECT 1 FROM fa.AssetIntakeLine AS l JOIN fa.AssetIntake AS i ON i.Id = l.AssetIntakeId
                                 WHERE l.Id = r.IntakeLineId AND i.CompanyId = @CompanyId AND i.[Status] = 1))
        THROW 65115, N'Intrarea nu mai este ciornă; diferența de preț se aplică fișelor validate.', 1;
    IF EXISTS (SELECT 1 FROM @Rows AS r JOIN fa.AssetIntakeLine AS l ON l.Id = r.IntakeLineId WHERE l.IntakeValue + r.Amount < 0)
        THROW 65116, N'Diferența de preț ar face negativă valoarea de intrare a unei fișe.', 1;

    UPDATE l SET IntakeValue = l.IntakeValue + r.Amount
    FROM fa.AssetIntakeLine AS l JOIN @Rows AS r ON r.IntakeLineId = l.Id;

    UPDATE i SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.AssetIntake AS i
    WHERE i.Id IN (SELECT l.AssetIntakeId FROM fa.AssetIntakeLine AS l JOIN @Rows AS r ON r.IntakeLineId = l.Id);
END;
