-- Nomenclatoarele INS de comert exterior (02.04 A6 3.6 si 3.7, pasul A6.1), in Nucleu, cu codul oficial drept cheie (abatere permanenta de
-- la SQL-13, ca la core.Country): nomenclatura combinata pe niveluri, termenii de livrare cu marcajele ERP-ului, natura tranzactiei si
-- modurile de transport. Termenii, natura si modurile sunt mici si ceruti de cheile straine din Achizitii, deci vin chiar aici; NC8
-- (15.080 de randuri) vine din seed-ul 43_CnCode_2026.sql. Actualizarile anuale trec prin loturile de import (analiza, apoi aplicarea).

-- Key: codul pentru sectiuni, capitole, pozitii, subpozitii si coduri NC8; pentru randurile de grupare „@” + CNKEY din XLS (din XML se
-- calculeaza aceeasi cheie: codul urmator completat la 10 cifre + 10, 20… dupa ordinea gruparilor consecutive).
CREATE TABLE core.CnCode (
    [Key]            varchar(16)       NOT NULL CONSTRAINT PK_CnCode PRIMARY KEY,
    Code             varchar(10)       NULL,
    Kind             tinyint           NOT NULL,
    ParentKey        varchar(16)       NULL,
    DashLevel        tinyint           NULL,
    SortOrder        int               NOT NULL,
    NameRo           nvarchar(1000)    NOT NULL,
    NameEn           nvarchar(1000)    NOT NULL,
    SupplementaryUom nvarchar(20)      NULL,
    ValidFrom        date              NOT NULL,
    ValidTo          date              NULL,
    SourceVersion    smallint          NOT NULL,
    ModifiedAt       datetime2(3)      NULL,
    ModifiedBy       int               NULL,
    CONSTRAINT CK_CnCode_Kind CHECK (Kind IN (1, 2, 3, 4, 5, 9)),
    CONSTRAINT CK_CnCode_Code CHECK ((Kind = 9 AND Code IS NULL) OR (Kind <> 9 AND Code IS NOT NULL)),
    CONSTRAINT CK_CnCode_Nc8 CHECK (Kind <> 5 OR (LEN(Code) = 8 AND Code NOT LIKE '%[^0-9]%')),
    CONSTRAINT CK_CnCode_Validity CHECK (ValidTo IS NULL OR ValidTo >= DATEADD(day, -1, ValidFrom))
);
CREATE UNIQUE INDEX UX_CnCode_Code ON core.CnCode (Code) WHERE Code IS NOT NULL;
CREATE INDEX IX_CnCode_Parent ON core.CnCode (ParentKey, SortOrder);
GO

CREATE TABLE core.DeliveryTerm (
    Code                     char(3)        NOT NULL CONSTRAINT PK_DeliveryTerm PRIMARY KEY,
    NameRo                   nvarchar(200)  NOT NULL,
    NameEn                   nvarchar(200)  NOT NULL,
    MainCarriagePaidBySeller bit            NOT NULL,
    InsurancePaidBySeller    bit            NOT NULL,
    IsActive                 bit            NOT NULL CONSTRAINT DF_DeliveryTerm_IsActive DEFAULT (1),
    ModifiedAt               datetime2(3)   NULL,
    ModifiedBy               int            NULL
);
GO

CREATE TABLE core.TransactionNature (
    Code       varchar(3)     NOT NULL CONSTRAINT PK_TransactionNature PRIMARY KEY,
    ParentCode varchar(3)     NULL CONSTRAINT FK_TransactionNature_Parent REFERENCES core.TransactionNature (Code),
    NameRo     nvarchar(400)  NOT NULL,
    NameEn     nvarchar(400)  NOT NULL,
    IsActive   bit            NOT NULL CONSTRAINT DF_TransactionNature_IsActive DEFAULT (1),
    ModifiedAt datetime2(3)   NULL,
    ModifiedBy int            NULL
);
GO

CREATE TABLE core.TransportMode (
    Code       char(1)        NOT NULL CONSTRAINT PK_TransportMode PRIMARY KEY,
    NameRo     nvarchar(100)  NOT NULL,
    NameEn     nvarchar(100)  NOT NULL,
    IsActive   bit            NOT NULL CONSTRAINT DF_TransportMode_IsActive DEFAULT (1),
    ModifiedAt datetime2(3)   NULL,
    ModifiedBy int            NULL
);
GO

