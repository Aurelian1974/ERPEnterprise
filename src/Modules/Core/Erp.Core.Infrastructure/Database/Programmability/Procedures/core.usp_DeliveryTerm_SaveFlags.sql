CREATE OR ALTER PROCEDURE core.usp_DeliveryTerm_SaveFlags
    @Code                     char(3),
    @MainCarriagePaidBySeller bit,
    @InsurancePaidBySeller    bit,
    @UserId                   int
AS
BEGIN
    -- Marcajele ERP-ului pe termenul de livrare (02.04 A6 3.7); asigurarea platita de vanzator cere si transportul platit de el.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @InsurancePaidBySeller = 1 AND @MainCarriagePaidBySeller = 0
        THROW 50021, N'Asigurarea plătită de vânzător cere și transportul principal plătit de el.', 1;

    UPDATE core.DeliveryTerm
    SET MainCarriagePaidBySeller = @MainCarriagePaidBySeller, InsurancePaidBySeller = @InsurancePaidBySeller,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Code = @Code;

    IF @@ROWCOUNT = 0
        THROW 50027, N'Termenul de livrare nu există.', 1;
END;
