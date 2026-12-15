CREATE OR ALTER PROCEDURE core.usp_ReportSchedule_Complete
    @Id         int,
    @RanAt      datetime2(3),
    @NextRunAt  datetime2(3),
    @Status     tinyint = NULL,
    @Message    nvarchar(500) = NULL
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Muta programarea la urmatoarea rulare (inainte de trimitere, ca o cadere sa nu duplice mesajele) si apoi ii inregistreaza rezultatul (02.01, 3.5; A4.3).
    -- Primul apel da doar @NextRunAt si @RanAt; al doilea pune si starea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE core.ReportSchedule
    SET LastRunAt = @RanAt, NextRunAt = @NextRunAt, LastStatus = COALESCE(@Status, LastStatus), LastMessage = IIF(@Status IS NULL, LastMessage, @Message)
    WHERE Id = @Id;
END;
