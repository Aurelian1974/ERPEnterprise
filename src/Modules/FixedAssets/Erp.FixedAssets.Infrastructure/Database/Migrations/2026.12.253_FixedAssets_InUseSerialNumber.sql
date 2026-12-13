-- Seria obiectelor de inventar in folosinta (02.15 M7 4.3, pasul M7.7a; plan 5.1, E9; decizia responsabilului proiectului din 13.12.2026): bunul cu
-- eticheta deteriorata se cauta si dupa serie, ca la mijloacele fixe. Seria se completeaza pe pozitie si trece pe pozitiile noi la transfer si restituire.
ALTER TABLE fa.InUseRecord ADD SerialNumber nvarchar(100) NULL;
GO

ALTER TABLE fa.InUseRecord ADD SerialNumberKey AS UPPER(SerialNumber) PERSISTED;
GO

CREATE INDEX IX_InUseRecord_Company_SerialNumber ON fa.InUseRecord (CompanyId, SerialNumberKey) WHERE SerialNumber IS NOT NULL;
GO
