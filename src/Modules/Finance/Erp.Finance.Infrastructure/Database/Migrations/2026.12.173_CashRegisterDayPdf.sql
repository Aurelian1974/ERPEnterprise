-- PDF-ul registrului de casa atasat zilei inchise (F1 4.2 pasul 3; RAMAS 2.2): atasamentul din core.Attachment (hash SHA-256), generat de consumatorul
-- RegistruCasaInchis. Redeschiderea il desprinde (fisierul ramane in istoric), iar noua inchidere ataseaza un PDF nou.
ALTER TABLE fin.CashRegisterDay ADD RegisterAttachmentId int NULL
    CONSTRAINT FK_CashRegisterDay_Attachment_Register REFERENCES core.Attachment (Id);
GO
CREATE INDEX IX_CashRegisterDay_RegisterAttachmentId ON fin.CashRegisterDay (RegisterAttachmentId) WHERE RegisterAttachmentId IS NOT NULL;
