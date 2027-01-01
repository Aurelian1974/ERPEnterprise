-- Valoarea in lei cu care randul de urmarire al NIR-ului a intrat in stoc (02.04, A4 3.3, 4.11; R313), scrisa la validare. Returul la furnizor scoate marfa la ea: partile
-- unei linii rotunjite (3 loturi din 10,00 lei: 3,33 + 3,34 + 3,33) nu se pot reface din costul unitar. NULL in ciorna, pe NIR-ul de stornare si pe NIR-urile validate
-- inaintea acestei migrari, a caror marfa a intrat la cantitatea × costul unitar.
ALTER TABLE purch.GoodsReceiptLineTracking ADD CostAmountRon decimal(19,4) NULL;
GO
