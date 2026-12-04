-- Regulile de rotunjire livrate (02.03, V2 3.2). MERGE pe cod (MIG-06): se insereaza doar ce lipseste; regulile schimbate de client raman ale lui.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE sales.PriceRoundingRule AS target
USING (VALUES
    (N'R001', N'La 0,01 (normal)',                  0.01, NULL, 1),
    (N'R005', N'La 0,05',                           0.05, NULL, 1),
    (N'R010', N'La 0,10',                           0.10, NULL, 1),
    (N'R100', N'La leu întreg',                     1.00, NULL, 1),
    (N'E99',  N'Terminație ,99 (în sus)',           1.00, 0.99, 2),
    (N'E90',  N'Terminație ,90 (în sus)',           1.00, 0.90, 2),
    (N'E49',  N'Terminații ,49 sau ,99 (în sus)',   0.50, 0.49, 2)
) AS source (Code, Name, Step, Ending, Direction)
ON target.CodeKey = UPPER(source.Code)
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, Step, Ending, Direction, IsSystem, CreatedBy) VALUES (source.Code, source.Name, source.Step, source.Ending, source.Direction, 1, 1);
