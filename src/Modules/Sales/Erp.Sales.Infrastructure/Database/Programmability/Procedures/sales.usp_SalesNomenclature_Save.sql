CREATE OR ALTER PROCEDURE sales.usp_SalesNomenclature_Save
    @Kind             tinyint,
    @Id               int = NULL,
    @Code             nvarchar(20),
    @Name             nvarchar(150),
    @IsActive         bit,
    @ReasonKind       tinyint = NULL,
    @RequiresNote     bit = NULL,
    @ShippingKind     tinyint = NULL,
    @RequiresVehicle  bit = NULL,
    @PaymentTermDays  smallint = NULL,
    @CreditCheckMode  tinyint = NULL,
    @PaymentMethodId  int = NULL,
    @RowVersion       binary(8) = NULL,
    @UserId           int
AS
BEGIN
    -- SP-25, exceptie: nomenclator al instalarii, comun firmelor; tabelele pe firma sunt citite numai pentru legaturi sau folosire in orice firma.
    -- O valoare dintr-un nomenclator al vanzarilor (02.03, V1 3.8). Cod unic fara diferenta de majuscule (SQL-24; motivele: unic pe tip), 52021;
    -- codul unei valori livrate (IsSystem) sau deja folosite nu se mai schimba, 52014. Nimic nu se sterge (SQL-20): o valoare se dezactiveaza.
    -- Tipul unui motiv nu se schimba dupa creare (motivele sunt cautate pe tip). Versiune diferita: 52017; valoare inexistenta: 52020.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Code IS NULL OR LEN(@Code) = 0 OR @Name IS NULL OR LEN(@Name) = 0 OR @IsActive IS NULL
        THROW 52019, N'Codul și denumirea sunt obligatorii.', 1;

    IF @PaymentMethodId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.PaymentMethod WHERE Id = @PaymentMethodId AND IsActive = 1)
        THROW 52018, N'Modalitatea de plată nu există sau este inactivă.', 1;

    DECLARE @OldCode nvarchar(20), @OldSystem bit, @OldReasonKind tinyint;

    IF @Kind = 1
    BEGIN
        IF ISNULL(@PaymentTermDays, 0) NOT BETWEEN 0 AND 365 OR ISNULL(@CreditCheckMode, 0) NOT IN (0, 1, 2)
            THROW 52019, N'Termenul de plată al grupei este între 0 și 365 de zile, iar modul de credit 0, 1 sau 2.', 1;
        IF EXISTS (SELECT 1 FROM sales.CustomerGroup WITH (UPDLOCK, HOLDLOCK) WHERE CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
            THROW 52021, N'Codul grupei comerciale există deja.', 1;
        IF @Id IS NULL
        BEGIN
            INSERT INTO sales.CustomerGroup (Code, Name, PaymentTermDays, CreditCheckMode, PaymentMethodId, IsActive, CreatedBy)
            VALUES (@Code, @Name, @PaymentTermDays, @CreditCheckMode, @PaymentMethodId, @IsActive, @UserId);
            SET @Id = SCOPE_IDENTITY();
        END
        ELSE
        BEGIN
            SELECT @OldCode = Code, @OldSystem = IsSystem FROM sales.CustomerGroup WHERE Id = @Id;
            IF @OldCode IS NULL THROW 52020, N'Grupa comercială nu există.', 1;
            IF @OldSystem = 1 AND UPPER(@OldCode) <> UPPER(@Code) THROW 52014, N'Codul unei grupe livrate nu se schimbă.', 1;
            IF UPPER(@OldCode) <> UPPER(@Code) AND (EXISTS (SELECT 1 FROM sales.CustomerTerms WHERE CustomerGroupId = @Id)
                                                    OR EXISTS (SELECT 1 FROM sales.AgentPortfolio WHERE CustomerGroupId = @Id))
                THROW 52014, N'Grupa este folosită; codul ei nu se mai schimbă.', 1;
            UPDATE sales.CustomerGroup
            SET Code = @Code, Name = @Name, PaymentTermDays = @PaymentTermDays, CreditCheckMode = @CreditCheckMode, PaymentMethodId = @PaymentMethodId,
                IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            WHERE Id = @Id AND RowVersion = @RowVersion;
            IF @@ROWCOUNT = 0 THROW 52017, N'Grupa comercială a fost modificată de alt utilizator; reîncărcați datele.', 1;
        END;
        SELECT Id, RowVersion FROM sales.CustomerGroup WHERE Id = @Id;
    END
    ELSE IF @Kind = 2
    BEGIN
        IF EXISTS (SELECT 1 FROM sales.SalesChannel WITH (UPDLOCK, HOLDLOCK) WHERE CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
            THROW 52021, N'Codul canalului de vânzare există deja.', 1;
        IF @Id IS NULL
        BEGIN
            INSERT INTO sales.SalesChannel (Code, Name, IsActive, CreatedBy) VALUES (@Code, @Name, @IsActive, @UserId);
            SET @Id = SCOPE_IDENTITY();
        END
        ELSE
        BEGIN
            SELECT @OldCode = Code, @OldSystem = IsSystem FROM sales.SalesChannel WHERE Id = @Id;
            IF @OldCode IS NULL THROW 52020, N'Canalul de vânzare nu există.', 1;
            IF @OldSystem = 1 AND UPPER(@OldCode) <> UPPER(@Code) THROW 52014, N'Codul unui canal livrat nu se schimbă.', 1;
            IF UPPER(@OldCode) <> UPPER(@Code) AND EXISTS (SELECT 1 FROM sales.CustomerTerms WHERE SalesChannelId = @Id)
                THROW 52014, N'Canalul este folosit; codul lui nu se mai schimbă.', 1;
            UPDATE sales.SalesChannel
            SET Code = @Code, Name = @Name, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            WHERE Id = @Id AND RowVersion = @RowVersion;
            IF @@ROWCOUNT = 0 THROW 52017, N'Canalul de vânzare a fost modificat de alt utilizator; reîncărcați datele.', 1;
        END;
        SELECT Id, RowVersion FROM sales.SalesChannel WHERE Id = @Id;
    END
    ELSE IF @Kind = 3
    BEGIN
        IF ISNULL(@ShippingKind, 0) NOT BETWEEN 1 AND 4
            THROW 52019, N'Alegeți felul modului de livrare.', 1;
        IF EXISTS (SELECT 1 FROM sales.ShippingMethod WITH (UPDLOCK, HOLDLOCK) WHERE CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
            THROW 52021, N'Codul modului de livrare există deja.', 1;
        IF @Id IS NULL
        BEGIN
            INSERT INTO sales.ShippingMethod (Code, Name, Kind, RequiresVehicle, IsActive, CreatedBy)
            VALUES (@Code, @Name, @ShippingKind, ISNULL(@RequiresVehicle, 0), @IsActive, @UserId);
            SET @Id = SCOPE_IDENTITY();
        END
        ELSE
        BEGIN
            SELECT @OldCode = Code, @OldSystem = IsSystem FROM sales.ShippingMethod WHERE Id = @Id;
            IF @OldCode IS NULL THROW 52020, N'Modul de livrare nu există.', 1;
            IF @OldSystem = 1 AND UPPER(@OldCode) <> UPPER(@Code) THROW 52014, N'Codul unui mod de livrare livrat nu se schimbă.', 1;
            IF UPPER(@OldCode) <> UPPER(@Code) AND (EXISTS (SELECT 1 FROM sales.CustomerTerms WHERE ShippingMethodId = @Id)
                                                    OR EXISTS (SELECT 1 FROM sales.CustomerDeliveryPoint WHERE ShippingMethodId = @Id))
                THROW 52014, N'Modul de livrare este folosit; codul lui nu se mai schimbă.', 1;
            UPDATE sales.ShippingMethod
            SET Code = @Code, Name = @Name, Kind = @ShippingKind, RequiresVehicle = ISNULL(@RequiresVehicle, 0), IsActive = @IsActive,
                ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            WHERE Id = @Id AND RowVersion = @RowVersion;
            IF @@ROWCOUNT = 0 THROW 52017, N'Modul de livrare a fost modificat de alt utilizator; reîncărcați datele.', 1;
        END;
        SELECT Id, RowVersion FROM sales.ShippingMethod WHERE Id = @Id;
    END
    ELSE IF @Kind = 4
    BEGIN
        IF ISNULL(@ReasonKind, 0) NOT BETWEEN 1 AND 8
            THROW 52019, N'Alegeți tipul motivului.', 1;
        IF EXISTS (SELECT 1 FROM sales.ReasonCode WITH (UPDLOCK, HOLDLOCK) WHERE Kind = @ReasonKind AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
            THROW 52021, N'Codul motivului există deja pentru acest tip.', 1;
        IF @Id IS NULL
        BEGIN
            INSERT INTO sales.ReasonCode (Kind, Code, Name, RequiresNote, IsActive, CreatedBy)
            VALUES (@ReasonKind, @Code, @Name, ISNULL(@RequiresNote, 0), @IsActive, @UserId);
            SET @Id = SCOPE_IDENTITY();
        END
        ELSE
        BEGIN
            SELECT @OldCode = Code, @OldSystem = IsSystem, @OldReasonKind = Kind FROM sales.ReasonCode WHERE Id = @Id;
            IF @OldCode IS NULL THROW 52020, N'Motivul nu există.', 1;
            IF @OldReasonKind <> @ReasonKind THROW 52014, N'Tipul unui motiv nu se schimbă după creare.', 1;
            IF @OldSystem = 1 AND UPPER(@OldCode) <> UPPER(@Code) THROW 52014, N'Codul unui motiv livrat nu se schimbă.', 1;
            UPDATE sales.ReasonCode
            SET Code = @Code, Name = @Name, RequiresNote = ISNULL(@RequiresNote, 0), IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            WHERE Id = @Id AND RowVersion = @RowVersion;
            IF @@ROWCOUNT = 0 THROW 52017, N'Motivul a fost modificat de alt utilizator; reîncărcați datele.', 1;
        END;
        SELECT Id, RowVersion FROM sales.ReasonCode WHERE Id = @Id;
    END
    ELSE
        THROW 52019, N'Nomenclatorul vânzărilor nu există.', 1;
END;