-- Lotul de import (3.7): analiza scrie doar propunerile; nimic nu ajunge in nomenclatoare pana la aplicare.
-- SourceKind: 1 XLS, 2 XML. Status: 1 Analizat, 2 Aplicat, 9 Abandonat.
CREATE TABLE core.NomenclatureImportBatch (
    Id         int IDENTITY(1,1) NOT NULL CONSTRAINT PK_NomenclatureImportBatch PRIMARY KEY,
    [Year]     smallint          NOT NULL,
    SourceKind tinyint           NOT NULL,
    FileName   nvarchar(260)     NOT NULL,
    Nomenclatures varchar(100)   NOT NULL,
    Status     tinyint           NOT NULL CONSTRAINT DF_NomenclatureImportBatch_Status DEFAULT (1),
    CreatedAt  datetime2(3)      NOT NULL CONSTRAINT DF_NomenclatureImportBatch_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy  int               NOT NULL,
    AppliedAt  datetime2(3)      NULL,
    AppliedBy  int               NULL,
    CONSTRAINT CK_NomenclatureImportBatch_Source CHECK (SourceKind IN (1, 2)),
    CONSTRAINT CK_NomenclatureImportBatch_Status CHECK (Status IN (1, 2, 9))
);
GO

-- O propunere: Nomenclature CN / DT (termeni de livrare) / TN (natura) / TM (transport); ChangeKind 1 nou, 2 eliminat, 3 modificat.
-- Decision: 0 nedecis, 1 acceptat, 2 respins (cu motiv, pastrat pentru audit). Replacements: codurile NC8 noi din aceeasi subpozitie SA,
-- separate prin virgula; ReplacementCode = cel ales (propus automat cand e unul singur); ReviewItems = articolele raman la revizuit.
CREATE TABLE core.NomenclatureImportLine (
    Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_NomenclatureImportLine PRIMARY KEY,
    BatchId          int               NOT NULL CONSTRAINT FK_NomenclatureImportLine_Batch REFERENCES core.NomenclatureImportBatch (Id),
    Nomenclature     varchar(2)        NOT NULL,
    ChangeKind       tinyint           NOT NULL,
    [Key]            varchar(16)       NOT NULL,
    Code             varchar(10)       NULL,
    Kind             tinyint           NULL,
    ParentKey        varchar(16)       NULL,
    DashLevel        tinyint           NULL,
    SortOrder        int               NULL,
    OldNameRo        nvarchar(1000)    NULL,
    NewNameRo        nvarchar(1000)    NULL,
    NewNameEn        nvarchar(1000)    NULL,
    OldSupplementaryUom nvarchar(20)   NULL,
    NewSupplementaryUom nvarchar(20)   NULL,
    OldParentKey     varchar(16)       NULL,
    Replacements     varchar(200)      NULL,
    ReplacementCode  varchar(10)       NULL,
    ReviewItems      bit               NOT NULL CONSTRAINT DF_NomenclatureImportLine_Review DEFAULT (0),
    Decision         tinyint           NOT NULL CONSTRAINT DF_NomenclatureImportLine_Decision DEFAULT (0),
    DecisionReason   nvarchar(500)     NULL,
    CONSTRAINT CK_NomenclatureImportLine_Nomenclature CHECK (Nomenclature IN ('CN', 'DT', 'TN', 'TM')),
    CONSTRAINT CK_NomenclatureImportLine_Change CHECK (ChangeKind IN (1, 2, 3)),
    CONSTRAINT CK_NomenclatureImportLine_Decision CHECK (Decision IN (0, 1, 2))
);
CREATE INDEX IX_NomenclatureImportLine_Batch ON core.NomenclatureImportLine (BatchId, Nomenclature, ChangeKind);
GO

