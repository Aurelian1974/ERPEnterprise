CREATE OR ALTER PROCEDURE ids.usp_UserAccount_UseAuthenticatorStep
    @UserAccountId int,
    @Step          bigint
AS
BEGIN
    -- Un cod din aplicatia de autentificare se foloseste o singura data (R95): intoarce 1 daca intervalul codului e mai nou decat ultimul
    -- folosit si a fost retinut acum, 0 altfel. O singura instructiune, deci doua cereri simultane cu acelasi cod nu trec amandoua.
    -- Nu schimba ConcurrencyStamp: cererea continua cu contul deja citit.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE ids.UserAccount
    SET LastAuthenticatorStep = @Step
    WHERE Id = @UserAccountId AND (LastAuthenticatorStep IS NULL OR LastAuthenticatorStep < @Step);

    SELECT CAST(@@ROWCOUNT AS int) AS Used;
END;
