-- Stocuri, S6.4: API-ul de numarare pentru terminale si WMS (02.05, S6 6): codurile scanate (cod de bare, GTIN, CKU) se rezolva in lot.

CREATE TYPE inv.tt_Code AS TABLE (
    Code varchar(50) NOT NULL PRIMARY KEY
);
GO
