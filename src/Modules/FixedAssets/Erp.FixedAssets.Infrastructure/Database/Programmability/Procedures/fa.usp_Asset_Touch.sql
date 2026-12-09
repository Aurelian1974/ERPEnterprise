CREATE OR ALTER PROCEDURE fa.usp_Asset_Touch
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8)
AS
BEGIN
    -- Datele tehnice ale fisei (02.15 M2, pasul M2.7e; valorile in core.PropertyValue, salvate de Nucleu in aceeasi tranzactie): blocheaza fisa,
    -- verifica firma, starea (fisa-ciorna si fisa anulata nu se modifica, 65122) si versiunea (65016), apoi marcheaza modificarea si intoarce versiunea noua.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.Asset WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Fișa nu există în firma curentă.', 1;
    IF @Status IN (0, 9)
        THROW 65122, N'Fișa-ciornă se modifică în intrarea ei, iar fișa anulată nu se mai modifică.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Fișa a fost modificată între timp de alt utilizator; reîncărcați fișa.', 1;

    UPDATE fa.Asset SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    SELECT RowVersion FROM fa.Asset WHERE Id = @Id;
END;
