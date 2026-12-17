-- Migrare ids (R14; 02.01, 11.2): cererile acceptate de recuperare a parolei prin e-mail, numai pentru limita pe ora a contului. Jurnalul cererilor
-- e core.LoginEvent; linkul nu se pastreaza aici (tokenul ASP.NET Core Identity e legat de SecurityStamp). Randurile mai vechi de o zi se sterg la
-- urmatoarea cerere.
-- SQL-19, exceptie: fara coloanele de audit, ca ids.UserSession: randul e scris de utilizatorul neautentificat si nu se modifica.
CREATE TABLE ids.PasswordResetRequest (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PasswordResetRequest PRIMARY KEY,
    UserAccountId int                  NOT NULL CONSTRAINT FK_PasswordResetRequest_UserAccount REFERENCES ids.UserAccount (Id),
    RequestedAt   datetime2(3)         NOT NULL CONSTRAINT DF_PasswordResetRequest_RequestedAt DEFAULT (sysutcdatetime())
);
GO

CREATE INDEX IX_PasswordResetRequest_UserAccountId_RequestedAt ON ids.PasswordResetRequest (UserAccountId, RequestedAt);
