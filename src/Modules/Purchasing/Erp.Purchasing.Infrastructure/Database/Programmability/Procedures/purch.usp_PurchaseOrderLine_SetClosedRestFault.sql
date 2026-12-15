CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrderLine_SetClosedRestFault
    @CompanyId int,
    @LineId    bigint,
    @Fault     tinyint = NULL
AS
BEGIN
    -- Vina restului inchis fara receptie (02.04 A7 3.8): 1 furnizorul (livrarea ramane in indicatori ca nelivrata), 2 la cererea noastra (livrarea iese din
    -- indicatori), NULL la redeschiderea liniei. Linia altei firme: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Fault IS NOT NULL AND @Fault NOT IN (1, 2)
        THROW 53008, N'Vina închiderii este a furnizorului (1) sau a noastră (2).', 1;

    UPDATE l SET ClosedRestFault = @Fault
    FROM purch.PurchaseOrderLine AS l JOIN purch.PurchaseOrder AS o ON o.Id = l.OrderId
    WHERE l.Id = @LineId AND o.CompanyId = @CompanyId;
    IF @@ROWCOUNT = 0
        THROW 53017, N'Linia comenzii nu există.', 1;
END;
GO
