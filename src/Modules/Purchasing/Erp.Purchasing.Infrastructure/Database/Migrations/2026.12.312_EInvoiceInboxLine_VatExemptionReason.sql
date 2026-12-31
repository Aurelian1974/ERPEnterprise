-- Motivul scutirii din e-Factura (02.04, A5 3.1, 4.7; R303): codul (BT-121) si textul (BT-120) scrise de furnizor pe categoria de TVA a liniei. Se pastreaza si se arata,
-- nu intra in calcul. NULL la cota normala, la XML-ul care nu il are si la elementele intrate in inbox inaintea acestei migrari.
ALTER TABLE purch.EInvoiceInboxLine ADD VatExemptionReasonCode varchar(30) NULL, VatExemptionReason nvarchar(500) NULL;
GO
