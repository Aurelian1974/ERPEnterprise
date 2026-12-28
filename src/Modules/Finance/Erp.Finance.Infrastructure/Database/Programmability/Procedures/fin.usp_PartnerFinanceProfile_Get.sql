CREATE OR ALTER PROCEDURE fin.usp_PartnerFinanceProfile_Get
    @CompanyId int,
    @PartnerId int,
    @Role      tinyint
AS
BEGIN
    -- Profilul financiar al partenerului pe rol (F3 3.2); lipsa randului = valorile implicite (FIFO, dobanda legala, fara blocare).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Profilul unui partener unit e al celui efectiv (N5.6, SP-24). Pana ii trece consumatorul Finantelor profilul celui unit (R159), setarile vin din al
    -- celui unit, iar blocarea la plata a oricaruia dintre ei se arata, cu toate motivele; RowVersion cuprinde si profilurile celor uniti (fin.fn_PartnerProfileVersion).
    -- Cifrele (SP-29): Role 1 = client, 2 = furnizor; AutoAllocationMode 1 = numai facturile indicate, 2 = cele indicate, apoi FIFO (implicit), 3 = fara alocare automata.
    SET @PartnerId = COALESCE((SELECT m.PartnerId FROM core.fn_PartnerMembers(@PartnerId) AS m
                               JOIN core.Partner AS p ON p.Id = m.PartnerId AND p.MergedIntoId IS NULL), @PartnerId);

    -- Versiunea se citeste inaintea datelor: o schimbare intre cele doua citiri refuza salvarea, nu trece neobservata.
    DECLARE @Version binary(8) = fin.fn_PartnerProfileVersion(@CompanyId, @PartnerId, @Role);

    SELECT @PartnerId AS PartnerId, @Role AS Role, ISNULL(CASE WHEN p.Id IS NULL THEN mp.AutoAllocationMode ELSE p.AutoAllocationMode END, 2) AS AutoAllocationMode,
        ISNULL(CASE WHEN p.Id IS NULL THEN mp.PenaltyRatePerDay ELSE p.PenaltyRatePerDay END, 0) AS PenaltyRatePerDay,
        ISNULL(CASE WHEN p.Id IS NULL THEN mp.PenaltyGraceDays ELSE p.PenaltyGraceDays END, 0) AS PenaltyGraceDays,
        ISNULL(CASE WHEN p.Id IS NULL THEN mp.PenaltyCapAtPrincipal ELSE p.PenaltyCapAtPrincipal END, 0) AS PenaltyCapAtPrincipal,
        ISNULL(CASE WHEN p.Id IS NULL THEN mp.ApplyFixedRecoveryCost ELSE p.ApplyFixedRecoveryCost END, 0) AS ApplyFixedRecoveryCost,
        CAST(CASE WHEN p.IsPaymentBlocked = 1 OR mp.IsPaymentBlocked = 1 THEN 1 ELSE 0 END AS bit) AS IsPaymentBlocked,
        fin.fn_PartnerBlockReason(@CompanyId, @PartnerId, @Role) AS BlockReason,
        CASE WHEN p.Id IS NULL THEN mp.BalanceConfirmationEmail ELSE p.BalanceConfirmationEmail END AS BalanceConfirmationEmail, @Version AS RowVersion
    FROM (SELECT 1 AS One) AS x
    LEFT JOIN fin.PartnerFinanceProfile AS p ON p.CompanyId = @CompanyId AND p.PartnerId = @PartnerId AND p.Role = @Role
    LEFT JOIN fin.fn_MergedPartnerProfile(@CompanyId) AS mp ON mp.PartnerId = @PartnerId AND mp.Role = @Role;
END;
