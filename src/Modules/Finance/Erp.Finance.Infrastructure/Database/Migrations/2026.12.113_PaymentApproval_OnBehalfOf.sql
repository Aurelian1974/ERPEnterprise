-- Inlocuitorii aprobatorilor (02.01, 3.4; A2): decizia luata de un inlocuitor pe perioada pastreaza UserId = cel care a decis si OnBehalfOfUserId = aprobatorul
-- in locul caruia a decis; regulile „nu aprobi doua niveluri” se aplica identitatii COALESCE(OnBehalfOfUserId, UserId). Tabelul e append-only (trigger): coloana se adauga
-- cu o valoare implicita NULL, deci fara a modifica randurile existente.
ALTER TABLE fin.PaymentApproval ADD OnBehalfOfUserId int NULL CONSTRAINT FK_PaymentApproval_OnBehalfOf REFERENCES core.[User] (Id);
GO
