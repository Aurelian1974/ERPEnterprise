CREATE OR ALTER FUNCTION core.fn_ActingUsers (@CompanyId int, @UserId int, @Today date)
RETURNS TABLE
AS
RETURN
    -- Identitatile in care poate decide un utilizator (02.01, 3.4; A2): el insusi (IsSubstitute = 0) si utilizatorii pe care ii inlocuieste azi
    -- (IsSubstitute = 1), prin core.ApproverSubstitute. Fara inlantuire. Folosita de procedurile de aprobare ale modulelor. Un aprobator dezactivat in perioada
    -- inlocuirii ramane inlocuit pana la sfarsitul ei (UtilizatorDezactivat muta documentele lui la inlocuitor); cum nu se mai poate autentifica, el insusi nu decide.
    SELECT @UserId AS UserId, CAST(0 AS bit) AS IsSubstitute
    UNION ALL
    SELECT s.UserId, CAST(1 AS bit)
    FROM core.ApproverSubstitute AS s
    WHERE s.CompanyId = @CompanyId AND s.SubstituteUserId = @UserId AND @Today BETWEEN s.ValidFrom AND s.ValidTo;
