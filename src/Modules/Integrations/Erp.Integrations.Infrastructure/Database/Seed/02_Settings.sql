-- Setarile Integrarilor (02.14, 7): un singur rand, comun instalarii, cu valorile implicite din specificatie. Se creeaza doar daca lipseste (MIG-06).
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE intg.IntegrationSettings AS target
USING (VALUES (1)) AS source (Id)
ON target.Id = source.Id
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Id) VALUES (source.Id);
