CREATE OR ALTER PROCEDURE fa.usp_DepreciationRun_Cancel
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8)
AS
BEGIN
    -- Anularea ciornei AML (02.15 M3 3.2; pasul M3.4): ciorna ramane in registru ca anulata, liniile si exceptiile se pastreaza; luna poate primi o
    -- ciorna noua. Intoarce RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion
    FROM fa.DepreciationRun WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Fișa de amortizare nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65260, N'Se anulează numai ciorna fișei de amortizare.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Fișa de amortizare a fost modificată între timp; reîncărcați documentul.', 1;

    UPDATE fa.DepreciationRun SET Status = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    SELECT RowVersion FROM fa.DepreciationRun WHERE Id = @Id;
END;
