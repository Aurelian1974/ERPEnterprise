-- R151: indecsii care incepeau cu partenerul sau articolul incep cu CompanyId (SQL-16c), iar procedurile de unificare ii cauta cu filtrul pe firme.
-- Cei stersi fara inlocuitor sunt acoperiti de indexul unic care incepe cu (CompanyId, aceeasi coloana): UQ_ItemGroupAccount_Company_Group_Key.
DROP INDEX IX_ItemGroupAccount_ItemGroupId ON fin.ItemGroupAccount;
DROP INDEX IX_CashDocument_PartnerId_DocumentDate ON fin.CashDocument;
CREATE INDEX IX_CashDocument_CompanyId_PartnerId_DocumentDate ON fin.CashDocument (CompanyId, PartnerId, DocumentDate) INCLUDE (TotalAmountRon, [Status], Kind) WHERE PartnerId IS NOT NULL;
DROP INDEX IX_JournalLine_ItemId ON fin.JournalLine;
CREATE INDEX IX_JournalLine_CompanyId_ItemId ON fin.JournalLine (CompanyId, ItemId) WHERE ItemId IS NOT NULL;
DROP INDEX IX_JournalLine_PartnerId ON fin.JournalLine;
CREATE INDEX IX_JournalLine_CompanyId_PartnerId ON fin.JournalLine (CompanyId, PartnerId) WHERE PartnerId IS NOT NULL;
DROP INDEX IX_PaymentOrder_PartnerId_Status ON fin.PaymentOrder;
CREATE INDEX IX_PaymentOrder_CompanyId_PartnerId_Status ON fin.PaymentOrder (CompanyId, PartnerId, [Status]) WHERE PartnerId IS NOT NULL;
DROP INDEX IX_VatEntry_PartnerId ON fin.VatEntry;
CREATE INDEX IX_VatEntry_CompanyId_PartnerId ON fin.VatEntry (CompanyId, PartnerId) WHERE PartnerId IS NOT NULL;
GO
