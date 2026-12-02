-- Tranzactia din care s-a copiat una proprie (Achizitii A1 4.1; Nucleu 3.6.7): afisata in fisa si la „Copiaza”.
ALTER TABLE core.TransactionType ADD CopiedFromId int NULL
    CONSTRAINT FK_TransactionType_CopiedFrom REFERENCES core.TransactionType (Id);
GO
