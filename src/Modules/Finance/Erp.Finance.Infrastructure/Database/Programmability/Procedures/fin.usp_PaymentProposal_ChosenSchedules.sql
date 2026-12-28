CREATE OR ALTER PROCEDURE fin.usp_PaymentProposal_ChosenSchedules
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- Ratele alese in Scadentar pentru o propunere de plata (F5 4.3; R251): generarea ordinelor le verifica pe ele. Fara randuri: propunerea a luat tot ce
    -- era scadent pana la data-limita.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.OpenItemScheduleId
    FROM fin.PaymentProposalSchedule AS s JOIN fin.PaymentProposal AS p ON p.Id = s.PaymentProposalId
    WHERE s.PaymentProposalId = @Id AND p.CompanyId = @CompanyId
    ORDER BY s.OpenItemScheduleId;
END;
