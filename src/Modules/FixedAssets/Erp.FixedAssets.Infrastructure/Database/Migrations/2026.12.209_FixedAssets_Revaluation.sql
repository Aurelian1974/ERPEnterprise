-- 02.15 M4 3.2, pasul M4.4: reevaluarea ocazionala (MVM-REV) si transferul surplusului in AML.
-- * fa.AssetValueChangeBook.HistoricalDepreciation: cota lunara a planului dinaintea primei reevaluari a regimului (amortizarea pe costul istoric), din
--   care AML calculeaza transferul lunar 105 = 1175 (diferenta fata de amortizarea pe valoarea reevaluata, M1 3.11 RevaluationSurplusTransfer = 1);
-- * fa.AssetValueChangeBookDeltaList: efectul pe regim calculat in aplicatie (calculatorul reevaluarii in C#, decizia 3 a detalierii M4), scris de
--   validare in jurnalul de valori.
-- Valoarea justa din raportul evaluatorului sta in fa.AssetValueChangeLine.RecoverableValue (valoarea din raport, M4.3).

ALTER TABLE fa.AssetValueChangeBook ADD HistoricalDepreciation decimal(19,4) NULL
    CONSTRAINT CK_AssetValueChangeBook_Historical CHECK (HistoricalDepreciation >= 0);
GO

CREATE TYPE fa.AssetValueChangeBookDeltaList AS TABLE (
    LineId              bigint         NOT NULL,
    BookCode            varchar(4)     NOT NULL,
    GrossDelta          decimal(19,4)  NOT NULL,
    DepreciationDelta   decimal(19,4)  NOT NULL,
    ImpairmentDelta     decimal(19,4)  NOT NULL,
    ReserveDelta        decimal(19,4)  NOT NULL,
    PRIMARY KEY (LineId, BookCode)
);
GO
