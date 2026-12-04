-- Nomenclatoarele livrate ale vanzarilor (02.03, V1 3.8): grupele comerciale, canalele, modurile de livrare si motivele. MERGE pe cod (MIG-06):
-- se insereaza doar ce lipseste; denumirile si activitatea schimbate de client raman ale lui (V1-A14). Zonele sunt ale firmei, fara seed.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE sales.CustomerGroup AS target
USING (VALUES
    (N'RETAIL',  N'Rețele de retail'),
    (N'HORECA',  N'Hoteluri, restaurante, cafenele'),
    (N'DISTRIB', N'Distribuitori și en-gros'),
    (N'INSTIT',  N'Instituții publice'),
    (N'PF',      N'Persoane fizice')
) AS source (Code, Name)
ON target.CodeKey = UPPER(source.Code)
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, IsSystem, CreatedBy) VALUES (source.Code, source.Name, 1, 1);

MERGE sales.SalesChannel AS target
USING (VALUES
    (N'TEREN',  N'Agent de teren'),
    (N'KAM',    N'Key account'),
    (N'TEL',    N'Telesales'),
    (N'ONLINE', N'Online / B2B'),
    (N'LICIT',  N'Licitații publice')
) AS source (Code, Name)
ON target.CodeKey = UPPER(source.Code)
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, IsSystem, CreatedBy) VALUES (source.Code, source.Name, 1, 1);

MERGE sales.ShippingMethod AS target
USING (VALUES
    (N'RIDIC',   N'Ridicare de către client', 1, 0),
    (N'PROPRIU', N'Transport propriu',        2, 1),
    (N'CURIER',  N'Curier',                   3, 0),
    (N'TERT',    N'Transportator terț',       4, 1)
) AS source (Code, Name, Kind, RequiresVehicle)
ON target.CodeKey = UPPER(source.Code)
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, Kind, RequiresVehicle, IsSystem, CreatedBy) VALUES (source.Code, source.Name, source.Kind, source.RequiresVehicle, 1, 1);

-- Motivele (34): tipul 1 oferta pierduta, 2 inchidere linie, 3 retur, 4 storno, 5 deblocare credit, 6 exceptie de pret (V2), 7 anulare, 8 diferenta
-- la pregatire sau la livrare (V4).
MERGE sales.ReasonCode AS target
USING (VALUES
    (1, N'PRET',         N'Preț necompetitiv',                                   0),
    (1, N'TERMEN',       N'Termen de livrare',                                   0),
    (1, N'CONCUR',       N'Clientul a ales alt furnizor',                        1),
    (1, N'BUGET',        N'Lipsă de buget la client',                            0),
    (1, N'AMANAT',       N'Proiect amânat',                                      0),
    (1, N'FARARASP',     N'Fără răspuns de la client',                           0),
    (2, N'CLIENTANUL',   N'Clientul a anulat comanda',                           0),
    (2, N'DUBLURA',      N'Comandă dublă',                                       0),
    (2, N'STOCLIPSA',    N'Marfă indisponibilă',                                 0),
    (2, N'PARTIAL',      N'Clientul acceptă livrarea parțială',                  0),
    (2, N'SUBPRAG',      N'Rest sub pragul de închidere automată',               0),
    (3, N'DETERIORAT',   N'Marfă deteriorată la transport',                      0),
    (3, N'EXPIRAT',      N'Termen de valabilitate scurt',                        0),
    (3, N'NECONFORM',    N'Marfă neconformă',                                    1),
    (3, N'GRESIT',       N'Livrare greșită',                                     0),
    (3, N'NECOMANDAT',   N'Marfă necomandată',                                   0),
    (3, N'NEVANDUT',     N'Marfă nevândută (acord de retur)',                    0),
    (4, N'EROARE',       N'Eroare de facturare',                                 0),
    (4, N'PRETGRESIT',   N'Preț greșit',                                         0),
    (4, N'CANTGRESITA',  N'Cantitate greșită',                                   0),
    (4, N'CLIENTGRESIT', N'Client greșit',                                       0),
    (5, N'PROMISIUNE',   N'Promisiune de plată scrisă',                          1),
    (5, N'GARANTIE',     N'Garanție primită',                                    1),
    (5, N'PLATAINCURS',  N'Plată în curs (ordin de plată emis)',                 1),
    (6, N'NEGOCIAT',     N'Preț negociat cu clientul',                           1),
    (6, N'CAMPANIE',     N'Campanie promoțională',                               0),
    (6, N'ALINIERE',     N'Aliniere la prețul concurenței',                      1),
    (6, N'CLIENTNOU',    N'Preț de introducere pentru client nou',               0),
    (7, N'RENUNTARE',    N'Clientul a renunțat',                                 0),
    (7, N'INTROGRESIT',  N'Document introdus greșit',                            0),
    (8, N'LIPSARAFT',    N'Lipsă la raft',                                       0),
    (8, N'DETDEPOZIT',   N'Deteriorat în depozit',                               0),
    (8, N'LOTSCURT',     N'Lot sub termenul minim al clientului',                0),
    (8, N'REFUZCLIENT',  N'Refuzat de client la livrare',                        0)
) AS source (Kind, Code, Name, RequiresNote)
ON target.Kind = source.Kind AND target.CodeKey = UPPER(source.Code)
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Kind, Code, Name, RequiresNote, IsSystem, CreatedBy) VALUES (source.Kind, source.Code, source.Name, source.RequiresNote, 1, 1);
