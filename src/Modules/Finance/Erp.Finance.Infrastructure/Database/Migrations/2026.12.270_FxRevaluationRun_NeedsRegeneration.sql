-- Reevaluarea valutara (02.02, F4 5.2): ciorna unei luni se marcheaza „de regenerat” cand Nucleul salveaza un curs nou al lunii
-- (consumatorul CursValutarActualizat); regenerarea stinge marcajul.
ALTER TABLE fin.FxRevaluationRun
    ADD NeedsRegeneration bit NOT NULL CONSTRAINT DF_FxRevaluationRun_NeedsRegeneration DEFAULT (0);
