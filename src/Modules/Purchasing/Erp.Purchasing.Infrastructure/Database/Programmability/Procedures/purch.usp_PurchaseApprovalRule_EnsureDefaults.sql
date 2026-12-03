CREATE OR ALTER PROCEDURE purch.usp_PurchaseApprovalRule_EnsureDefaults
    @CompanyId int,
    @UserId    int
AS
BEGIN
    -- Regulile livrate pentru comenzile unei firme (02.04, A3 4.2), puse o singura data, la prima activare a modulului pe firma (steagul
    -- OrderApprovalRulesSeeded; o firma care si-a sters regulile ramane fara ele, deci cu aprobare automata) si doar daca nu are deja reguli (MIG-06):
    -- nivelul 1 de la 0 lei (Sef achizitii), nivelul 2 de la 50.000 lei (Director financiar), nivelul 3 de la 250.000 lei (Director general; „doi din
    -- Director general si Director financiar” se alege din ecranul a2-06, cu lista de utilizatori). Un nivel al carui rol lipseste din instalare nu se pune,
    -- iar nivelurile dupa el nici atat (nivelurile raman consecutive).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Referatele (A2 3.2, decizia 3): nivelul 1 de la 0 lei responsabilul centrului de cost, nivelul 2 de la 5.000 lei Sef achizitii, nivelul 3 de la 50.000 lei
    -- Director general; tot o singura data, cu steagul RequestApprovalRulesSeeded, si doar fara reguli existente.
    IF EXISTS (SELECT 1 FROM purch.PurchaseSettings WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND RequestApprovalRulesSeeded = 0)
    BEGIN
        UPDATE purch.PurchaseSettings SET RequestApprovalRulesSeeded = 1 WHERE CompanyId = @CompanyId;
        IF NOT EXISTS (SELECT 1 FROM purch.PurchaseApprovalRule WHERE CompanyId = @CompanyId AND DocumentType = 'PurchaseRequest')
            INSERT INTO purch.PurchaseApprovalRule (CompanyId, DocumentType, [Level], ThresholdRon, Basis, ApproverKind, ApproverRoleId, MinApprovers, IsActive, CreatedBy)
            SELECT @CompanyId, 'PurchaseRequest', w.[Level], w.ThresholdRon, 1, w.Kind, r.Id, 1, 1, @UserId
            FROM (VALUES (1, 0, 3, NULL), (2, 5000, 1, N'SEF_ACHIZITII'), (3, 50000, 1, N'DIRECTOR_GENERAL')) AS w ([Level], ThresholdRon, Kind, RoleCode)
            LEFT JOIN core.Role AS r ON r.Code = w.RoleCode
            WHERE w.Kind = 3 OR r.Id IS NOT NULL;
    END;

    DECLARE @Seeded bit = (SELECT OrderApprovalRulesSeeded FROM purch.PurchaseSettings WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId);
    IF @Seeded IS NULL OR @Seeded = 1
        RETURN;

    UPDATE purch.PurchaseSettings SET OrderApprovalRulesSeeded = 1 WHERE CompanyId = @CompanyId;
    IF EXISTS (SELECT 1 FROM purch.PurchaseApprovalRule WHERE CompanyId = @CompanyId AND DocumentType = 'PurchaseOrder')
        RETURN;

    DECLARE @Wanted TABLE ([Level] tinyint NOT NULL PRIMARY KEY, ThresholdRon decimal(19,4) NOT NULL, RoleCode nvarchar(50) NOT NULL);
    INSERT INTO @Wanted ([Level], ThresholdRon, RoleCode) VALUES (1, 0, N'SEF_ACHIZITII'), (2, 50000, N'DIRECTOR_FINANCIAR'), (3, 250000, N'DIRECTOR_GENERAL');

    DECLARE @Stop tinyint = ISNULL((SELECT MIN(w.[Level]) FROM @Wanted AS w WHERE NOT EXISTS (SELECT 1 FROM core.Role AS r WHERE r.Code = w.RoleCode)), 4);

    INSERT INTO purch.PurchaseApprovalRule (CompanyId, DocumentType, [Level], ThresholdRon, Basis, ApproverKind, ApproverRoleId, MinApprovers, IsActive, CreatedBy)
    SELECT @CompanyId, 'PurchaseOrder', w.[Level], w.ThresholdRon, 1, 1, r.Id, 1, 1, @UserId
    FROM @Wanted AS w JOIN core.Role AS r ON r.Code = w.RoleCode
    WHERE w.[Level] < @Stop;
END;
