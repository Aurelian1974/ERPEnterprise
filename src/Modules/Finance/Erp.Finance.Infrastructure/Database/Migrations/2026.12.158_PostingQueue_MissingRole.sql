-- 02.02 Contabilitate, C2 4.4 (macheta c2-04): rolul de cont lipsa al randului din coada „De contat”, ca utilizatorul sa-i seteze contul
-- direct din ecran si sa reincerce randurile cu acelasi rol. NULL pentru celelalte motive si pentru randurile de dinainte.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF COL_LENGTH('fin.PostingQueue', 'MissingRole') IS NULL
    ALTER TABLE fin.PostingQueue ADD MissingRole varchar(50) NULL;
