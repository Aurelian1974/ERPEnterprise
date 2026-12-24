CREATE OR ALTER PROCEDURE fa.usp_AssetCommissioning_Validate
    @CompanyId  int,
    @UserId     int,
    @Id         bigint,
    @RowVersion binary(8),
    @Number     nvarchar(30)
AS
BEGIN
    -- Validarea PIF-ului (02.15 M2 3.7), in tranzactia aplicatiei (SP-03): numarul, data PIF pe fise, starea 2 „In functiune” si luna de inceput a
    -- amortizarii pe fiecare regim dupa conventia profilului (1 luna urmatoare PIF-ului, regula romaneasca; 2 luna PIF-ului; 3 jumatate de luna, doar
    -- IFRS, de la luna PIF-ului), cu suprascrierea grupei numai pe IFRS (M1 3.5). Fara nota contabila. Intoarce fisele si lunile de inceput.
    -- Gestiunea de pe linie (M4.1c) completeaza locul curent al fisei care nu are gestiune; o gestiune diferita de cea a locului se schimba
    -- numai prin bonul de miscare (nota de mutare intre analitice), deci aici e eroare 65117.
    -- Cifrele (SP-29): documentul (Status) 1 ciorna, 2 validat; fisa (Asset.Status) 1 asteapta punerea in functiune, 2 in functiune;
    -- profilul (Method) 3 accelerata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Date date;
    SELECT @Status = Status, @Current = RowVersion, @Date = CommissioningDate
    FROM fa.AssetCommissioning WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'PIF-ul nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65118, N'PIF-ul nu mai este ciornă; a fost deja validat, stornat sau anulat.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'PIF-ul a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;

    DECLARE @Assets TABLE (AssetId bigint NOT NULL PRIMARY KEY);
    INSERT INTO @Assets (AssetId) SELECT AssetId FROM fa.AssetCommissioningLine WHERE AssetCommissioningId = @Id;

    -- Fisele se blocheaza: doua PIF-uri pe aceeasi fisa nu se valideaza amandoua.
    IF EXISTS (SELECT 1 FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK) JOIN @Assets AS s ON s.AssetId = a.Id WHERE a.Status <> 1)
        THROW 65117, N'O fișă a PIF-ului nu mai este în curs de punere în funcțiune (pusă deja în funcțiune, stornată sau ieșită).', 1;
    IF EXISTS (SELECT 1 FROM fa.Asset AS a JOIN @Assets AS s ON s.AssetId = a.Id WHERE a.IntakeDate > @Date)
        THROW 65117, N'Data PIF-ului nu poate fi înaintea datei de intrare a fișei.', 1;

    -- Metoda superaccelerata pe regimul fiscal (profil accelerat peste 50 %; art. 28 alin. (8^1)): numai cu punerea in functiune in 2026.
    IF YEAR(@Date) <> 2026 AND EXISTS (
        SELECT 1 FROM fa.AssetBook AS b
        JOIN @Assets AS s ON s.AssetId = b.AssetId
        JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId
        WHERE b.BookCode = 'TAX' AND p.Method = 3 AND p.AcceleratedFirstYearPct > 50)
        THROW 65004, N'Metoda superaccelerată se aplică numai activelor puse în funcțiune în 2026 (Codul fiscal art. 28 alin. (8^1)); schimbați profilul fiscal al fișei.', 1;

    DECLARE @OtherCustody nvarchar(30) = (
        SELECT TOP (1) a.InventoryNumber
        FROM fa.AssetCommissioningLine AS l
        JOIN fa.AssetPlacement AS p ON p.AssetId = l.AssetId AND p.ValidTo IS NULL
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        WHERE l.AssetCommissioningId = @Id AND l.CustodyId IS NOT NULL AND p.CustodyId IS NOT NULL AND p.CustodyId <> l.CustodyId
        ORDER BY a.InventoryNumber);
    IF @OtherCustody IS NOT NULL
    BEGIN
        DECLARE @CustodyMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Fișa ', @OtherCustody, N' are deja altă gestiune; schimbarea gestiunii se face prin bonul de mișcare.'));
        THROW 65117, @CustodyMessage, 1;
    END;

    UPDATE p
    SET CustodyId = l.CustodyId
    FROM fa.AssetPlacement AS p
    JOIN fa.AssetCommissioningLine AS l ON l.AssetId = p.AssetId AND l.AssetCommissioningId = @Id
    WHERE p.ValidTo IS NULL AND p.CustodyId IS NULL AND l.CustodyId IS NOT NULL;

    UPDATE fa.AssetCommissioning
    SET Number = @Number, Status = 2, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    UPDATE a
    SET Status = 2, CommissioningDate = @Date, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN @Assets AS s ON s.AssetId = a.Id;

    DECLARE @Month date = DATEFROMPARTS(YEAR(@Date), MONTH(@Date), 1);
    UPDATE b
    SET DepreciationStart = CASE WHEN COALESCE(CASE WHEN b.BookCode = 'IFRS' THEN gb.StartConvention END, p.StartConvention) = 1
                                 THEN DATEADD(MONTH, 1, @Month) ELSE @Month END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.AssetBook AS b
    JOIN @Assets AS s ON s.AssetId = b.AssetId
    JOIN fa.Asset AS a ON a.Id = b.AssetId
    JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId
    LEFT JOIN fa.AssetGroupBook AS gb ON gb.AssetGroupId = a.AssetGroupId AND gb.BookCode = b.BookCode;

    SELECT a.Id AS AssetId, a.InventoryNumber
    FROM fa.Asset AS a
    JOIN fa.AssetCommissioningLine AS l ON l.AssetId = a.Id AND l.AssetCommissioningId = @Id
    ORDER BY l.LineNumber;

    SELECT b.AssetId, b.BookCode, b.DepreciationStart
    FROM fa.AssetBook AS b
    JOIN @Assets AS s ON s.AssetId = b.AssetId
    ORDER BY b.AssetId, b.BookCode;

    SELECT RowVersion FROM fa.AssetCommissioning WHERE Id = @Id;
END;
