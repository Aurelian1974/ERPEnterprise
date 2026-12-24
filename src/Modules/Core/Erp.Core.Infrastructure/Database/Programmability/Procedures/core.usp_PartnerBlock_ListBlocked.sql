CREATE OR ALTER PROCEDURE core.usp_PartnerBlock_ListBlocked
    @PartnerIds core.IdList READONLY,
    @Purpose    tinyint
AS
BEGIN
    -- Partenerii blocati pentru un scop (IMasterDataBlockCheck, 02.01, 6): 1 vanzare, 2 achizitie, 4 plati. Dintre cei ceruti ies numai cei blocati,
    -- cu numele si motivul, in ordinea numelui. Cel unit in altul are blocarea celui pastrat (SP-24): ciornele lui pot purta inca vechiul partener. Blocarea e comuna firmelor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT x.Id AS PartnerId, p.Name, b.Reason
    FROM @PartnerIds AS x
    JOIN core.Partner AS p ON p.Id = x.Id
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = x.Id
    JOIN core.PartnerBlock AS b ON b.PartnerId = COALESCE(e.EffectivePartnerId, x.Id)
    WHERE b.BlockedFor & @Purpose <> 0
    ORDER BY p.Name, x.Id;
END;