CREATE TYPE core.NomenclatureImportLineList AS TABLE (
    Nomenclature        varchar(2)     NOT NULL,
    ChangeKind          tinyint        NOT NULL,
    [Key]               varchar(16)    NOT NULL,
    Code                varchar(10)    NULL,
    Kind                tinyint        NULL,
    ParentKey           varchar(16)    NULL,
    DashLevel           tinyint        NULL,
    SortOrder           int            NULL,
    OldNameRo           nvarchar(1000) NULL,
    NewNameRo           nvarchar(1000) NULL,
    NewNameEn           nvarchar(1000) NULL,
    OldSupplementaryUom nvarchar(20)   NULL,
    NewSupplementaryUom nvarchar(20)   NULL,
    OldParentKey        varchar(16)    NULL,
    Replacements        varchar(200)   NULL,
    ReplacementCode     varchar(10)    NULL
);
GO

-- Codul NC8 propriu al variantei (gol = codul articolului). Codul articolului ramane nvarchar(10) pentru compatibilitate; procedurile
-- primesc doar coduri NC8 valabile (50051).
ALTER TABLE core.ItemVariant ADD CnCode varchar(8) NULL;
GO

-- Termenii de livrare (INS 2026) cu marcajele ERP-ului: C… si D… au transportul principal platit de vanzator; CIF si CIP si asigurarea.
INSERT INTO core.DeliveryTerm (Code, NameRo, NameEn, MainCarriagePaidBySeller, InsurancePaidBySeller) VALUES
    ('EXW', N'franco fabrica', N'ex-works', 0, 0),
    ('FCA', N'franco transportator', N'free carrier', 0, 0),
    ('FAS', N'franco de-a lungul vasului', N'free alongside ship', 0, 0),
    ('FOB', N'franco la bord', N'free on board', 0, 0),
    ('CFR', N'cost si navlu', N'cost and freight (C&F)', 1, 0),
    ('CIF', N'cost, asigurare si navlu', N'cost, insurance and freight', 1, 1),
    ('CPT', N'transport platit pana la', N'carriage paid to', 1, 0),
    ('CIP', N'transport si asigurare platite pana la', N'carriage and insurance paid to', 1, 1),
    ('DAP', N'livrat la locul convenit', N'delivered at place', 1, 0),
    ('DPU', N'livrat la locul de descarcare', N'delivered at place unloaded', 1, 0),
    ('DDP', N'livrat cu taxele vamale platite', N'delivered duty paid', 1, 0),
    ('XXX', N'alti termeni de livrare decat cei mai sus mentionati', N'delivery terms other than the above', 0, 0);

INSERT INTO core.TransportMode (Code, NameRo, NameEn) VALUES
    ('1', N'Transport maritim', N'Sea transport'),
    ('2', N'Transport feroviar', N'Rail transport'),
    ('3', N'Transport rutier', N'Road transport'),
    ('4', N'Transport aerian', N'Air transport'),
    ('5', N'Expediere prin poştă', N'Postal consignment'),
    ('7', N'Transport prin instalatii de transport fixe', N'Fixed transport installations'),
    ('8', N'Transport naval pe căi navigabile interioare', N'Inland waterway transport'),
    ('9', N'Propulsie proprie', N'Own propulsion');
GO

