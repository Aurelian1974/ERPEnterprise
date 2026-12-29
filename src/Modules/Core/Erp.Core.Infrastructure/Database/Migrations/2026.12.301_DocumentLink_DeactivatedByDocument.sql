-- Documentul care a dezactivat o legatura (02.01, 3.6.2; R210, livrarea 2): nota de credit „se refactureaza” dezactiveaza legaturile liniilor de factura cu NIR-urile,
-- iar stornarea ei le reactiveaza numai pe acestea. Coloanele se completeaza la dezactivare si se golesc la reactivare; legaturile dezactivate pana acum raman fara ele.
ALTER TABLE core.DocumentLink ADD
    DeactivatedByDocumentType varchar(40) NULL,
    DeactivatedByDocumentId   bigint      NULL;
GO

-- Documentul se scrie intreg sau deloc, si numai pe legatura dezactivata: un rand incomplet nu s-ar mai reactiva la stornarea lui.
ALTER TABLE core.DocumentLink ADD CONSTRAINT CK_DocumentLink_DeactivatedByDocument CHECK (
    (DeactivatedByDocumentType IS NULL AND DeactivatedByDocumentId IS NULL)
    OR (DeactivatedByDocumentType IS NOT NULL AND DeactivatedByDocumentId IS NOT NULL AND State = 0));
GO

CREATE INDEX IX_DocumentLink_DeactivatedByDocument ON core.DocumentLink (CompanyId, DeactivatedByDocumentType, DeactivatedByDocumentId)
    WHERE DeactivatedByDocumentId IS NOT NULL;
