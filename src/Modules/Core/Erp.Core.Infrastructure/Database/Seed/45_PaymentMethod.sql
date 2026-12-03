-- Modalitatile de plata livrate (02.03, V1 3.8), comune tuturor modulelor. MERGE pe cod (MIG-06): se insereaza doar ce lipseste; denumirile,
-- codul UNCL si activitatea schimbate de client raman ale lui.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.PaymentMethod AS target
USING (VALUES
    (N'NUM',  N'Numerar',          '10',  1, 1, 10),
    (N'OP',   N'Ordin de plată',   '42',  2, 0, 20),
    (N'CARD', N'Card',             '48',  3, 1, 30),
    (N'DD',   N'Debit direct',     '49',  2, 0, 40),
    (N'CMP',  N'Compensare',       '97',  4, 0, 50),
    (N'CEC',  N'Cec',              '20',  5, 0, 60),
    (N'BO',   N'Bilet la ordin',   'ZZZ', 5, 0, 70),
    (N'RAMB', N'Ramburs',          '10',  6, 0, 80)
) AS source (Code, Name, PaymentMeansCode, Kind, RequiresImmediatePayment, SortOrder)
ON target.CodeKey = UPPER(source.Code)
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, PaymentMeansCode, Kind, RequiresImmediatePayment, IsSystem, SortOrder, CreatedBy)
    VALUES (source.Code, source.Name, source.PaymentMeansCode, source.Kind, source.RequiresImmediatePayment, 1, source.SortOrder, 1);
