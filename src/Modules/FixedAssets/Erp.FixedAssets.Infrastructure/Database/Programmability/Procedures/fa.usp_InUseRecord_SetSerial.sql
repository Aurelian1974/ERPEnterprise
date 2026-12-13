CREATE OR ALTER PROCEDURE fa.usp_InUseRecord_SetSerial
    @CompanyId     int,
    @Id            bigint,
    @SerialNumber  nvarchar(100) = NULL
AS
BEGIN
    -- Seria unei pozitii in folosinta (02.15 M7 4.3; plan 5.1, E9): NULL sau text gol o sterge. Pozitiile create ulterior din ea (transfer, restituire)
    -- o preiau la validarea operatiei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE fa.InUseRecord SET SerialNumber = NULLIF(TRIM(@SerialNumber), N'')
    WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @@ROWCOUNT = 0
        THROW 65015, N'Pozitia in folosinta nu exista in firma curenta.', 1;
END;
