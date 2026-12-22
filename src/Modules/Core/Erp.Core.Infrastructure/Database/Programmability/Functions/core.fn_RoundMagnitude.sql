CREATE OR ALTER FUNCTION core.fn_RoundMagnitude
(
    @Value    decimal(28,10),
    @Decimals tinyint,
    @Mode     tinyint
)
RETURNS TABLE
AS
RETURN
    -- Rotunjirea marimii unei sume, cu semnul pus dupa (02.01, 3.5; P7, NET-14, R112): semn × core.fn_RoundAmount(|valoare|), acelasi rezultat
    -- ca PrecisionRounding.Magnitude din aplicatie. Pentru valorile cu semn care au o pereche de semn opus cu care trebuie sa se anuleze
    -- (partida si stingerea ei, nota si stornarea ei): pe modurile cu directie (3 in jos, 4 in sus) rotunjirea valorii cu semn ar da un ban
    -- diferenta intre cele doua. Pe modurile 0, 1 si 2 rezultatul e cel al lui core.fn_RoundAmount. Fara acces la date; NULL ramane NULL.
    SELECT CASE WHEN @Value < 0 THEN -r.Amount ELSE r.Amount END AS Amount
    FROM core.fn_RoundAmount(ABS(@Value), @Decimals, @Mode) AS r;
GO
