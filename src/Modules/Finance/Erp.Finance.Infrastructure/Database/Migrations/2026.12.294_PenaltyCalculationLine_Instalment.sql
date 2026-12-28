-- Liniile de penalitati ale unei rate (1) fata de cele socotite pe toata factura (0): factura fara rate si, la una in rate, calculele facute inainte de
-- R254, care raman valabile pe zilele si pe suma lor. Liniile existente sunt toate pe factura intreaga.
ALTER TABLE fin.PenaltyCalculationLine ADD IsInstalment bit NOT NULL CONSTRAINT DF_PenaltyCalculationLine_IsInstalment DEFAULT (0);
