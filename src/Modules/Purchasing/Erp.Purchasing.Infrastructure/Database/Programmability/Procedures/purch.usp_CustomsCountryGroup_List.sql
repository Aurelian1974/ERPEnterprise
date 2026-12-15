CREATE OR ALTER PROCEDURE purch.usp_CustomsCountryGroup_List
AS
BEGIN
    -- Grupurile de tari si membrii lor (02.04 A6 3.1.1).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Id, Code, Name, IsActive FROM purch.CustomsCountryGroup ORDER BY Code;
    SELECT GroupId, CountryCode FROM purch.CustomsCountryGroupMember ORDER BY GroupId, CountryCode;
END;