-- Natura tranzactiei (INS 2026): 9 grupe si 19 coduri; grupele 6 si 8 nu au subcoduri si se folosesc ca atare.
INSERT INTO core.TransactionNature (Code, ParentCode, NameRo, NameEn) VALUES
    ('1', NULL, N'Tranzacții care implică schimb de proprietate efectiv, cu compensații financiare', N'Transactions involving actual change of ownership with financial compensation'),
    ('11', '1', N'Achiziţie / vânzare definitivă, exceptând comerțul direct cu/realizat de către consumatorii privați', N'Outright sale/purchase except direct trade with/by private consumers'),
    ('12', '1', N'Comerț direct cu/realizat de către consumatorii privați (inclusiv vânzarea la distanță)', N'Direct trade with/by private consumers (incl. distance sale)'),
    ('2', NULL, N'Returnări şi înlocuiri de bunuri în mod gratuit după înregistrarea tranzacţiei iniţiale', N'Return and replacement of goods free of charge after registration of the original transaction'),
    ('21', '2', N'Returnări de bunuri', N'Return of goods'),
    ('22', '2', N'Înlocuiri de bunuri returnate', N'Replacement for returned goods'),
    ('23', '2', N'Înlocuiri - de exemplu, sub garanţie - de bunuri care nu au fost returnate', N'Replacement (e.g. under warranty) for goods not being returned'),
    ('3', NULL, N'Tranzacții care implică intenția unui schimb de proprietate sau schimb de proprietate efectiv, fără compensații financiare', N'Transactions involving intended change of ownership or change of ownership without financial compensation'),
    ('31', '3', N'Mișcări către/de la un antrepozit (excluzând stocurile la dispoziția clientului și stocurile în regim de consignație)', N'Movements to/from a warehouse (excluding call-off and consignment stock)'),
    ('32', '3', N'Furnizarea pentru vânzare la vedere sau cu testare (inclusiv stocurile la dispoziția clientului și stocurile în regim de consignație)', N'Supply for sale on approval or after trial (including call-off and consignment stock)'),
    ('33', '3', N'Leasing financiar', N'Financial leasing'),
    ('34', '3', N'Tranzacții care implică transferul proprietății fără compensații financiare', N'Transactions involving transfer of ownership without financial compensation'),
    ('4', NULL, N'Tranzacții în vederea prelucrării sub contract (”lohn” - fără schimb de proprietate)', N'Transactions with a view to processing under contract (not involving change of ownership)'),
    ('41', '4', N'Bunuri destinate reintroducerii în statul membru/țara de export inițial(ă)', N'Goods expected to return to the initial Member State/country of export'),
    ('42', '4', N'Bunuri care nu sunt destinate reintroducerii în statul membru/țara de export inițial(ă)', N'Goods not expected to return to the initial Member State/country of export'),
    ('43', '4', N'Bunuri destinate prelucrării, considerate din punct de vedere fiscal drept achiziţii/livrari intracomunitare asimilate', N'Goods for processing treated as assimilated intra-community acquisitions/deliveries from fiscal point of view'),
    ('5', NULL, N'Tranzacții în urma prelucrării sub contract (”lohn” - fără schimb de proprietate)', N'Transactions following processing under contract (not involving change of ownership)'),
    ('51', '5', N'Bunuri reintroduse în statul membru/țara de export inițial(ă)', N'Goods returning to the initial Member State/ country of export'),
    ('52', '5', N'Bunuri care nu sunt reintroduse în statul membru/țara de export inițial(ă)', N'Goods not returning to the initial Member State/ country of export'),
    ('53', '5', N'Bunuri obţinute în urma prelucrării produselor anterior declarate cu codul de natura tranzacţiei 4.3', N'Goods obtained after processing of goods previously declared under code 4.3'),
    ('6', NULL, N'Tranzacţii particulare înregistrate pentru scopuri naţionale', N'Particular transactions recorded for national purposes'),
    ('7', NULL, N'Tranzacții în vederea/ca urmare a vămuirii (fără schimb de proprietate, referitoare la bunuri care fac obiectul cvasi-importului sau cvasi-exportului)', N'Transactions with a view to/following customs clearance (not involving change of ownership, related to goods in quasi-import or export)'),
    ('71', '7', N'Punerea bunurilor în liberă circulație într-un stat membru în vederea unui export ulterior către un alt stat membru', N'Release of goods for free circulation in a Member State with a subsequent export to another Member State'),
    ('72', '7', N'Transportul bunurilor dintr-un stat membru în alt stat membru pentru plasarea bunurilor în regim de export', N'Transportation of goods from one Member State to another Member State to place the goods under the export procedure'),
    ('8', NULL, N'Tranzacţii care implică furnizarea de materiale de construcţie şi echipament tehnic în cadrul unui contract general de construcţii sau construcţii civile pentru care nu este necesară o facturare separată a bunurilor, fiind emisă numai o factură pentru totalitatea contractului', N'Transactions involving the supply of building materials and technical equipment under a general construction or civil engineering contract for which no separate invoicing of the goods is required and an invoice for the total contract is issued'),
    ('9', NULL, N'Alte tranzacţii care nu pot fi clasificate la alte coduri', N'Other transactions which cannot be classified under other codes'),
    ('91', '9', N'Închirieri, împrumuturi, leasing operaţional cu durata de peste 24 de luni', N'Hire, loan, and operational leasing longer than 24 months'),
    ('99', '9', N'Altele', N'Other');
GO
