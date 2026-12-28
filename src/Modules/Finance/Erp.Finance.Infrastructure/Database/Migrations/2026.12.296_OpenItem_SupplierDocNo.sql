-- (02.02, F3 4.1; A5 5.1; R245) Numarul scris de furnizor pe factura, pe langa DocumentNo, care e numarul intern al inregistrarii: dupa el se recunoaste
-- factura in extrasul de cont. NULL la celelalte partide si la facturile validate inainte de aceasta coloana (numarul e in schema Achizitiilor).
ALTER TABLE fin.OpenItem ADD SupplierDocNo nvarchar(40) NULL;
