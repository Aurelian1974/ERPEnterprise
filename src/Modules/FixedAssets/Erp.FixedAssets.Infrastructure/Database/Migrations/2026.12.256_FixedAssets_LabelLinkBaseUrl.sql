-- Adresa aplicatiei pentru linkul din codul QR al etichetei (decizia responsabilului proiectului, 13.12.2026, plan 5.3 punctul 9): cu adresa completata,
-- QR-ul fisei contine linkul spre fisa (care cere autentificare); goala, QR-ul contine doar numarul de inventar.
ALTER TABLE fa.FixedAssetSettings ADD LabelLinkBaseUrl nvarchar(300) NULL;
