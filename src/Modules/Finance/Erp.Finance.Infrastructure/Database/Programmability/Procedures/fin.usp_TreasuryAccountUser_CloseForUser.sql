CREATE OR ALTER PROCEDURE fin.usp_TreasuryAccountUser_CloseForUser
    @UserId     int,
    @Day        date,
    @ModifiedBy int
AS
BEGIN
    -- Utilizatorul a fost dezactivat (02.02, F1 5.2, evenimentul UtilizatorDezactivat): atribuirile lui la case se inchid cu @Day (ziua
    -- dezactivarii, inclusiv), in toate firmele; cele care nu incepusera inca se sterg (n-au fost niciodata in vigoare). Idempotent.
    -- SP-25, exceptie: consumatorul evenimentului de utilizator (utilizatorii sunt ai instalarii, nu ai firmei): prelucreaza randurile tuturor firmelor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE FROM fin.TreasuryAccountUser WHERE UserId = @UserId AND ValidFrom > @Day;
    UPDATE fin.TreasuryAccountUser
    SET ValidTo = @Day, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ModifiedBy
    WHERE UserId = @UserId AND (ValidTo IS NULL OR ValidTo > @Day);
END;
