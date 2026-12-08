CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeedLine_Code
    @CompanyId     int,
    @LineId        bigint,
    @ItemVariantId int,
    @PurchaseUomId int = NULL,
    @UomFactor     decimal(19,6) = NULL,
    @UserId        int
AS
BEGIN
    -- Codificarea liniei necodificate a necesarului (02.04 A2 regula 3): singura schimbare permisa si dupa validare. Linia trebuie sa fie necodificata si deschisa
    -- (53102 altfel), varianta activa (53015); UM-ul de cumparare implicit e cel de baza al articolului, cu factorul 1.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @NeedId bigint, @Current int, @IsOpen bit;
    SELECT @NeedId = n.Id, @Current = l.ItemVariantId, @IsOpen = l.IsOpen
    FROM purch.PurchaseNeedLine AS l WITH (UPDLOCK, HOLDLOCK) JOIN purch.PurchaseNeed AS n ON n.Id = l.NeedId
    WHERE l.Id = @LineId AND n.CompanyId = @CompanyId AND n.[Status] IN (1, 3);

    IF @NeedId IS NULL OR @Current IS NOT NULL OR @IsOpen = 0
        THROW 53102, N'Linia nu există, nu mai e deschisă sau este deja codificată.', 1;

    DECLARE @BaseUomId int = (SELECT i.BaseUomId FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId
                              WHERE v.Id = @ItemVariantId AND v.IsActive = 1 AND i.IsActive = 1);
    IF @BaseUomId IS NULL
        THROW 53015, N'Varianta aleasă nu există sau nu este activă.', 1;
    IF @UomFactor IS NOT NULL AND @UomFactor <= 0
        THROW 53016, N'Factorul UM-ului de cumpărare trebuie să fie pozitiv.', 1;

    UPDATE purch.PurchaseNeedLine
    SET ItemVariantId = @ItemVariantId, PurchaseUomId = ISNULL(@PurchaseUomId, @BaseUomId),
        UomFactor = CASE WHEN @PurchaseUomId IS NULL THEN 1 ELSE ISNULL(@UomFactor, 1) END, IsModified = 1
    WHERE Id = @LineId;

    SELECT @NeedId;
END;
