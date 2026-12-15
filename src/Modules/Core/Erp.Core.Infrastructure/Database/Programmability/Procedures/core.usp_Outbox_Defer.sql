CREATE OR ALTER PROCEDURE core.usp_Outbox_Defer
    @Id            bigint,
    @Reason        nvarchar(2000),
    @NextAttemptAt datetime2(3)
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem: prelucreaza dupa Id randurile tuturor firmelor.
    -- Mesajul are consumatori in module nelicentiate (02.01, 4.4 pasul 3; N4.1): ramane neprocesat, fara sa consume incercari, si se reia la
    -- @NextAttemptAt; dupa activarea modulului se livreaza doar consumatorilor care nu l-au notat inca in core.InboxProcessed.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    UPDATE core.Outbox
    SET LastError = @Reason, NextAttemptAt = @NextAttemptAt
    WHERE Id = @Id AND Status = 0;
END;
