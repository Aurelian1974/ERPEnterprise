-- Stocuri S5.3 (02.05, S5 3.2, 6): numerotarea liniilor sursa ale rezervarilor manuale (SourceModule = 'MANUAL'), unice ca la orice linie.

CREATE SEQUENCE inv.seq_ManualReservation AS bigint START WITH 1 INCREMENT BY 1 CACHE 20;
GO
