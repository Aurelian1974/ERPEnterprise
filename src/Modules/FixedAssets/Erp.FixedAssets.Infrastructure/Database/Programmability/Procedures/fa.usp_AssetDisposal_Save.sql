CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_Save
    @Id                  bigint = NULL,
    @CompanyId           int,
    @UserId              int,
    @TransactionTypeId   int,
    @DisposalKind        varchar(12),
    @DocumentDate        date,
    @ReasonId            int = NULL,
    @PartnerId           int = NULL,
    @SourceDocumentType  varchar(40) = NULL,
    @SourceDocumentId    bigint = NULL,
    @Notes               nvarchar(1000) = NULL,
    @RowVersion          binary(8) = NULL,
    @Lines               fa.AssetDisposalLineList READONLY,
    @Members             fa.AssetDisposalMemberList READONLY,
    @RecoveryWarehouseId int = NULL,
    @Recoveries          fa.AssetDisposalRecoveryList READONLY,
    @ContractRef         nvarchar(100) = NULL,
    @IsSponsorship       bit = 0,
    @InvestmentAccountCode varchar(20) = NULL,
    @Charges             fa.AssetDisposalChargeList READONLY,
    @ToInUseCause        tinyint = NULL
AS
BEGIN
    -- Ciorna iesirii (02.15 M5 3.1), in tranzactia aplicatiei (SP-03): antetul, fisele si comisia, inlocuite la fiecare salvare; aprobarea data se
    -- anuleaza (documentul s-a schimbat dupa ea). Fisele firmei in starile 1-4 (65601), neincluse in alta iesire in ciorna (65604); componentele
    -- active ale parintilor se adauga automat, cu linia parintelui (M5 2 regula 2). Motivul: de casare (4) la SCRAP, de iesire (3) in rest.
    -- Fisa rezervata de alta factura FV-MF (pasul M5.3) e refuzata (65603).
    -- Materialele recuperate (M5 3.3, pasul M5.2) numai la casare, cu gestiunea lor, pe variante stocabile active; gestiunea o verifica Stocurile la validare.
    -- Donatia si aportul (pasul M5.5): contractul, marcajul de sponsorizare (numai la donatie) si contul titlurilor (numai la aport, 26x).
    -- Lipsa (pasul M5.6): tratamentul fiselor alese (1 imputata, 2 neimputabila, 3 asigurata), numai la SHORTAGE; imputata cere exact o persoana
    -- (angajatul firmei sau un tert) si suma pozitiva (65630). Tratamentul lipsa si suma sub valoarea neta se verifica la validare.
    -- 65015 inexistenta, 65016 versiunea, 65405 nu e ciorna, 65406 date invalide. Intoarce Id si RowVersion.
    -- Cifrele (SP-29): documentul (Status) 1 ciorna; fisa (Asset.Status) 1 asteapta punerea in functiune, 2 in functiune, 3 conservata, 4 amortizata complet;
    -- motivul (AssetReason.Kind) 3 iesire, 4 casare; trecerea in OB (ToInUseCause) 1 eroare din exercitiul curent,
    -- 2 eroare din exercitiile anterioare, 3 bunul nu mai indeplineste conditiile de mijloc fix.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM @Lines)
        THROW 65406, N'Ieșirea are cel puțin o fișă.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.TransactionType
                   WHERE Id = @TransactionTypeId AND DocumentType = 'FixedAssets.AssetDisposal' AND (CompanyId IS NULL OR CompanyId = @CompanyId)
                     AND Behavior = CASE @DisposalKind WHEN 'SALE' THEN 'Disposal.Sale' WHEN 'SCRAP' THEN 'Disposal.Scrap'
                                                       WHEN 'SHORTAGE' THEN 'Disposal.CountShortage' WHEN 'DONATION' THEN 'Disposal.Donation'
                                                       WHEN 'CONTRIBUTION' THEN 'Disposal.Contribution' WHEN 'GROUP' THEN 'Disposal.IntraGroup'
                                                       WHEN 'TO_OB' THEN 'Disposal.ToInventoryObject' END)
        THROW 65406, N'Tranzacția aleasă nu creează o ieșire de acest fel.', 1;
    IF @ReasonId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fa.AssetReason WHERE Id = @ReasonId AND Kind = CASE WHEN @DisposalKind = 'SCRAP' THEN 4 ELSE 3 END)
        THROW 65406, N'Motivul ales nu este un motiv al acestui fel de ieșire.', 1;
    IF @PartnerId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PartnerId)
        THROW 65406, N'Partenerul ales nu există.', 1;
    IF EXISTS (SELECT 1 FROM @Members AS m WHERE NOT EXISTS (SELECT 1 FROM core.Employee AS e WHERE e.Id = m.EmployeeId AND e.CompanyId = @CompanyId))
        THROW 65406, N'Un membru al comisiei nu este angajat al firmei.', 1;
    IF (SELECT COUNT(*) FROM @Members WHERE IsChairman = 1) > 1
        THROW 65406, N'Comisia are un singur președinte.', 1;
    IF EXISTS (SELECT 1 FROM @Recoveries) AND @DisposalKind <> 'SCRAP'
        THROW 65406, N'Materialele recuperate se trec numai la casare.', 1;
    IF @DisposalKind <> 'DONATION' AND EXISTS (SELECT 1 FROM @Lines WHERE ContractValue IS NOT NULL)
        THROW 65406, N'Valoarea din contract se trece numai la donație.', 1;
    IF (@DisposalKind = 'TO_OB' AND ISNULL(@ToInUseCause, 0) NOT IN (1, 2, 3)) OR (@DisposalKind <> 'TO_OB' AND @ToInUseCause IS NOT NULL)
        THROW 65406, N'Motivul trecerii în obiecte de inventar se alege numai la trecerea în OB și este obligatoriu acolo.', 1;
    IF EXISTS (SELECT 1 FROM @Recoveries) AND @RecoveryWarehouseId IS NULL
        THROW 65406, N'Alegeți gestiunea în care intră materialele recuperate.', 1;
    IF EXISTS (SELECT 1 FROM @Recoveries WHERE Qty <= 0 OR UnitPrice < 0 OR Amount < 0)
        THROW 65406, N'Materialul recuperat are cantitate pozitivă și preț de valorificare cel puțin zero.', 1;
    IF EXISTS (SELECT 1 FROM @Recoveries AS r LEFT JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId LEFT JOIN core.Item AS i ON i.Id = v.ItemId
               WHERE v.Id IS NULL OR v.IsActive = 0 OR i.IsStockable = 0)
        THROW 65406, N'Un material recuperat nu este un articol stocabil activ.', 1;
    IF NOT EXISTS (SELECT 1 FROM @Recoveries) SET @RecoveryWarehouseId = NULL;
    IF EXISTS (SELECT 1 FROM @Charges) AND @DisposalKind <> 'SHORTAGE'
        THROW 65406, N'Tratamentul lipsei se trece numai la ieșirea prin lipsă.', 1;
    IF EXISTS (SELECT 1 FROM @Charges AS c WHERE NOT EXISTS (SELECT 1 FROM @Lines AS l WHERE l.AssetId = c.AssetId))
        THROW 65406, N'Tratamentul lipsei privește o fișă care nu e pe document.', 1;
    IF EXISTS (SELECT 1 FROM @Charges WHERE Treatment NOT IN (1, 2, 3)
                   OR (Treatment <> 1 AND (EmployeeId IS NOT NULL OR PartnerId IS NOT NULL OR Amount IS NOT NULL)))
        THROW 65406, N'Persoana și suma se trec numai la lipsa imputată.', 1;
    IF EXISTS (SELECT 1 FROM @Charges WHERE IsCalamity = 1 AND Treatment <> 2)
        THROW 65406, N'Calamitatea sau forța majoră se marchează numai la lipsa neimputabilă.', 1;
    IF EXISTS (SELECT 1 FROM @Charges WHERE Treatment = 1
                   AND (Amount IS NULL OR Amount <= 0 OR (EmployeeId IS NULL AND PartnerId IS NULL) OR (EmployeeId IS NOT NULL AND PartnerId IS NOT NULL)))
        THROW 65630, N'Lipsa imputată cere o singură persoană (angajat sau terț) și suma imputată.', 1;
    IF EXISTS (SELECT 1 FROM @Charges AS c WHERE c.EmployeeId IS NOT NULL
                   AND NOT EXISTS (SELECT 1 FROM core.Employee AS e WHERE e.Id = c.EmployeeId AND e.CompanyId = @CompanyId))
        THROW 65406, N'Persoana imputată nu este angajat al firmei.', 1;
    IF EXISTS (SELECT 1 FROM @Charges AS c WHERE c.PartnerId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Partner AS p WHERE p.Id = c.PartnerId))
        THROW 65406, N'Terțul imputat nu există.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS s WHERE NOT EXISTS (SELECT 1 FROM fa.Asset AS a WHERE a.Id = s.AssetId AND a.CompanyId = @CompanyId))
        THROW 65015, N'O fișă aleasă nu există în firma curentă.', 1;

    DECLARE @NotActive nvarchar(30) = (
        SELECT TOP (1) a.InventoryNumber FROM @Lines AS s JOIN fa.Asset AS a ON a.Id = s.AssetId WHERE a.Status NOT IN (1, 2, 3, 4) ORDER BY a.InventoryNumber);
    IF @NotActive IS NOT NULL
    BEGIN
        DECLARE @NotActiveMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Fișa ', @NotActive, N' nu mai poate ieși: este deja ieșită, compusă sau anulată.'));
        THROW 65601, @NotActiveMessage, 1;
    END;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.AssetDisposal (CompanyId, TransactionTypeId, DisposalKind, DocumentDate, ReasonId, PartnerId, SourceDocumentType, SourceDocumentId,
            Status, Notes, RecoveryWarehouseId, ContractRef, IsSponsorship, InvestmentAccountCode, ToInUseCause, CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @DisposalKind, @DocumentDate, @ReasonId, @PartnerId, @SourceDocumentType, @SourceDocumentId, 1, @Notes,
            @RecoveryWarehouseId, @ContractRef, ISNULL(@IsSponsorship, 0), @InvestmentAccountCode, @ToInUseCause, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @Current binary(8), @Kind varchar(12);
        SELECT @Status = Status, @Current = RowVersion, @Kind = DisposalKind
        FROM fa.AssetDisposal WITH (UPDLOCK, HOLDLOCK)
        WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 65015, N'Ieșirea nu există în firma curentă.', 1;
        IF @Status <> 1
            THROW 65405, N'Ieșirea nu mai este ciornă; nu se mai modifică.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 65016, N'Ieșirea a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;
        IF @Kind <> @DisposalKind
            THROW 65406, N'Felul ieșirii nu se schimbă.', 1;

        UPDATE fa.AssetDisposal
        SET DocumentDate = @DocumentDate, ReasonId = @ReasonId, PartnerId = @PartnerId, SourceDocumentType = @SourceDocumentType,
            SourceDocumentId = @SourceDocumentId, Notes = @Notes, RecoveryWarehouseId = @RecoveryWarehouseId, ContractRef = @ContractRef,
            IsSponsorship = ISNULL(@IsSponsorship, 0), InvestmentAccountCode = @InvestmentAccountCode, ToInUseCause = @ToInUseCause, ApprovedAt = NULL, ApprovedBy = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

        DELETE FROM fa.AssetDisposalLine WHERE AssetDisposalId = @Id AND ParentLineId IS NOT NULL;
        DELETE FROM fa.AssetDisposalLine WHERE AssetDisposalId = @Id;
        DELETE FROM fa.AssetDisposalMember WHERE AssetDisposalId = @Id;
        DELETE FROM fa.AssetDisposalRecovery WHERE AssetDisposalId = @Id;
        DELETE FROM fa.AssetDisposalCharge WHERE AssetDisposalId = @Id;
    END;

    -- Fisele alese si componentele active ale lor (un singur nivel: componenta nu are componente, M2 3.5).
    DECLARE @All TABLE (AssetId bigint NOT NULL PRIMARY KEY, ParentAssetId bigint NULL, SourceLineId bigint NULL, IncomeAmount decimal(19,2) NULL,
                       ConditionNote nvarchar(500) NULL, ContractValue decimal(19,2) NULL);
    INSERT INTO @All (AssetId, SourceLineId, IncomeAmount, ConditionNote, ContractValue)
    SELECT AssetId, SourceLineId, IncomeAmount, NULLIF(LTRIM(RTRIM(ConditionNote)), N''), ContractValue FROM @Lines;
    INSERT INTO @All (AssetId, ParentAssetId)
    SELECT c.Id, c.ParentAssetId
    FROM fa.Asset AS c
    JOIN @Lines AS s ON s.AssetId = c.ParentAssetId
    WHERE c.Status IN (1, 2, 3, 4) AND NOT EXISTS (SELECT 1 FROM @Lines AS x WHERE x.AssetId = c.Id);

    DECLARE @Busy nvarchar(30) = (
        SELECT TOP (1) a.InventoryNumber
        FROM @All AS s
        JOIN fa.Asset AS a ON a.Id = s.AssetId
        WHERE EXISTS (SELECT 1 FROM fa.AssetDisposalLine AS l JOIN fa.AssetDisposal AS d ON d.Id = l.AssetDisposalId
                      WHERE l.AssetId = s.AssetId AND d.Status = 1 AND d.Id <> @Id)
        ORDER BY a.InventoryNumber);
    IF @Busy IS NOT NULL
    BEGIN
        DECLARE @BusyMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Fișa ', @Busy, N' este deja pe altă ieșire în ciornă.'));
        THROW 65604, @BusyMessage, 1;
    END;

    -- Fisa rezervata de o factura FV-MF in ciorna (pasul M5.3) iese numai prin iesirea acelei facturi (65603).
    DECLARE @Reserved nvarchar(30) = (
        SELECT TOP (1) a.InventoryNumber
        FROM @All AS s
        JOIN fa.Asset AS a ON a.Id = s.AssetId
        JOIN fa.AssetSaleReservation AS r ON r.AssetId = s.AssetId
        WHERE NOT (@DisposalKind IN ('SALE', 'GROUP') AND @SourceDocumentType = 'Sales.Invoice' AND r.SalesInvoiceId = @SourceDocumentId)
        ORDER BY a.InventoryNumber);
    IF @Reserved IS NOT NULL
    BEGIN
        DECLARE @ReservedMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Fișa ', @Reserved, N' este pe o factură de vânzare în ciornă.'));
        THROW 65603, @ReservedMessage, 1;
    END;

    INSERT INTO fa.AssetDisposalLine (AssetDisposalId, LineNumber, AssetId, SourceLineId, IncomeAmount, ConditionNote, ContractValue)
    SELECT @Id, CAST(ROW_NUMBER() OVER (ORDER BY ISNULL(p.InventoryNumber, a.InventoryNumber), CASE WHEN s.ParentAssetId IS NULL THEN 0 ELSE 1 END,
                                        a.InventoryNumber, a.Id) AS smallint),
           s.AssetId, s.SourceLineId, s.IncomeAmount, s.ConditionNote, s.ContractValue
    FROM @All AS s
    JOIN fa.Asset AS a ON a.Id = s.AssetId
    LEFT JOIN fa.Asset AS p ON p.Id = s.ParentAssetId;

    UPDATE c
    SET ParentLineId = p.Id
    FROM fa.AssetDisposalLine AS c
    JOIN @All AS s ON s.AssetId = c.AssetId AND s.ParentAssetId IS NOT NULL
    JOIN fa.AssetDisposalLine AS p ON p.AssetDisposalId = @Id AND p.AssetId = s.ParentAssetId
    WHERE c.AssetDisposalId = @Id;

    INSERT INTO fa.AssetDisposalMember (AssetDisposalId, EmployeeId, IsChairman, [Role])
    SELECT @Id, EmployeeId, IsChairman, [Role] FROM @Members;

    INSERT INTO fa.AssetDisposalRecovery (AssetDisposalId, LineNumber, ItemVariantId, Qty, UnitPrice, Amount)
    SELECT @Id, CAST(ROW_NUMBER() OVER (ORDER BY v.Code, r.ItemVariantId) AS smallint), r.ItemVariantId, r.Qty, r.UnitPrice, r.Amount
    FROM @Recoveries AS r
    JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId;

    INSERT INTO fa.AssetDisposalCharge (AssetDisposalId, AssetId, Treatment, EmployeeId, PartnerId, Amount, DueDate, DecisionRef, IsCalamity)
    SELECT @Id, AssetId, Treatment, EmployeeId, PartnerId, Amount, DueDate, DecisionRef, IsCalamity FROM @Charges;

    SELECT Id, RowVersion FROM fa.AssetDisposal WHERE Id = @Id;
END;
