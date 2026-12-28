CREATE OR ALTER FUNCTION fin.fn_PartnerProfileVersion (@CompanyId int, @PartnerId int, @Role tinyint)
RETURNS binary(8)
AS
BEGIN
    -- Versiunea profilului financiar al partenerului efectiv (@PartnerId), pentru verificarea modificarilor concurente (SP-18): RowVersion al randului lui; cand
    -- cei uniti in el au inca profil, o amprenta a tuturor randurilor, fiindca citirea arata si blocarea lor, iar salvarea o stinge (R159). Asa, o unire
    -- facuta dupa citire schimba versiunea. NULL = niciun profil.
    DECLARE @Own binary(8), @Merged int, @All varchar(max);
    SELECT @Own = MAX(CASE WHEN f.PartnerId = @PartnerId THEN CAST(f.RowVersion AS binary(8)) END),
        @Merged = COUNT(CASE WHEN f.PartnerId <> @PartnerId THEN 1 END),
        @All = STRING_AGG(CONVERT(varchar(max), CAST(f.RowVersion AS binary(8)), 2), '') WITHIN GROUP (ORDER BY f.PartnerId)
    FROM core.fn_PartnerMembers(@PartnerId) AS m
    JOIN fin.PartnerFinanceProfile AS f ON f.CompanyId = @CompanyId AND f.PartnerId = m.PartnerId AND f.Role = @Role;
    RETURN CASE WHEN @Merged = 0 THEN @Own ELSE CAST(HASHBYTES('SHA2_256', @All) AS binary(8)) END;
END;
