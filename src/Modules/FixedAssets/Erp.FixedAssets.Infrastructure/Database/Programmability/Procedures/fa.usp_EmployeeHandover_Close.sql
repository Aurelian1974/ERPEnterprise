CREATE OR ALTER PROCEDURE fa.usp_EmployeeHandover_Close
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8),
    @WithholdingBasis tinyint = NULL
AS
BEGIN
    -- Inchiderea predarii la plecare (02.15 M6 3.5, M6-A4; pasul M6.6): toate pozitiile rezolvate cu documentul validat (65760); suma de retinut este
    -- imputarea catre persoana din documentele de lipsa ale pozitiilor (OBC-LIP: linia pozitiei; IMF-LIP: imputarea fisei), fara TVA (ca la M5.6, M6.3).
    -- 65763 predarea nu e deschisa, 65016 versiunea. Intoarce RowVersion si suma; al doilea set: pozitiile cu rezolvarea, pentru eveniment.
    -- Pasul M7.7b: bunul tertilor cere rezolvarea, iar restituirea cere bunul restituit (din ecranul bunurilor tertilor, cu nota lui); la inchidere
    -- bunul predat succesorului trece la acesta, iar cel ramas pe locatie ramane fara persoana.
    -- Plan 5.3, punctul 1 (D1): cu suma imputata, temeiul retinerii e obligatoriu (65766): 1 acordul scris (atasat, verificat de aplicatie), suma
    -- de retinut plafonata la 5 salarii minime brute de la data plecarii (Codul muncii art. 254 alin. (4); salariul lipsa: 65768); 2 titlul
    -- executoriu (atasat), toata suma; 3 fara retinere din salariu (recuperarea pe alta cale), zero.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @EmployeeId int, @SuccessorId int, @LeaveDate date;
    SELECT @Status = Status, @Current = RowVersion, @EmployeeId = EmployeeId, @SuccessorId = SuccessorEmployeeId, @LeaveDate = LeaveDate
    FROM fa.EmployeeHandover WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Predarea la plecare nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65763, N'Predarea la plecare nu mai este deschisă.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Predarea la plecare a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;

    -- Pasul 5.1: bunurile primite dupa deschidere trebuie adaugate si rezolvate inainte de inchidere (65765).
    DECLARE @New int;
    EXEC fa.usp_EmployeeHandover_AddItems @CompanyId = @CompanyId, @Id = @Id, @EmployeeId = @EmployeeId, @Added = @New OUTPUT;
    IF @New > 0
        THROW 65765, N'Persoana a primit bunuri după deschiderea predării; adăugați-le pe predare („Adaugă bunurile primite”) și rezolvați-le.', 1;

    IF EXISTS (
        SELECT 1
        FROM fa.EmployeeHandoverItem AS i
        LEFT JOIN fa.AssetTransfer AS t ON i.ResolutionDocumentType = 'FixedAssets.AssetTransfer' AND t.Id = i.ResolutionDocumentId
        LEFT JOIN fa.AssetDisposal AS d ON i.ResolutionDocumentType = 'FixedAssets.AssetDisposal' AND d.Id = i.ResolutionDocumentId
        LEFT JOIN fa.InUseOperation AS o ON i.ResolutionDocumentType IN ('FixedAssets.InUseTransfer', 'FixedAssets.InUseReturn', 'FixedAssets.InUseWriteOff')
                                           AND o.Id = i.ResolutionDocumentId
        WHERE i.EmployeeHandoverId = @Id AND i.ThirdPartyAssetId IS NULL AND COALESCE(t.Status, d.Status, o.Status, 0) <> 3)
       OR EXISTS (
        SELECT 1
        FROM fa.EmployeeHandoverItem AS i
        JOIN fa.ThirdPartyAsset AS b ON b.Id = i.ThirdPartyAssetId
        WHERE i.EmployeeHandoverId = @Id
          AND (i.Resolution IS NULL OR (i.Resolution = 2 AND b.Status <> 2) OR (i.Resolution IN (1, 3) AND b.Status <> 1)
               OR (i.Resolution = 1 AND @SuccessorId IS NULL)))
        THROW 65760, N'Predarea are poziții nerezolvate sau documente nevalidate.', 1;

    DECLARE @Charge decimal(19,2) =
        ISNULL((SELECT SUM(l.ChargeAmount)
                FROM fa.EmployeeHandoverItem AS i
                JOIN fa.InUseOperationLine AS l ON l.OperationId = i.ResolutionDocumentId AND l.InUseRecordId = i.InUseRecordId
                WHERE i.EmployeeHandoverId = @Id AND i.ResolutionDocumentType = 'FixedAssets.InUseWriteOff' AND l.Treatment = 1
                  AND l.ChargeEmployeeId = @EmployeeId), 0)
      + ISNULL((SELECT SUM(c.Amount)
                FROM fa.EmployeeHandoverItem AS i
                JOIN fa.AssetDisposalCharge AS c ON c.AssetDisposalId = i.ResolutionDocumentId AND c.AssetId = i.AssetId
                WHERE i.EmployeeHandoverId = @Id AND i.ResolutionDocumentType = 'FixedAssets.AssetDisposal' AND c.Treatment = 1
                  AND c.EmployeeId = @EmployeeId), 0);

    DECLARE @Withholding decimal(19,2) = NULL;
    IF @Charge > 0
    BEGIN
        IF @WithholdingBasis IS NULL
            THROW 65766, N'Predarea are sume imputate: alegeți temeiul reținerii (acordul scris al angajatului, titlul executoriu sau fără reținere din salariu).', 1;
        IF @WithholdingBasis = 1
        BEGIN
            DECLARE @Wage decimal(19,2) = (SELECT TOP (1) Amount FROM fa.MinimumGrossWage
                                           WHERE CompanyId = @CompanyId AND ValidFrom <= @LeaveDate ORDER BY ValidFrom DESC);
            IF @Wage IS NULL
                THROW 65768, N'Salariul minim brut pe țară la data plecării nu este configurat (Configurare › Mijloace fixe).', 1;
            SET @Withholding = CASE WHEN @Charge < 5 * @Wage THEN @Charge ELSE 5 * @Wage END;
        END
        ELSE
            SET @Withholding = CASE @WithholdingBasis WHEN 2 THEN @Charge ELSE 0 END;
    END;

    UPDATE b SET EmployeeId = CASE i.Resolution WHEN 1 THEN @SuccessorId ELSE NULL END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.ThirdPartyAsset AS b
    JOIN fa.EmployeeHandoverItem AS i ON i.ThirdPartyAssetId = b.Id
    WHERE i.EmployeeHandoverId = @Id AND i.Resolution IN (1, 3);

    UPDATE fa.EmployeeHandover
    SET Status = 3, ChargeTotal = @Charge, WithholdingBasis = CASE WHEN @Charge > 0 THEN @WithholdingBasis END, WithholdingAmount = @Withholding,
        ClosedAt = SYSUTCDATETIME(), ClosedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT RowVersion, ChargeTotal, WithholdingAmount FROM fa.EmployeeHandover WHERE Id = @Id;
END;
