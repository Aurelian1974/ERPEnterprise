-- Validarea inventarului cere toate locatiile incheiate (decizia responsabilului proiectului, 13.12.2026, plan 5.3 punctul 6). Cu locatii neincheiate,
-- validarea se forteaza numai cu dreptul FixedAssets.Count.ForceUnfinished si cu motivul, pastrat pe inventar (si in jurnalul de audit).
ALTER TABLE fa.AssetCount ADD UnfinishedLocationsReason nvarchar(500) NULL, UnfinishedLocations int NULL;
