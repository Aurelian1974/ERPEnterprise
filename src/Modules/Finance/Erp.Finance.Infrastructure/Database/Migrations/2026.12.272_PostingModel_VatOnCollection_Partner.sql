-- TVA-ul la incasare (4428) se contabilizeaza pe partener (R125): liniile „Vat” ale modelelor livrate ale facturilor si ale TVA-ului devenit exigibil
-- copiaza dimensiunea Partener (1), ca soldul sa se compare pe partener cu partidele (C3 3.4, zona 8). Liniile modificate de utilizator (alta valoare
-- decat 0) raman neatinse. Notele deja contate raman cum sunt: concordanta le ia partenerul de pe partida documentului.
UPDATE l SET CopyDimensions = 1
FROM fin.PostingModelLine AS l
JOIN fin.PostingModelVariant AS v ON v.Id = l.VariantId
JOIN fin.PostingModel AS m ON m.Id = v.ModelId
WHERE m.EventType IN ('FacturaEmisa', 'FacturaFurnizorValidata', 'TvaLaIncasareExigibil') AND m.IsSystem = 1
  AND l.AccountKey = 'VatPending' AND l.Component = 'Vat' AND l.CopyDimensions = 0;
