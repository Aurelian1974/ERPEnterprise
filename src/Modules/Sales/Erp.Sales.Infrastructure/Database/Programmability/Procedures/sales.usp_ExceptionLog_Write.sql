CREATE OR ALTER PROCEDURE sales.usp_ExceptionLog_Write
    @CompanyId     int,
    @ExceptionCode varchar(40),
    @DocType       varchar(40),
    @DocId         bigint,
    @DocLineId     bigint = NULL,
    @PartnerId     int = NULL,
    @AgentId       int = NULL,
    @AmountRon     decimal(19,4) = NULL,
    @Details       nvarchar(2000) = NULL,
    @RequestedBy   int,
    @ApprovedBy    int,
    @Reason        nvarchar(500)
AS
BEGIN
    -- O exceptie aprobata (02.03, V7 3.7), scrisa in tranzactia documentului care o aproba; doar INSERT.
    SET NOCOUNT ON;

    INSERT INTO sales.ExceptionLog (CompanyId, ExceptionCode, DocType, DocId, DocLineId, PartnerId, AgentId, AmountRon, Details, RequestedBy, ApprovedBy, Reason)
    VALUES (@CompanyId, @ExceptionCode, @DocType, @DocId, @DocLineId, @PartnerId, @AgentId, @AmountRon, @Details, @RequestedBy, @ApprovedBy, @Reason);
END;
GO
