-- Achizitii A4.3 (02.04, A4 4.10): stornarea NIR-ului. NIR-ul de stornare e un NIR cu numar nou, IsReversal = 1 si ReversalOfId spre original; liniile lui pastreaza
-- cantitatile pozitive (CK_GoodsReceiptLine_Qty ramane valabil), iar semnul il aplica procedurile (stoc, tiparire, contare). ReversalOfLineId leaga fiecare linie de stornare de
-- linia stornata; o linie a originalului e „stornata” cand exista o astfel de linie. Stornarea partiala lasa originalul „Validat”, cu liniile stornate marcate.
ALTER TABLE purch.GoodsReceiptLine ADD ReversalOfLineId bigint NULL
    CONSTRAINT FK_GoodsReceiptLine_ReversalOf REFERENCES purch.GoodsReceiptLine (Id);
GO
CREATE UNIQUE INDEX UX_GoodsReceiptLine_ReversalOf ON purch.GoodsReceiptLine (ReversalOfLineId) WHERE ReversalOfLineId IS NOT NULL;
GO
ALTER TABLE purch.GoodsReceipt ADD ReversalReason nvarchar(500) NULL;
GO
