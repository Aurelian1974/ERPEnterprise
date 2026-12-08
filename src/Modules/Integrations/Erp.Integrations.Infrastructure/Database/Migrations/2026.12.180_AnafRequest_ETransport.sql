-- 02.14 I6 (e-Transport): codul UIT al cererii si valabilitatea lui. La notificare, UIT-ul vine la incarcare si devine valid dupa stareMesaj ok;
-- la corectie, stergere, confirmare si schimbarea vehiculului e UIT-ul declaratiei vizate. UitValidUntil = ultima zi in care codul se poate folosi
-- (data transportului plus 4 zile, 14 la AIC). Cautarea dupa UIT da ultima declaratie prelucrata (pentru corectie).
ALTER TABLE intg.AnafRequest ADD
    Uit           varchar(16) NULL,
    UitValidUntil date        NULL;
GO

CREATE INDEX IX_AnafRequest_Uit ON intg.AnafRequest (CompanyId, Uit) INCLUDE (Kind, Status) WHERE Uit IS NOT NULL;
