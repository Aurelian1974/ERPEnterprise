-- Achizitii A7.1 (02.04, A7 3.5, 3.6): jurnalul de exceptii aprobate (doar adaugare: triggerul refuza UPDATE si DELETE cu 53808) si setarile A7 pe PurchaseSettings
-- (folosite de performanta si evaluare, A7.2–A7.3).

ALTER TABLE purch.PurchaseSettings ADD
    OtdEarlyDays             tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_OtdEarly DEFAULT (2),
    OtdLateDays              tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_OtdLate DEFAULT (0),
    CompleteTolerancePct     decimal(9,4)  NOT NULL CONSTRAINT DF_PurchaseSettings_CompleteTol DEFAULT (2),
    ScoreWeightDelivery      tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_WDelivery DEFAULT (40),
    ScoreWeightQuality       tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_WQuality DEFAULT (30),
    ScoreWeightPrice         tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_WPrice DEFAULT (15),
    ScoreWeightInvoicing     tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_WInvoicing DEFAULT (10),
    ScoreWeightResponsiveness tinyint      NOT NULL CONSTRAINT DF_PurchaseSettings_WResponsive DEFAULT (5),
    ClassAMin                decimal(9,4)  NOT NULL CONSTRAINT DF_PurchaseSettings_ClassA DEFAULT (85),
    ClassBMin                decimal(9,4)  NOT NULL CONSTRAINT DF_PurchaseSettings_ClassB DEFAULT (70),
    MinDeliveriesForScore    smallint      NOT NULL CONSTRAINT DF_PurchaseSettings_MinDeliveries DEFAULT (5),
    LeadTimeProposalDays     decimal(9,4)  NOT NULL CONSTRAINT DF_PurchaseSettings_LeadProposal DEFAULT (1),
    EvaluationFrequencyMonths tinyint      NOT NULL CONSTRAINT DF_PurchaseSettings_EvalFrequency DEFAULT (12),
    EvaluationMinSpendRon    decimal(19,4) NOT NULL CONSTRAINT DF_PurchaseSettings_EvalMinSpend DEFAULT (10000),
    AutoWeightPct            tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_AutoWeight DEFAULT (80),
    BuyerDataScope           tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_BuyerScope DEFAULT (0),
    SingleSourceSharePct     decimal(9,4)  NOT NULL CONSTRAINT DF_PurchaseSettings_SingleSource DEFAULT (80),
    CONSTRAINT CK_PurchaseSettings_ScoreWeights CHECK (ScoreWeightDelivery + ScoreWeightQuality + ScoreWeightPrice + ScoreWeightInvoicing + ScoreWeightResponsiveness = 100),
    CONSTRAINT CK_PurchaseSettings_Classes CHECK (ClassBMin < ClassAMin AND ClassAMin <= 100 AND ClassBMin >= 0),
    CONSTRAINT CK_PurchaseSettings_BuyerScope CHECK (BuyerDataScope IN (0, 1)),
    CONSTRAINT CK_PurchaseSettings_AutoWeight CHECK (AutoWeightPct <= 100);
GO

CREATE TABLE purch.ExceptionLog (
    Id             bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ExceptionLog PRIMARY KEY,
    CompanyId      int               NOT NULL CONSTRAINT FK_ExceptionLog_Company REFERENCES core.Company (Id),
    OccurredAt     datetime2(3)      NOT NULL CONSTRAINT DF_ExceptionLog_OccurredAt DEFAULT (sysutcdatetime()),
    ExceptionCode  varchar(40)       NOT NULL,
    DocType        varchar(40)       NOT NULL,
    DocId          bigint            NOT NULL,
    DocLineId      bigint            NULL,
    PartnerId      int               NULL CONSTRAINT FK_ExceptionLog_Partner REFERENCES core.Partner (Id),
    AmountRon      decimal(19,4)     NULL,
    Details        nvarchar(2000)    NULL,
    RequestedBy    int               NOT NULL CONSTRAINT FK_ExceptionLog_Requested REFERENCES core.[User] (Id),
    ApprovedBy     int               NOT NULL CONSTRAINT FK_ExceptionLog_Approved REFERENCES core.[User] (Id),
    Reason         nvarchar(500)     NOT NULL,
    CONSTRAINT CK_ExceptionLog_Details CHECK (Details IS NULL OR ISJSON(Details) = 1)
);
CREATE INDEX IX_ExceptionLog_Occurred ON purch.ExceptionLog (CompanyId, OccurredAt);
CREATE INDEX IX_ExceptionLog_Document ON purch.ExceptionLog (DocType, DocId);
CREATE INDEX IX_ExceptionLog_Approver ON purch.ExceptionLog (ApprovedBy, OccurredAt);
GO

-- Doar adaugare (SP-18, A7 regula 5): orice UPDATE sau DELETE e refuzat.
CREATE TRIGGER purch.TR_ExceptionLog_Immutable ON purch.ExceptionLog
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    THROW 53808, N'Jurnalul de excepții nu se modifică și nu se șterge.', 1;
END;
GO
