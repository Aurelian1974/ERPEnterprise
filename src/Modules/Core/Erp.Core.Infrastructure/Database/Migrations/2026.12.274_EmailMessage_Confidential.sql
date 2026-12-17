-- Emailurile confidentiale (R14; 02.01, 4.7): textul cu un link de acces se pastreaza criptat cu cheile instalarii (BodyProtected) si se sterge dupa
-- trimitere; un mesaj netrimis pana la ExpiresAt nu mai pleaca (Status 3).
ALTER TABLE core.EmailMessage ADD
    BodyProtected bit          NOT NULL CONSTRAINT DF_EmailMessage_BodyProtected DEFAULT (0),
    ExpiresAt     datetime2(3) NULL;
