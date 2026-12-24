CREATE OR ALTER FUNCTION purch.fn_ThrowMessage(@Text nvarchar(max))
RETURNS nvarchar(2048)
AS
BEGIN
    -- Mesajul pentru THROW cand textul contine date scrise de utilizator (nume, motive). THROW citeste „%” ca inceput de format: nedublat, semnul se pierde sau
    -- mesajul ajunge gol. Mesajul are cel mult 2047 de caractere (la 2048 serverul il taie singur), numarate aici cu „%” dublat. Textul mai lung se taie inainte
    -- de dublare (perechea nu se desparte) si se termina cu „…”: raman 2046 minus numarul de „%”, dar cel putin 1023, care incap si cand toate sunt „%”.
    DECLARE @Escaped nvarchar(max) = REPLACE(@Text, N'%', N'%%');
    IF LEN(@Escaped) > 2047
        SET @Escaped = REPLACE(LEFT(@Text, GREATEST(2046 - (LEN(@Escaped) - LEN(@Text)), 1023)), N'%', N'%%') + N'…';
    RETURN @Escaped;
END;
GO
