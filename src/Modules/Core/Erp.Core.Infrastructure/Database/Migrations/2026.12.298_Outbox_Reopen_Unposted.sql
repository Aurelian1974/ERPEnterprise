-- R266: consumatorii contabili ai acestor evenimente nu erau inregistrati in Worker, deci mesajele s-au incheiat (Status 1 = procesat) fara nota. Mesajele
-- inca pastrate (02.01, 4.9: implicit 30 de zile) redevin in asteptare (Status 0) si Worker-ul le conteaza in ordinea lor; intr-o luna inchisa ajung in
-- „De contat”. Consumatorii care le-au primit deja sunt notati in core.InboxProcessed si nu ruleaza din nou. Returul unui aviz cu nota deja inversata
-- intreaga (stornarea partiala de pana la R266) nu se scade a doua oara: hotararea se ia la contare, unde se vede nota avizului.
DECLARE @Reopen TABLE (Id bigint NOT NULL PRIMARY KEY, EventId uniqueidentifier NOT NULL, EventType nvarchar(200) NOT NULL);

INSERT INTO @Reopen (Id, EventId, EventType)
SELECT o.Id, o.EventId, o.EventType
FROM core.Outbox AS o
JOIN (VALUES
    (N'Erp.Finance.Contracts.Treasury.DocumentTrezorerieStornat',     N'Erp.Finance.Infrastructure.Events.PostEvents'),
    (N'Erp.Finance.Contracts.Settlement.EfectComercialModificat',     N'Erp.Finance.Infrastructure.Events.PostEvents'),
    (N'Erp.Finance.Contracts.Settlement.ReevaluareValutaraValidata',  N'Erp.Finance.Infrastructure.Events.PostEvents'),
    (N'Erp.Finance.Contracts.Settlement.ReevaluareValutaraStornata',  N'Erp.Finance.Infrastructure.Events.PostEvents'),
    (N'Erp.Sales.Contracts.ReturClientReceptionat',                   N'Erp.Sales.Infrastructure.DeliveryNotes.PostDeliveryEvents')
) AS c (EventType, Consumer) ON c.EventType = o.EventType
WHERE o.Status = 1
  -- Contat deja cu „Contează acum”.
  AND NOT EXISTS (SELECT 1 FROM core.InboxProcessed AS i WHERE i.EventId = o.EventId AND i.Consumer = c.Consumer);

-- Nota celuilalt consumator al stornarilor de trezorerie poate fi stearsa de retentie cu putin inaintea mesajului: se pune la loc, ca plata obligatiei
-- fiscale sa nu fie desfacuta a doua oara.
INSERT INTO core.InboxProcessed (EventId, Consumer)
SELECT r.EventId, N'Erp.Finance.Infrastructure.Declarations.SettleTaxObligations'
FROM @Reopen AS r
WHERE r.EventType = N'Erp.Finance.Contracts.Treasury.DocumentTrezorerieStornat'
  AND NOT EXISTS (SELECT 1 FROM core.InboxProcessed AS i
                  WHERE i.EventId = r.EventId AND i.Consumer = N'Erp.Finance.Infrastructure.Declarations.SettleTaxObligations');

UPDATE o
SET Status = 0, Attempts = 0, NextAttemptAt = NULL, ProcessedAt = NULL
FROM core.Outbox AS o
JOIN @Reopen AS r ON r.Id = o.Id;
