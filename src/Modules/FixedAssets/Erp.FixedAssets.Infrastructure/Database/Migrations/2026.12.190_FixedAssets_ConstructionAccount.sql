-- Contul grupei de investitii in curs (02.15 M2.4): 231 devine sintetic, cu analiticele livrate 231.INV (investitiile propriu-zise) si 231.PRL (imobilizarile
-- facturate de preluat in registru, seed-ul Finantelor). Grupele de investitii care foloseau contul 231 trec pe 231.INV; cele cu alt cont ales de client raman.
UPDATE fa.AssetGroup SET AssetAccountCode = '231.INV' WHERE Nature = 4 AND AssetAccountCode = '231';
GO
