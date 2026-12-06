-- Inlocuitorii aprobatorilor pe perioada (02.01, 3.4; A2): in intervalul ValidFrom–ValidTo (inclusiv) SubstituteUserId poate decide in locul lui UserId
-- (concediu, delegatie). Modulele cu fluxuri de aprobare (Achizitii, Finante) intreaba core.fn_ActingUsers. Inlocuirea nu se inlantuie: inlocuitorul unui
-- inlocuitor nu primeste dreptul. Ambii utilizatori apartin firmei (au un rol pe ea).
CREATE TABLE core.ApproverSubstitute (
    Id                int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ApproverSubstitute PRIMARY KEY,
    CompanyId         int               NOT NULL CONSTRAINT FK_ApproverSubstitute_Company REFERENCES core.Company (Id),
    UserId            int               NOT NULL CONSTRAINT FK_ApproverSubstitute_User REFERENCES core.[User] (Id),
    SubstituteUserId  int               NOT NULL CONSTRAINT FK_ApproverSubstitute_Substitute REFERENCES core.[User] (Id),
    ValidFrom         date              NOT NULL,
    ValidTo           date              NOT NULL,
    Reason            nvarchar(200)     NULL,
    CreatedAt         datetime2(3)      NOT NULL CONSTRAINT DF_ApproverSubstitute_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int               NOT NULL,
    ModifiedAt        datetime2(3)      NULL,
    ModifiedBy        int               NULL,
    RowVersion        rowversion        NOT NULL,
    CONSTRAINT CK_ApproverSubstitute_Period CHECK (ValidTo >= ValidFrom),
    CONSTRAINT CK_ApproverSubstitute_Self CHECK (SubstituteUserId <> UserId)
);
CREATE INDEX IX_ApproverSubstitute_User ON core.ApproverSubstitute (CompanyId, UserId, ValidFrom, ValidTo);
CREATE INDEX IX_ApproverSubstitute_Substitute ON core.ApproverSubstitute (CompanyId, SubstituteUserId, ValidFrom, ValidTo);
GO
