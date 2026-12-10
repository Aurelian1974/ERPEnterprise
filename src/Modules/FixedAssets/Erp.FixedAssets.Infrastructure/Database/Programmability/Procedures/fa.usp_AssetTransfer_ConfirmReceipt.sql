CREATE OR ALTER PROCEDURE fa.usp_AssetTransfer_ConfirmReceipt
    @CompanyId        int,
    @UserId           int,
    @Id               bigint,
    @RowVersion       binary(8),
    @Assets           fa.AssetIdList READONLY,
    @OnlyAsReceiver   bit = 0
AS
BEGIN
    -- Confirmarea primirii (02.15 M4 3.1): pe liniile alese (toate, daca @Assets e gol) ale unui bon validat care cere primirea. Cu @OnlyAsReceiver = 1
    -- (responsabilul de loc fara dreptul de validare) confirma numai primitorul bonului sau responsabilul nou al liniei, dupa angajatul utilizatorului.
    -- 65405 bonul nu asteapta primirea, 65406 linie straina sau deja primita, 65016 versiunea. Intoarce RowVersion si cate linii mai asteapta.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Requires bit, @ToEmployeeId int;
    SELECT @Status = Status, @Current = RowVersion, @Requires = RequiresReceipt, @ToEmployeeId = ToEmployeeId
    FROM fa.AssetTransfer WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Bonul de mișcare nu există în firma curentă.', 1;
    IF @Status <> 3 OR @Requires = 0
        THROW 65405, N'Bonul nu așteaptă confirmarea primirii (nu este validat sau tranzacția nu o cere).', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Bonul de mișcare a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;

    DECLARE @Lines TABLE (LineId bigint NOT NULL PRIMARY KEY, ResponsibleEmployeeId int NULL, ReceivedAt datetime2(3) NULL);
    INSERT INTO @Lines (LineId, ResponsibleEmployeeId, ReceivedAt)
    SELECT l.Id, l.ResponsibleEmployeeId, l.ReceivedAt
    FROM fa.AssetTransferLine AS l
    WHERE l.AssetTransferId = @Id AND (NOT EXISTS (SELECT 1 FROM @Assets) OR l.AssetId IN (SELECT Id FROM @Assets));

    IF EXISTS (SELECT 1 FROM @Assets) AND (SELECT COUNT(*) FROM @Lines) <> (SELECT COUNT(*) FROM @Assets)
        THROW 65406, N'O fișă scanată nu este pe acest bon de mișcare.', 1;
    IF EXISTS (SELECT 1 FROM @Assets) AND EXISTS (SELECT 1 FROM @Lines WHERE ReceivedAt IS NOT NULL)
        THROW 65406, N'O fișă scanată a fost deja primită.', 1;

    IF @OnlyAsReceiver = 1
    BEGIN
        DECLARE @EmployeeId int = (SELECT EmployeeId FROM core.[User] WHERE Id = @UserId);
        IF @EmployeeId IS NULL OR EXISTS (SELECT 1 FROM @Lines WHERE ReceivedAt IS NULL
                                          AND NOT (@EmployeeId = @ToEmployeeId OR @EmployeeId = ResponsibleEmployeeId))
            THROW 65406, N'Confirmați numai bunurile primite de dumneavoastră (primitorul bonului sau responsabilul nou).', 1;
    END;

    UPDATE l
    SET ReceivedAt = SYSUTCDATETIME(), ReceivedBy = @UserId
    FROM fa.AssetTransferLine AS l
    JOIN @Lines AS x ON x.LineId = l.Id
    WHERE l.ReceivedAt IS NULL;

    UPDATE fa.AssetTransfer SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    SELECT t.RowVersion, (SELECT COUNT(*) FROM fa.AssetTransferLine AS l WHERE l.AssetTransferId = @Id AND l.ReceivedAt IS NULL) AS PendingCount
    FROM fa.AssetTransfer AS t WHERE t.Id = @Id;
END;
