CREATE OR ALTER FUNCTION fin.fn_PaymentOrderViews (@CompanyId int)
RETURNS TABLE
AS
RETURN
    -- Vederile listei de ordine de plata (02.02 F2 3.6, macheta f2-03; R258): un rand pentru fiecare vedere in care intra ordinul, deci lista filtreaza dupa
    -- [View], iar contoarele grupeaza dupa el si numara exact ce arata vederea.
    -- [View]: 1 toate, 2 ciorne, 3 de aprobat (validat, neaprobat, neconfirmat, nestornat si nu dintr-un extras, unde plata e deja facuta), 4 neconfirmate, 5 respinse.
    -- Starea ordinului (PaymentOrder.Status): 1 ciorna, 2 validat, 3 stornat. Confirmarea pe extras (ConfirmationStatus): 1 neconfirmat, 2 confirmat, 3 respins.
    -- Originea (Origin): 2 = din extras.
    SELECT o.Id AS PaymentOrderId, CAST(v.[View] AS tinyint) AS [View]
    FROM fin.PaymentOrder AS o
    CROSS APPLY (VALUES
        (1, 1),
        (2, CASE WHEN o.[Status] = 1 THEN 1 ELSE 0 END),
        (3, CASE WHEN o.[Status] = 2 AND o.ApprovedAt IS NULL AND o.Origin <> 2 AND o.ConfirmationStatus = 1 AND o.ReversalOfId IS NULL THEN 1 ELSE 0 END),
        (4, CASE WHEN o.[Status] = 2 AND o.ConfirmationStatus = 1 THEN 1 ELSE 0 END),
        (5, CASE WHEN o.ConfirmationStatus = 3 THEN 1 ELSE 0 END)) AS v([View], IsIn)
    WHERE o.CompanyId = @CompanyId AND v.IsIn = 1;
