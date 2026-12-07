-- Reevaluarea valutara se contabilizeaza pe partener (4111 / 401): liniile modelului sistem copiaza si dimensiunea Partener (1) pe langa
-- centrul de cost, proiect, depozit si locatie (60). Modelele modificate de utilizator (alta valoare decat 60) raman neatinse.
UPDATE l SET CopyDimensions = 61
FROM fin.PostingModelLine AS l
JOIN fin.PostingModelVariant AS v ON v.Id = l.VariantId
JOIN fin.PostingModel AS m ON m.Id = v.ModelId
WHERE m.EventType = 'ReevaluareValutaraValidata' AND m.IsSystem = 1 AND l.CopyDimensions = 60;
