CREATE OR ALTER PROCEDURE fin.usp_PartnerFinanceProfile_Save
    @CompanyId                int,
    @PartnerId                int,
    @Role                     tinyint,
    @AutoAllocationMode       tinyint,
    @PenaltyRatePerDay        decimal(9,6),
    @PenaltyGraceDays         int,
    @PenaltyCapAtPrincipal    bit,
    @ApplyFixedRecoveryCost   bit,
    @IsPaymentBlocked         bit,
    @BlockReason              nvarchar(500) = NULL,
    @BalanceConfirmationEmail nvarchar(200) = NULL,
    @RowVersion               binary(8) = NULL,
    @UserId                   int
AS
BEGIN
    -- Salveaza profilul financiar (F3 3.2): randul se creeaza daca lipseste; alta versiune decat cea citita: 51417. Partenerul exista (51021).
    -- Blocarea la plata salvata e hotararea pentru tot grupul: blocarea ramasa pe profilul unui partener unit (citita, cu motivul ei, de
    -- fin.usp_PartnerFinanceProfile_Get) se stinge, altfel deblocarea nu ar avea efect (R159). Se sting numai blocarile cuprinse in versiunea verificata
    -- (fin.fn_PartnerProfileVersion): o unire facuta dupa citirea formularului refuza salvarea. Randul nou ia de la cel unit ce nu e pe formular (prioritatea
    -- si contul de plata, regula de curs incrucisat), fiindca dupa salvare consumatorul unirii nu mai muta profilul lui.
    -- Intoarce versiunea noua.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Profilul unui partener unit e al celui efectiv (N5.6, SP-24).
    SET @PartnerId = COALESCE((SELECT m.PartnerId FROM core.fn_PartnerMembers(@PartnerId) AS m
                               JOIN core.Partner AS p ON p.Id = m.PartnerId AND p.MergedIntoId IS NULL), @PartnerId);

    IF NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PartnerId)
        THROW 51021, N'Partenerul nu există.', 1;

    -- Randul propriu, apoi ale celor uniti, blocate inaintea verificarii versiunii: ce se stinge mai jos e exact ce s-a verificat. Aceeasi ordine in
    -- fin.usp_Partner_Merge (SP-16). Randurile se cauta dupa cheie: la o tabela mica, serverul ar parcurge-o si ar astepta dupa profilurile altor parteneri.
    DECLARE @Exists bit = 0;
    SELECT @Exists = 1 FROM fin.PartnerFinanceProfile WITH (UPDLOCK, HOLDLOCK)
    WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND Role = @Role;
    DECLARE @Merged TABLE (Id int PRIMARY KEY);
    INSERT INTO @Merged (Id)
    SELECT f.Id FROM fin.PartnerFinanceProfile AS f WITH (UPDLOCK, FORCESEEK (UQ_PartnerFinanceProfile_CompanyId_PartnerId_Role (CompanyId, PartnerId, Role)))
    WHERE f.CompanyId = @CompanyId AND f.Role = @Role AND f.PartnerId <> @PartnerId
      AND f.PartnerId IN (SELECT m.PartnerId FROM core.fn_PartnerMembers(@PartnerId) AS m);

    DECLARE @Version binary(8) = fin.fn_PartnerProfileVersion(@CompanyId, @PartnerId, @Role);
    IF @Version <> @RowVersion OR (@Version IS NULL AND @RowVersion IS NOT NULL) OR (@Version IS NOT NULL AND @RowVersion IS NULL)
        THROW 51417, N'Profilul a fost modificat de alt utilizator; reîncărcați datele.', 1;

    IF @Exists = 0
    BEGIN
        INSERT INTO fin.PartnerFinanceProfile (CompanyId, PartnerId, Role, AutoAllocationMode, PenaltyRatePerDay, PenaltyGraceDays, PenaltyCapAtPrincipal,
            ApplyFixedRecoveryCost, IsPaymentBlocked, BlockReason, BalanceConfirmationEmail, CreatedBy)
        VALUES (@CompanyId, @PartnerId, @Role, @AutoAllocationMode, @PenaltyRatePerDay, @PenaltyGraceDays, @PenaltyCapAtPrincipal,
            @ApplyFixedRecoveryCost, @IsPaymentBlocked, CASE WHEN @IsPaymentBlocked = 1 THEN @BlockReason END, @BalanceConfirmationEmail, @UserId);
        UPDATE f
        SET PaymentPriority = mp.PaymentPriority, PreferredTreasuryAccountId = mp.PreferredTreasuryAccountId, CrossCurrencyRule = mp.CrossCurrencyRule,
            CrossCurrencyMarkupPercent = mp.CrossCurrencyMarkupPercent
        FROM fin.PartnerFinanceProfile AS f
        JOIN fin.fn_MergedPartnerProfile(@CompanyId) AS mp ON mp.PartnerId = f.PartnerId AND mp.Role = f.Role
        WHERE f.CompanyId = @CompanyId AND f.PartnerId = @PartnerId AND f.Role = @Role;
    END
    ELSE
        UPDATE fin.PartnerFinanceProfile
        SET AutoAllocationMode = @AutoAllocationMode, PenaltyRatePerDay = @PenaltyRatePerDay, PenaltyGraceDays = @PenaltyGraceDays,
            PenaltyCapAtPrincipal = @PenaltyCapAtPrincipal, ApplyFixedRecoveryCost = @ApplyFixedRecoveryCost, IsPaymentBlocked = @IsPaymentBlocked,
            BlockReason = CASE WHEN @IsPaymentBlocked = 1 THEN @BlockReason END, BalanceConfirmationEmail = @BalanceConfirmationEmail,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND Role = @Role;

    UPDATE f SET IsPaymentBlocked = 0, BlockReason = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fin.PartnerFinanceProfile AS f WITH (FORCESEEK (PK_PartnerFinanceProfile (Id)))
    JOIN @Merged AS m ON m.Id = f.Id
    WHERE f.IsPaymentBlocked = 1;

    SELECT fin.fn_PartnerProfileVersion(@CompanyId, @PartnerId, @Role) AS RowVersion;
END;
