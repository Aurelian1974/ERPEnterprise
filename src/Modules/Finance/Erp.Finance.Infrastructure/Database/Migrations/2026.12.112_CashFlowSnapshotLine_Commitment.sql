-- F5 4.4 + Achizitii A3.3: sursa 6 = comanda la furnizor (angajament) in liniile instantaneelor prognozei.
ALTER TABLE fin.CashFlowSnapshotLine DROP CONSTRAINT CK_CashFlowSnapshotLine_SourceKind;
GO
ALTER TABLE fin.CashFlowSnapshotLine ADD CONSTRAINT CK_CashFlowSnapshotLine_SourceKind CHECK (SourceKind BETWEEN 1 AND 6 AND (SourceKind = 1 OR CategoryId IS NOT NULL));
GO
