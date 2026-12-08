-- 02.14 I2 (e-Factura emisa): ce mai trebuie cozii de cereri pentru incarcare si stare.
-- BuyerCif: CIF-ul cumparatorului, pentru cautarea in lista de mesaje dupa un timeout la incarcare (4.3, cazul limita 1).
-- FirstUploadAt: primul inceput de incarcare (inceputul ferestrei de cautare). UploadOutcomeUnknown: ultima incarcare s-a intrerupt dupa trimiterea
-- corpului, deci inainte de reincarcare se cauta mesajul in lista. ErrorPublished: EFacturaEroareTransmitere s-a publicat o data pe cerere.
-- DownloadId: id_descarcare din stareMesaj.
ALTER TABLE intg.AnafRequest ADD
    BuyerCif             varchar(20)  NULL,
    FirstUploadAt        datetime2(3) NULL,
    UploadOutcomeUnknown bit          NOT NULL CONSTRAINT DF_AnafRequest_UploadOutcomeUnknown DEFAULT (0),
    ErrorPublished       bit          NOT NULL CONSTRAINT DF_AnafRequest_ErrorPublished DEFAULT (0),
    DownloadId           bigint       NULL;
GO

-- Indexul de incarcare leaga cererea de mesajul din lista (o singura cerere pe index).
CREATE UNIQUE INDEX UX_AnafRequest_UploadIndex ON intg.AnafRequest (UploadIndex) WHERE UploadIndex IS NOT NULL;
