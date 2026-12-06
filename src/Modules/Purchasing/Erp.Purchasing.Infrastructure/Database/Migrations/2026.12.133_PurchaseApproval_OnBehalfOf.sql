-- Inlocuitorii aprobatorilor (02.01, 3.4; A2): cand o decizie e luata de un inlocuitor pe perioada, UserId ramane cel care a decis, iar OnBehalfOfUserId arata
-- aprobatorul in locul caruia a decis. Regulile (un singur aprobator pe nivel, nu doua niveluri, MinApprovers) se aplica identitatii COALESCE(OnBehalfOfUserId, UserId).
ALTER TABLE purch.PurchaseApproval ADD OnBehalfOfUserId int NULL CONSTRAINT FK_PurchaseApproval_OnBehalfOf REFERENCES core.[User] (Id);
GO
