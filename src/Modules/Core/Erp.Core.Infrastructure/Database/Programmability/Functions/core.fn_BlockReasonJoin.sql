CREATE OR ALTER FUNCTION core.fn_BlockReasonJoin
(
    @Kept      nvarchar(500),
    @Merged    nvarchar(500),
    @MaxLength int
)
RETURNS nvarchar(500)
AS
BEGIN
    -- Motivul blocarii dupa unirea a doua inregistrari blocate (02.01, 3.6 punctul 7; R149, R204, R159): motivele se alatura cu „; ", al
    -- pastratului intai; un motiv care e deja intreg in celalalt nu se repeta (se compara intre separatori: „Litigiu 1" nu e in „Litigiu 12"),
    -- iar un motiv lipsa sau gol nu adauga nimic. Textul se taie cat incape in coloana, adica la @MaxLength unitati UTF-16. LEFT si LEN numara
    -- caractere, iar o pereche surogat (de exemplu un emoji) e un caracter si doua unitati: se scoate cate un caracter de la coada
    -- cat timp textul trece de @MaxLength unitati, deci nu ramane niciodata o jumatate de pereche si nu se taie mai mult decat trebuie.
    IF ISNULL(@Merged, N'') = N'' OR CHARINDEX(CONCAT(N'; ', @Merged, N'; '), CONCAT(N'; ', @Kept, N'; ')) > 0
        RETURN @Kept;
    IF ISNULL(@Kept, N'') = N'' OR CHARINDEX(CONCAT(N'; ', @Kept, N'; '), CONCAT(N'; ', @Merged, N'; ')) > 0
        RETURN @Merged;

    DECLARE @Joined nvarchar(1010) = LEFT(CONCAT(@Kept, N'; ', @Merged), @MaxLength);
    WHILE DATALENGTH(@Joined) > 2 * @MaxLength
        SET @Joined = LEFT(@Joined, LEN(@Joined + N'x') - 2);
    RETURN @Joined;
END;
