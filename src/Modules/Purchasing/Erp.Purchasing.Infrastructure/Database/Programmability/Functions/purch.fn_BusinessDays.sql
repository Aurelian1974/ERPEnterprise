CREATE OR ALTER FUNCTION purch.fn_BusinessDays (@From date, @To date)
RETURNS int
AS
BEGIN
    -- Zilele lucratoare (luni–vineri) din intervalul (@From, @To], pentru reamintirile dupa „X zile lucratoare” (02.04, A3 3.4). Sarbatorile legale nu se
    -- scad. Independent de DATEFIRST si de limba sesiunii: ziua saptamanii se calculeaza fata de 01.01.1900 (luni).
    DECLARE @Days int = DATEDIFF(DAY, @From, @To);
    IF @Days <= 0
        RETURN 0;
    DECLARE @Count int = (@Days / 7) * 5, @Rest int = @Days % 7, @Start int = DATEDIFF(DAY, '19000101', @From) % 7, @I int = 1;
    WHILE @I <= @Rest
    BEGIN
        IF (@Start + @I) % 7 < 5
            SET @Count += 1;
        SET @I += 1;
    END;
    RETURN @Count;
END;
