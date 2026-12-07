CREATE OR ALTER PROCEDURE fin.usp_TaxReturnGeneration_Queue
    @CompanyId   int,
    @Id          int,
    @RowVersion  binary(8),
    @Hash        int,
    @UserId      int
AS
BEGIN
    -- Cererea de generare in fundal a fisierului (D406, C4 4.3 pasul 2; C4.5b): aceleasi conditii ca pasul Generate (51941, 51942, 51947, 51948,
    -- lunile inchise 51943, datele neschimbate 51944); o singura cerere activa pe declaratie (51955). Declaratia trece in Generata la sfarsitul
    -- jobului, cu versiunea retinuta aici (o modificare intre timp face jobul sa esueze).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    DECLARE @Status tinyint, @Version binary(8), @From date, @To date, @Stored int;
    SELECT @Status = Status, @Version = RowVersion, @From = PeriodFrom, @To = PeriodTo, @Stored = CalculationHash
    FROM fin.TaxReturn WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 51941, N'Declarația nu există.', 1;
    IF @Version <> @RowVersion
        THROW 51942, N'Declarația a fost modificată între timp.', 1;
    IF @Status >= 4
        THROW 51947, N'Declarația e depusă; o corecție se face prin rectificativă.', 1;
    IF @Status < 2
        THROW 51948, N'Verificați declarația înainte de generare.', 1;
    IF EXISTS (SELECT 1 FROM fin.AccountingPeriod WHERE CompanyId = @CompanyId AND StartDate <= @To AND EndDate >= @From AND Status < 3)
        OR NOT EXISTS (SELECT 1 FROM fin.AccountingPeriod WHERE CompanyId = @CompanyId AND StartDate <= @To AND EndDate >= @From)
        THROW 51943, N'Fișierul final se generează doar după închiderea lunilor perioadei.', 1;
    IF @Hash IS NULL OR @Hash <> @Stored
        THROW 51944, N'Datele s-au schimbat de la calcul; recalculați declarația.', 1;
    -- O generare preluata si neterminata de 2 ore (Worker oprit in timpul ei) se considera esuata, ca sa poata fi ceruta din nou.
    UPDATE fin.TaxReturnGeneration SET Status = 4, Error = N'Generarea s-a întrerupt; cereți-o din nou.', FinishedAt = SYSUTCDATETIME()
    WHERE ReturnId = @Id AND Status = 2 AND StartedAt < DATEADD(HOUR, -2, SYSUTCDATETIME());
    IF EXISTS (SELECT 1 FROM fin.TaxReturnGeneration WITH (UPDLOCK, HOLDLOCK) WHERE ReturnId = @Id AND Status IN (1, 2))
        THROW 51955, N'Fișierul declarației se generează deja.', 1;

    INSERT INTO fin.TaxReturnGeneration (CompanyId, ReturnId, Status, Stage, ReturnVersion, RequestedBy)
    VALUES (@CompanyId, @Id, 1, N'În coadă', @Version, @UserId);
    SELECT CAST(SCOPE_IDENTITY() AS int) AS Id;
    COMMIT;
END;
