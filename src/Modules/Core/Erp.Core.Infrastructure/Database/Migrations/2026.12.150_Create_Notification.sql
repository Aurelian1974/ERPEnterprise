-- Notificarile aplicatiei (02.01, 4.7): una pe utilizator si eveniment, scrisa in tranzactia operatiei care o cere. InApp = apare in clopotel
-- (un utilizator care a oprit tipul in aplicatie primeste doar emailul). EmailMode: 0 fara email, 1 imediat (mesajul e in core.EmailMessage),
-- 2 in rezumatul zilnic, in asteptare, 3 in rezumatul zilnic, trimis. DedupKey face cererea idempotenta: aceeasi cheie pentru acelasi utilizator
-- nu mai creeaza un rand (de exemplu „licenta expira”, o data pe zi).
CREATE TABLE core.Notification (
    Id         bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Notification PRIMARY KEY,
    CompanyId  int               NULL CONSTRAINT FK_Notification_Company REFERENCES core.Company (Id),
    UserId     int               NOT NULL CONSTRAINT FK_Notification_User REFERENCES core.[User] (Id),
    TypeCode   varchar(80)       NOT NULL,
    Title      nvarchar(200)     NOT NULL,
    Body       nvarchar(1000)    NULL,
    Link       nvarchar(400)     NULL,
    EntityType varchar(60)       NULL,
    EntityId   bigint            NULL,
    DedupKey   varchar(120)      NULL,
    InApp      bit               NOT NULL CONSTRAINT DF_Notification_InApp DEFAULT (1),
    EmailMode  tinyint           NOT NULL CONSTRAINT DF_Notification_EmailMode DEFAULT (0),
    CreatedAt  datetime2(3)      NOT NULL CONSTRAINT DF_Notification_CreatedAt DEFAULT (sysutcdatetime()),
    ReadAt     datetime2(3)      NULL,
    CONSTRAINT CK_Notification_EmailMode CHECK (EmailMode IN (0, 1, 2, 3))
);
CREATE INDEX IX_Notification_UserId_Id ON core.Notification (UserId, Id DESC) WHERE InApp = 1;
CREATE INDEX IX_Notification_UserId_Unread ON core.Notification (UserId) WHERE InApp = 1 AND ReadAt IS NULL;
CREATE INDEX IX_Notification_Digest ON core.Notification (UserId, Id) WHERE EmailMode = 2;
CREATE UNIQUE INDEX UX_Notification_UserId_DedupKey ON core.Notification (UserId, DedupKey) WHERE DedupKey IS NOT NULL;
