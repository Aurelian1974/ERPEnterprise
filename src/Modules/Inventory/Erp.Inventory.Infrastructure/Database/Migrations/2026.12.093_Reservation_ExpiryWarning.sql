-- Stocuri S5.2 (02.05, S5 3.2): momentul avertizarii de expirare a rezervarii, ca jobul orar sa avertizeze o singura data.

ALTER TABLE inv.Reservation ADD ExpiryWarnedAt datetime2(3) NULL;
GO
