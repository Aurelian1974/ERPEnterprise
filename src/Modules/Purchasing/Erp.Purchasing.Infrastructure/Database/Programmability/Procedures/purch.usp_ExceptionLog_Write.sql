CREATE OR ALTER PROCEDURE purch.usp_ExceptionLog_Write
    @CompanyId     int,
    @ExceptionCode varchar(40),
    @DocType       varchar(40),
    @DocId         bigint,
    @DocLineId     bigint = NULL,
    @PartnerId     int = NULL,
    @AmountRon     decimal(19,4) = NULL,
    @Details       nvarchar(2000) = NULL,
    @RequestedBy   int,
    @ApprovedBy    int,
    @Reason        nvarchar(500)
AS
BEGIN
    -- O exceptie aprobata (02.04 A7 3.5), scrisa in tranzactia documentului care o aproba; doar INSERT.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    INSERT INTO purch.ExceptionLog (CompanyId, ExceptionCode, DocType, DocId, DocLineId, PartnerId, AmountRon, Details, RequestedBy, ApprovedBy, Reason)
    VALUES (@CompanyId, @ExceptionCode, @DocType, @DocId, @DocLineId, @PartnerId, @AmountRon, @Details, @RequestedBy, @ApprovedBy, @Reason);
END;
GO
