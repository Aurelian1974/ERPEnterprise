CREATE OR ALTER FUNCTION core.fn_BlockReasonJoin
(
    @Kept   nvarchar(300),
    @Merged nvarchar(300)
)
RETURNS nvarchar(300)
AS
BEGIN
    -- Motivul blocarii dupa unirea a doua inregistrari blocate (02.01, 3.6 punctul 7; R149, R204): acelasi motiv ramane o singura data,
    -- altfel motivele se alatura cu „; " si se taie cat incape in coloana, adica la 300 de unitati UTF-16. LEFT si LEN numara
    -- caractere, iar o pereche surogat (de exemplu un emoji) e un caracter si doua unitati: se scoate cate un caracter de la coada
    -- cat timp textul trece de 300 de unitati, deci nu ramane niciodata o jumatate de pereche si nu se taie mai mult decat trebuie.
    IF @Kept = @Merged
        RETURN @Kept;

    DECLARE @Joined nvarchar(610) = LEFT(CONCAT(@Kept, N'; ', @Merged), 300);
    WHILE DATALENGTH(@Joined) > 600
        SET @Joined = LEFT(@Joined, LEN(@Joined + N'x') - 2);
    RETURN @Joined;
END;
