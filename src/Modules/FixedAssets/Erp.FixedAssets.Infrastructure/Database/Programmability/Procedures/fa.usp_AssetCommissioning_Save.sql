CREATE OR ALTER PROCEDURE fa.usp_AssetCommissioning_Save
    @Id                 bigint = NULL,
    @CompanyId          int,
    @UserId             int,
    @TransactionTypeId  int,
    @CommissioningDate  date,
    @IsAutomatic        bit = 0,
    @Notes              nvarchar(1000) = NULL,
    @RowVersion         binary(8) = NULL,
    @Lines              fa.AssetCommissioningLineList READONLY,
    @Members            fa.AssetCommissioningMemberList READONLY
AS
BEGIN
    -- Ciorna PIF-ului (02.15 M2 3.7), in tranzactia aplicatiei (SP-03): antetul, fisele (din liniile intrarilor validate ale firmei, fise intrate si
    -- nepuse in functiune) cu constatarile si comisia. Liniile si comisia se inlocuiesc la fiecare salvare; legaturile (core.DocumentLink) le scrie
    -- aplicatia. 65015 inexistenta, 65016 versiunea, 65117 fisa nu poate fi pusa in functiune, 65118 documentul nu e ciorna.
    -- Intoarce Id, RowVersion si Id-ul fiecarei linii (pentru legaturi).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM @Lines)
        THROW 65117, N'PIF-ul are cel puțin o fișă.', 1;

    DECLARE @Map TABLE (LineNumber smallint NOT NULL PRIMARY KEY, AssetId bigint NOT NULL);
    INSERT INTO @Map (LineNumber, AssetId)
    SELECT l.LineNumber, il.AssetId
    FROM @Lines AS l
    JOIN fa.AssetIntakeLine AS il ON il.Id = l.SourceLineId AND il.AssetIntakeId = l.SourceDocumentId
    JOIN fa.AssetIntake AS i ON i.Id = il.AssetIntakeId AND i.CompanyId = @CompanyId AND i.Status = 2
    JOIN fa.Asset AS a ON a.Id = il.AssetId AND a.Status = 1
    WHERE l.SourceDocumentType = 'FixedAssets.AssetIntake'
    UNION ALL
    -- Fisa compusa din fise nepuse in functiune (raspunsul 10, plan 5.1): linia sursei e tinta compunerii validate.
    SELECT l.LineNumber, t.AssetId
    FROM @Lines AS l
    JOIN fa.AssetRestructureTarget AS t ON t.Id = l.SourceLineId AND t.AssetRestructureId = l.SourceDocumentId
    JOIN fa.AssetRestructure AS r ON r.Id = t.AssetRestructureId AND r.CompanyId = @CompanyId AND r.Status = 3
    JOIN fa.Asset AS a ON a.Id = t.AssetId AND a.Status = 1
    WHERE l.SourceDocumentType = 'FixedAssets.AssetRestructure';

    IF (SELECT COUNT(*) FROM @Map) <> (SELECT COUNT(*) FROM @Lines)
        THROW 65117, N'O fișă aleasă nu vine dintr-o intrare validată a firmei sau este deja pusă în funcțiune, stornată ori ieșită.', 1;
    IF (SELECT COUNT(DISTINCT AssetId) FROM @Map) <> (SELECT COUNT(*) FROM @Map)
        THROW 65117, N'O fișă apare de două ori în PIF.', 1;
    IF EXISTS (SELECT 1 FROM @Map AS m JOIN fa.Asset AS a ON a.Id = m.AssetId WHERE a.IntakeDate > @CommissioningDate)
        THROW 65117, N'Data PIF-ului nu poate fi înaintea datei de intrare a fișei.', 1;
    IF EXISTS (SELECT 1 FROM @Members AS m WHERE NOT EXISTS (SELECT 1 FROM core.Employee AS e WHERE e.Id = m.EmployeeId AND e.CompanyId = @CompanyId))
        THROW 65117, N'Un membru al comisiei nu este angajat al firmei.', 1;
    IF (SELECT COUNT(*) FROM @Members WHERE IsChairman = 1) > 1
        THROW 65117, N'Comisia are un singur președinte.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS l WHERE l.CustodyId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM fa.AssetCustody AS c WHERE c.Id = l.CustodyId AND c.CompanyId = @CompanyId AND c.IsActive = 1))
        THROW 65117, N'Gestiunea aleasă nu există sau nu este activă în firma curentă.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.AssetCommissioning (CompanyId, TransactionTypeId, CommissioningDate, IsAutomatic, Status, Notes, CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @CommissioningDate, @IsAutomatic, 1, @Notes, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @Current binary(8);
        SELECT @Status = Status, @Current = RowVersion FROM fa.AssetCommissioning WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 65015, N'PIF-ul nu există în firma curentă.', 1;
        IF @Status <> 1
            THROW 65118, N'PIF-ul nu mai este ciornă; nu se mai modifică.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 65016, N'PIF-ul a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;

        UPDATE fa.AssetCommissioning
        SET CommissioningDate = @CommissioningDate, Notes = @Notes, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

        DELETE FROM fa.AssetCommissioningLine WHERE AssetCommissioningId = @Id;
        DELETE FROM fa.AssetCommissioningMember WHERE AssetCommissioningId = @Id;
    END

    INSERT INTO fa.AssetCommissioningLine (AssetCommissioningId, LineNumber, AssetId, SourceDocumentType, SourceDocumentId, SourceLineId, Finding, Observations,
        CustodyId)
    SELECT @Id, l.LineNumber, m.AssetId, l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, l.Finding, l.Observations, l.CustodyId
    FROM @Lines AS l
    JOIN @Map AS m ON m.LineNumber = l.LineNumber;

    INSERT INTO fa.AssetCommissioningMember (AssetCommissioningId, EmployeeId, IsChairman, [Role])
    SELECT @Id, EmployeeId, IsChairman, [Role] FROM @Members;

    SELECT Id, RowVersion FROM fa.AssetCommissioning WHERE Id = @Id;
    SELECT LineNumber, Id FROM fa.AssetCommissioningLine WHERE AssetCommissioningId = @Id ORDER BY LineNumber;
END;
