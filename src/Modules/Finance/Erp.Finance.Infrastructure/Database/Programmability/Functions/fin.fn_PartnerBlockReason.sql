CREATE OR ALTER FUNCTION fin.fn_PartnerBlockReason (@CompanyId int, @PartnerId int, @Role tinyint)
RETURNS nvarchar(500)
AS
BEGIN
    -- Motivele blocarii la plata ale partenerului efectiv (@PartnerId) si ale celor uniti in el a caror blocare n-a mutat-o inca consumatorul Finantelor
    -- (R159): al lui intai, apoi in ordinea Id-urilor, alaturate ca de consumator (fin.usp_Partner_Merge). NULL = nimeni din grup nu e blocat.
    DECLARE @Reasons TABLE (Place int IDENTITY(1,1) PRIMARY KEY, Reason nvarchar(500) NULL);
    INSERT INTO @Reasons (Reason)
    SELECT f.BlockReason
    FROM core.fn_PartnerMembers(@PartnerId) AS m
    JOIN fin.PartnerFinanceProfile AS f ON f.CompanyId = @CompanyId AND f.PartnerId = m.PartnerId AND f.Role = @Role
    WHERE f.IsPaymentBlocked = 1
    ORDER BY CASE WHEN f.PartnerId = @PartnerId THEN 0 ELSE 1 END, f.PartnerId;

    -- SP-08, exceptie: fiecare alaturare depinde de textul celei dinainte (un motiv nu se repeta, iar textul se taie la 500 de unitati, ca la consumator),
    -- deci nu se poate face pe set; randurile sunt numai profilurile blocate ale unui singur grup de parteneri uniti.
    DECLARE @Count int = @@ROWCOUNT, @Place int = 1, @Joined nvarchar(500), @Next nvarchar(500);
    WHILE @Place <= @Count
    BEGIN
        SELECT @Next = r.Reason FROM @Reasons AS r WHERE r.Place = @Place;
        SET @Joined = core.fn_BlockReasonJoin(@Joined, @Next, 500);
        SET @Place += 1;
    END;
    RETURN @Joined;
END;
