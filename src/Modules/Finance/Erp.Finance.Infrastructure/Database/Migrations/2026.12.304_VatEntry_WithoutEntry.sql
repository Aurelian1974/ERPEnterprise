-- 02.02 (C4 3.1; R211): declaratia vamala scutita de TVA si fara taxe vamale nu are nicio suma de contat, deci nici nota contabila, dar baza ei intra in jurnalul
-- de cumparari si in D300. Randul ei din registru nu are EntryId; orice rand cu TVA are nota lui.
ALTER TABLE fin.VatEntry DROP CONSTRAINT FK_VatEntry_JournalEntry;
DROP INDEX IX_VatEntry_EntryId ON fin.VatEntry;
ALTER TABLE fin.VatEntry ALTER COLUMN EntryId bigint NULL;
ALTER TABLE fin.VatEntry ADD CONSTRAINT FK_VatEntry_JournalEntry FOREIGN KEY (EntryId) REFERENCES fin.JournalEntry (Id);
CREATE INDEX IX_VatEntry_EntryId ON fin.VatEntry (EntryId);
GO
ALTER TABLE fin.VatEntry ADD CONSTRAINT CK_VatEntry_WithoutEntry CHECK (EntryId IS NOT NULL OR VatRon = 0);
