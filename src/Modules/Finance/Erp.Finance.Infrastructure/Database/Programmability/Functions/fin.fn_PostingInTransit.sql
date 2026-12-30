CREATE OR ALTER FUNCTION fin.fn_PostingInTransit (@CompanyId int)
RETURNS TABLE
AS
RETURN
    -- Evenimentele firmei care produc o nota si inca nu au ajuns la contare (C2 4.1, C3 3.3): netratate in outbox, fara nota si fara rand in „De contat”.
    -- Singurul loc care spune ce evenimente produc nota: cele cu model activ si cele de mai jos, fara model propriu, fiindca inverseaza nota originalului
    -- sau folosesc modelul altui eveniment (returul nefacturat, pe modelul AvizStornat). Testul de arhitectura ConsumerRegistrationTests refuza un eveniment
    -- contat care lipseste de aici.
    -- Tot aici, si nu in procedurile care o folosesc, se citeste core.Outbox, in afara listei din Nucleu 7 (D1): abaterea iese la N6.5, cu functia publica a
    -- Nucleului. De aceea intoarce si Id-ul, si continutul evenimentului (Payload), pentru cine cauta documentul din el.
    SELECT o.Id, o.EventId, t.EventType, o.OccurredAt, o.Payload
    FROM core.Outbox AS o
    JOIN (SELECT m.EventType FROM fin.PostingModel AS m WHERE m.IsActive = 1
          UNION
          SELECT v.EventType FROM (VALUES ('DocumentTrezorerieStornat'), ('ReevaluareValutaraStornata'), ('ReturClientReceptionat'), ('ReturFurnizorStornat')) AS v(EventType)) AS t
        ON o.EventType LIKE N'%.' + t.EventType
    WHERE o.CompanyId = @CompanyId AND o.ProcessedAt IS NULL
      -- Contat deja cu „Contează acum” (nota exista) sau ajuns in coada: nu mai e in tranzit; coada are pasul ei.
      AND NOT EXISTS (SELECT 1 FROM fin.JournalEntry AS e WHERE e.SourceEventId = o.EventId)
      AND NOT EXISTS (SELECT 1 FROM fin.PostingQueue AS q WHERE q.EventId = o.EventId);
