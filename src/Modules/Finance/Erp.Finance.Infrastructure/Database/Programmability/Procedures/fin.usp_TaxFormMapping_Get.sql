CREATE OR ALTER PROCEDURE fin.usp_TaxFormMapping_Get
    @FormCode  varchar(10),
    @Date      date
AS
BEGIN
    -- Versiunea formularului in vigoare la data (inceputul perioadei declaratiei) si maparea randurilor ei (C4 3.2, 7; C4.3b). Fara versiune,
    -- declaratia nu se poate calcula pe randurile formularului (51949).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @VersionId int = (SELECT TOP (1) Id FROM fin.TaxFormVersion
                              WHERE FormCode = @FormCode AND ValidFrom <= @Date AND (ValidTo IS NULL OR ValidTo >= @Date) ORDER BY ValidFrom DESC);
    IF @VersionId IS NULL
    BEGIN
        DECLARE @Message nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Formularul ', @FormCode, N' nu are versiune în vigoare la ', CONVERT(char(10), @Date, 104), N'.'));
        THROW 51949, @Message, 1;
    END;

    SELECT Id, Version, XmlNamespace FROM fin.TaxFormVersion WHERE Id = @VersionId;

    SELECT OperationTypeCode, [Column] AS ColumnCode, RowCode, FormField
    FROM fin.TaxFormRowMapping WHERE FormVersionId = @VersionId ORDER BY OperationTypeCode, [Column], RowCode;
END;
