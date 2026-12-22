CREATE OR ALTER FUNCTION core.fn_RoundAmount
(
    @Value    decimal(28,10),
    @Decimals tinyint,
    @Mode     tinyint
)
RETURNS TABLE
AS
RETURN
    -- Rotunjirea unei sume cu zecimalele si modul din politica firmei (02.01, 3.5; P7, NET-14): acelasi rezultat ca PrecisionRounding.Round din
    -- aplicatie, pentru procedurile care calculeaza sume pe seturi (R112). @Mode = core.PrecisionPolicy.RoundingMode = System.MidpointRounding:
    -- 0 jumatatea la par · 1 jumatatea departe de zero · 2 spre zero · 3 in jos · 4 in sus; orice alta valoare (si NULL) = 1.
    -- Fara acces la date; modul firmei se citeste o data, cu core.fn_CompanyRounding. O valoare cu peste 10 zecimale e rotunjita intai la 10
    -- de conversia parametrului; de la 10 zecimale in sus valoarea iese neschimbata. Valoarea are cel mult 18 cifre intregi.
    SELECT CASE @Mode
               WHEN 0 THEN CASE WHEN x.Away <> x.Cut AND x.Away - @Value = @Value - x.Cut
                                     AND CAST(ABS(x.Cut) * x.Scale AS decimal(38,0)) % 2 = 0 THEN x.Cut ELSE x.Away END
               WHEN 2 THEN x.Cut
               WHEN 3 THEN CASE WHEN @Value < x.Cut THEN x.Cut - x.Unit ELSE x.Cut END
               WHEN 4 THEN CASE WHEN @Value > x.Cut THEN x.Cut + x.Unit ELSE x.Cut END
               ELSE x.Away
           END AS Amount
    -- ROUND pastreaza precizia intrarii: valoarea se largeste intai, ca rotunjirea in sus la marginea de sus (99...9,5) sa incapa.
    FROM (SELECT ROUND(CAST(@Value AS decimal(38,10)), @Decimals) AS Away, ROUND(CAST(@Value AS decimal(38,10)), @Decimals, 1) AS Cut,
                 POWER(CAST(10 AS decimal(28,10)), -CAST(@Decimals AS int)) AS Unit,
                 -- Baza decimal si exponentul plafonat: fara depasire, oricare ar fi @Decimals (peste 10 zecimale Away = Cut).
                 POWER(CAST(10 AS decimal(28,0)), CASE WHEN @Decimals > 10 THEN 10 ELSE @Decimals END) AS Scale) AS x;
