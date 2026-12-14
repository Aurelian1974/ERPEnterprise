-- Retentia datelor tehnice (02.01, 4.9; PLAN-NUCLEU N2): jobul zilnic sterge in loturi mesajele outbox procesate si notele inbox mai vechi
-- decat fereastra din setari. Indexurile fac stergerea pe data, fara scanarea tabelelor.
CREATE INDEX IX_Outbox_ProcessedAt ON core.Outbox (ProcessedAt) WHERE Status = 1;
GO

CREATE INDEX IX_InboxProcessed_ProcessedAt ON core.InboxProcessed (ProcessedAt) INCLUDE (EventId);
GO
