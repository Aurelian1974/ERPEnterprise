CREATE OR ALTER PROCEDURE ids.usp_UserRecoveryCode_Restore
    @UserAccountId int,
    @CodeHash      char(64)
AS
BEGIN
    -- Codul de rezerva consumat de o autentificare refuzata dupa aceea (contul blocat intre timp de alte cereri; R170) redevine nefolosit.
    -- Se cheama numai de cererea care l-a consumat; setul inlocuit intre timp nu mai are codul, deci nu se schimba nimic.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE ids.UserRecoveryCode
    SET UsedAt = NULL
    WHERE UserAccountId = @UserAccountId AND CodeHash = @CodeHash AND UsedAt IS NOT NULL;
END;
