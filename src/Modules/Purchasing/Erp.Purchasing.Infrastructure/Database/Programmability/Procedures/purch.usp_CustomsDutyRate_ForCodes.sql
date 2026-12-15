CREATE OR ALTER PROCEDURE purch.usp_CustomsDutyRate_ForCodes
    @Codes nvarchar(max)
AS
BEGIN
    -- Ratele vamale pentru codurile date (NC8 sau TARIC, 02.04 A6 3.1.1) si membrii grupurilor de tari folosite.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @C TABLE (Code varchar(10) PRIMARY KEY);
    INSERT INTO @C SELECT DISTINCT CAST([value] AS varchar(10)) FROM OPENJSON(@Codes);

    SELECT r.Id, r.CnCode, r.CountryCode, r.CountryGroupId, r.PreferenceCode, r.MeasureType, r.RatePct, r.ProofOfOriginType, r.ValidFrom, r.ValidTo, r.Source
    FROM purch.CustomsDutyRate AS r JOIN @C AS c ON c.Code = r.CnCode;

    SELECT m.GroupId, m.CountryCode
    FROM purch.CustomsCountryGroupMember AS m
    JOIN purch.CustomsCountryGroup AS g ON g.Id = m.GroupId AND g.IsActive = 1
    WHERE EXISTS (SELECT 1 FROM purch.CustomsDutyRate AS r JOIN @C AS c ON c.Code = r.CnCode WHERE r.CountryGroupId = m.GroupId);
END;
