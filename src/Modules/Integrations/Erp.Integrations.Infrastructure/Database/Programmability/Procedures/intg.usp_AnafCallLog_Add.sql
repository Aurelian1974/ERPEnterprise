CREATE OR ALTER PROCEDURE intg.usp_AnafCallLog_Add
    @At            datetime2(3),
    @ConnectionId  int = NULL,
    @Service       varchar(30),
    @Method        varchar(10),
    @Path          varchar(400),
    @StatusCode    int = NULL,
    @DurationMs    int,
    @CorrelationId uniqueidentifier = NULL,
    @Error         nvarchar(400) = NULL
AS
BEGIN
    -- Un apel HTTP catre ANAF (02.14, 4.2): calea fara parametri sensibili, fara token-uri si fara corpuri.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    INSERT INTO intg.AnafCallLog (At, ConnectionId, Service, Method, Path, StatusCode, DurationMs, CorrelationId, Error)
    VALUES (@At, @ConnectionId, @Service, @Method, LEFT(@Path, 400), @StatusCode, @DurationMs, @CorrelationId, LEFT(@Error, 400));
END;
