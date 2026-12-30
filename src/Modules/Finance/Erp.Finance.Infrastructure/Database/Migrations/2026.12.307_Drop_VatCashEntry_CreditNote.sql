-- 02.02 (F3 3.7; R161): partea exigibila a notei de credit fara randuri pe cote se socoteste in ProportionalCreditVat (C#), din starea citita de
-- fin.usp_OpenItemVat_ProportionalNotes, la fel cand nota se inregistreaza si cand se desface o plata; procedura veche nu mai are apelant.
DROP PROCEDURE IF EXISTS fin.usp_VatCashEntry_CreditNote;
GO
