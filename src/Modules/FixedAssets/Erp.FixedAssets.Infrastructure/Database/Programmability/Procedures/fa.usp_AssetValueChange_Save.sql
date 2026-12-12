CREATE OR ALTER PROCEDURE fa.usp_AssetValueChange_Save
    @Id                 bigint = NULL,
    @CompanyId          int,
    @UserId             int,
    @TransactionTypeId  int,
    @ChangeKind         varchar(20),
    @DocumentDate       date,
    @EffectiveMonth     date,
    @ReasonId           int = NULL,
    @ConstructionId     bigint = NULL,
    @Notes              nvarchar(1000) = NULL,
    @RowVersion         binary(8) = NULL,
    @Lines              fa.AssetValueChangeLineList READONLY
AS
BEGIN
    -- Ciorna documentului de modificare a valorii (02.15 M4 3.2), in tranzactia aplicatiei (SP-03): antetul si liniile, inlocuite la fiecare salvare.
    -- Felul (ChangeKind) il da comportamentul tranzactiei, din aplicatie. Fisele firmei, cu numar; pe modernizare (M4.2): fise in functiune, in
    -- conservare sau amortizate complet (65401), suma pozitiva (65410), linia pe toate regimurile, componenta numai pe grupele cu componente amortizate
    -- separat si nu pe o componenta. 65015 inexistenta, 65016 versiunea, 65405 documentul nu e ciorna, 65406 date invalide. Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM @Lines)
        THROW 65406, N'Documentul are cel puțin o fișă.', 1;
    IF @ChangeKind NOT IN ('IMPROVEMENT', 'IMPAIRMENT', 'IMPAIRMENT_REVERSAL', 'REVALUATION', 'ESTIMATE', 'RECLASS')
        THROW 65406, N'Felul documentului nu este cunoscut.', 1;
    IF DAY(@EffectiveMonth) <> 1 OR @EffectiveMonth < DATEFROMPARTS(YEAR(@DocumentDate), MONTH(@DocumentDate), 1)
        THROW 65406, N'Luna efectului este prima zi a unei luni, cel mai devreme luna documentului.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.TransactionType WHERE Id = @TransactionTypeId AND DocumentType = 'FixedAssets.AssetValueChange'
                   AND (CompanyId IS NULL OR CompanyId = @CompanyId))
        THROW 65406, N'Tranzacția aleasă nu creează un document de modificare a valorii.', 1;
    IF @ReasonId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fa.AssetReason WHERE Id = @ReasonId AND Kind IN (1, 5, 6))
        THROW 65406, N'Motivul ales nu este un motiv de modificare a valorii, de depreciere sau de durată.', 1;
    IF @ConstructionId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fa.ConstructionInProgress WHERE Id = @ConstructionId AND CompanyId = @CompanyId
                                                   AND Status IN (1, 2))
        THROW 65406, N'Investiția aleasă nu este o investiție în curs activă a firmei.', 1;
    IF EXISTS (SELECT 1 FROM @Lines GROUP BY AssetId, BookCode HAVING COUNT(*) > 1)
        THROW 65406, N'O fișă apare de două ori pe același regim.', 1;
    IF @ChangeKind <> 'REVALUATION' AND EXISTS (SELECT 1 FROM @Lines WHERE ReplacementCost IS NOT NULL)
        THROW 65406, N'Costul de înlocuire se trece numai la reevaluare.', 1;
    IF EXISTS (SELECT 1 FROM @Lines WHERE SourceLineId IS NOT NULL GROUP BY SourceDocumentType, SourceLineId HAVING COUNT(*) > 1)
        THROW 65406, N'O linie sursă apare de două ori în document.', 1;
    IF EXISTS (SELECT 1 FROM @Lines AS l WHERE NOT EXISTS (SELECT 1 FROM fa.Asset AS a WHERE a.Id = l.AssetId AND a.CompanyId = @CompanyId
                                                           AND a.InventoryNumber IS NOT NULL))
        THROW 65015, N'O fișă aleasă nu există în firma curentă.', 1;

    -- Campurile felurilor M4.6 apar numai pe felul lor: grupa si clasa noua la reclasificare, metoda, valoarea reziduala si unitatile la estimare.
    IF @ChangeKind <> 'RECLASS' AND EXISTS (SELECT 1 FROM @Lines WHERE NewAssetGroupId IS NOT NULL OR NewClassificationId IS NOT NULL)
        THROW 65406, N'Grupa și clasa nouă se schimbă numai prin reclasificare.', 1;
    IF @ChangeKind <> 'RECLASS' AND EXISTS (SELECT 1 FROM @Lines WHERE ReclassCause IS NOT NULL)
        THROW 65406, N'Cauza se alege numai la reclasificare.', 1;
    IF @ChangeKind <> 'ESTIMATE' AND EXISTS (SELECT 1 FROM @Lines WHERE NewDepreciationProfileId IS NOT NULL OR NewSalvageValue IS NOT NULL OR NewUnitsTotal IS NOT NULL)
        THROW 65406, N'Metoda, valoarea reziduală și unitățile se schimbă numai prin schimbarea estimărilor.', 1;

    IF @ChangeKind = 'IMPROVEMENT'
    BEGIN
        IF EXISTS (SELECT 1 FROM @Lines AS l JOIN fa.Asset AS a ON a.Id = l.AssetId WHERE a.Status NOT IN (2, 3, 4))
            THROW 65401, N'Se modernizează numai fișele în funcțiune, în conservare sau amortizate complet.', 1;
        IF EXISTS (SELECT 1 FROM @Lines WHERE Amount IS NULL OR Amount <= 0)
            THROW 65410, N'Valoarea modernizării trebuie să fie pozitivă.', 1;
        IF EXISTS (SELECT 1 FROM @Lines WHERE BookCode IS NOT NULL)
            THROW 65406, N'Modernizarea se aplică pe toate regimurile fișei.', 1;
        IF EXISTS (SELECT 1 FROM @Lines AS l JOIN fa.Asset AS a ON a.Id = l.AssetId JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
                   WHERE l.AsComponent = 1 AND (g.ComponentPolicy <> 1 OR a.ParentAssetId IS NOT NULL))
            THROW 65406, N'Componenta nouă se creează numai pe o fișă principală dintr-o grupă cu componente amortizate separat.', 1;
        IF EXISTS (SELECT 1 FROM @Lines WHERE AsComponent = 1 AND RemainingLifeMonths IS NULL)
            THROW 65412, N'Componenta nouă are nevoie de durata ei de amortizare.', 1;
        IF EXISTS (SELECT 1 FROM @Lines WHERE RecoverableValue IS NOT NULL)
            THROW 65406, N'Modernizarea nu are valoare recuperabilă.', 1;
    END;

    -- Deprecierea si reluarea (M4.3): pe fiecare linie valoarea recuperabila din raport sau suma direct (suma finala se calculeaza la validare);
    -- fara regim ales, durata sau componenta. Reluarea pleaca dintr-o depreciere validata a firmei, din linia aceleiasi fise.
    IF @ChangeKind IN ('IMPAIRMENT', 'IMPAIRMENT_REVERSAL')
    BEGIN
        IF EXISTS (SELECT 1 FROM @Lines AS l JOIN fa.Asset AS a ON a.Id = l.AssetId
                   WHERE a.Status NOT IN (2, 3) AND NOT (@ChangeKind = 'IMPAIRMENT_REVERSAL' AND a.Status = 4))
            THROW 65401, N'Se depreciază numai fișele în funcțiune sau în conservare.', 1;
        IF EXISTS (SELECT 1 FROM @Lines WHERE (Amount IS NULL AND RecoverableValue IS NULL) OR (Amount IS NOT NULL AND RecoverableValue IS NOT NULL)
                   OR Amount <= 0)
            THROW 65410, N'Introduceți pe fiecare fișă fie valoarea recuperabilă, fie suma pozitivă.', 1;
        IF EXISTS (SELECT 1 FROM @Lines WHERE BookCode IS NOT NULL OR AsComponent = 1 OR RemainingLifeMonths IS NOT NULL)
            THROW 65406, N'Deprecierea se aplică pe fișă, fără regim, componentă sau durată nouă.', 1;
        IF @ChangeKind = 'IMPAIRMENT' AND EXISTS (SELECT 1 FROM @Lines WHERE SourceDocumentType IS NOT NULL)
            THROW 65406, N'Deprecierea nu are document sursă.', 1;
        IF @ChangeKind = 'IMPAIRMENT_REVERSAL' AND (
               EXISTS (SELECT 1 FROM @Lines WHERE SourceDocumentType IS NULL OR SourceDocumentType <> 'FixedAssets.AssetValueChange' OR SourceLineId IS NULL)
            OR (SELECT COUNT(DISTINCT SourceDocumentId) FROM @Lines) <> 1
            OR EXISTS (SELECT 1 FROM @Lines AS l
                       WHERE NOT EXISTS (SELECT 1 FROM fa.AssetValueChangeLine AS s JOIN fa.AssetValueChange AS d ON d.Id = s.AssetValueChangeId
                                         WHERE s.Id = l.SourceLineId AND d.Id = l.SourceDocumentId AND d.CompanyId = @CompanyId
                                           AND d.ChangeKind = 'IMPAIRMENT' AND d.Status = 3 AND s.AssetId = l.AssetId)))
            THROW 65406, N'Reluarea pleacă dintr-o depreciere validată a firmei, pe fișele ei.', 1;
    END;

    -- Reevaluarea (M4.4): pe fiecare linie valoarea justa din raport (RecoverableValue), optional durata ramasa noua; fara suma, regim sau componenta.
    IF @ChangeKind = 'REVALUATION'
    BEGIN
        IF EXISTS (SELECT 1 FROM @Lines AS l JOIN fa.Asset AS a ON a.Id = l.AssetId WHERE a.Status NOT IN (2, 3, 4))
            THROW 65401, N'Se reevaluează numai fișele în funcțiune, în conservare sau amortizate complet.', 1;
        -- Reevaluarea in masa (MVM-REVM, M4.5) pastreaza in ciorna fisele filtrului fara valoare justa (vin din import); validarea le cere (65406).
        IF EXISTS (SELECT 1 FROM @Lines WHERE RecoverableValue IS NULL)
           AND NOT EXISTS (SELECT 1 FROM core.TransactionType WHERE Id = @TransactionTypeId AND Behavior = 'ValueChange.MassRevaluation')
            THROW 65406, N'Introduceți valoarea justă din raportul evaluatorului pentru fiecare fișă.', 1;
        IF EXISTS (SELECT 1 FROM @Lines WHERE Amount IS NOT NULL OR BookCode IS NOT NULL OR AsComponent = 1 OR SourceDocumentType IS NOT NULL)
            THROW 65406, N'Reevaluarea are pe linie numai valoarea justă și, opțional, durata rămasă nouă.', 1;
        -- Costul de inlocuire brut (raspunsul 6): optional, cel putin valoarea justa; se foloseste numai la fisele cu valoarea neta zero.
        IF EXISTS (SELECT 1 FROM @Lines WHERE ReplacementCost IS NOT NULL AND (RecoverableValue IS NULL OR ReplacementCost <= 0 OR ReplacementCost < RecoverableValue))
            THROW 65406, N'Costul de înlocuire din raport este pozitiv și cel puțin egal cu valoarea justă.', 1;
    END;

    -- Schimbarea estimarilor (M4.6, MVM-DNU): pe un regim al fisei, durata ramasa noua (de la luna efectului) si/sau, pe regimurile contabile (BOOK,
    -- IFRS), metoda (profilul) si valoarea reziduala; unitatile totale pe profilul pe unitati. Pe TAX se schimba numai durata (intervalul clasei,
    -- 65440, la validare). Fara suma, valoare din raport, componenta sau sursa.
    IF @ChangeKind = 'ESTIMATE'
    BEGIN
        IF EXISTS (SELECT 1 FROM @Lines AS l JOIN fa.Asset AS a ON a.Id = l.AssetId WHERE a.Status NOT IN (2, 3, 4))
            THROW 65401, N'Estimările se schimbă numai pe fișele în funcțiune, în conservare sau amortizate complet.', 1;
        IF EXISTS (SELECT 1 FROM @Lines AS l WHERE l.BookCode IS NULL
                   OR NOT EXISTS (SELECT 1 FROM fa.AssetBook AS b WHERE b.AssetId = l.AssetId AND b.BookCode = l.BookCode))
            THROW 65406, N'Alegeți regimul fișei pe care se schimbă estimarea.', 1;
        IF EXISTS (SELECT 1 FROM @Lines WHERE RemainingLifeMonths IS NULL AND NewDepreciationProfileId IS NULL AND NewSalvageValue IS NULL AND NewUnitsTotal IS NULL)
            THROW 65406, N'Pe fiecare linie schimbați cel puțin durata, metoda, valoarea reziduală sau unitățile.', 1;
        IF EXISTS (SELECT 1 FROM @Lines WHERE BookCode = 'TAX' AND (NewDepreciationProfileId IS NOT NULL OR NewSalvageValue IS NOT NULL OR NewUnitsTotal IS NOT NULL))
            THROW 65406, N'Pe regimul fiscal se schimbă numai durata, în intervalul clasei; metoda fiscală rămâne cea de la intrare.', 1;
        IF EXISTS (SELECT 1 FROM @Lines AS l
                   WHERE l.NewDepreciationProfileId IS NOT NULL
                     AND NOT EXISTS (SELECT 1 FROM fa.DepreciationProfile AS p
                                     WHERE p.Id = l.NewDepreciationProfileId AND p.IsActive = 1
                                       AND p.AllowedBooks & CASE l.BookCode WHEN 'BOOK' THEN 1 WHEN 'TAX' THEN 2 ELSE 4 END <> 0))
            THROW 65406, N'Profilul de amortizare ales nu există, este inactiv sau nu se folosește pe regimul liniei.', 1;
        IF EXISTS (SELECT 1 FROM @Lines WHERE Amount IS NOT NULL OR RecoverableValue IS NOT NULL OR AsComponent = 1 OR SourceDocumentType IS NOT NULL)
            THROW 65406, N'Schimbarea estimărilor nu are sumă, valoare din raport, componentă sau document sursă.', 1;
    END;

    -- Reclasificarea (M4.6, MVM-RCL): grupa noua (alta decat cea curenta, 65450; aceeasi natura, nu investitii sau obiecte de inventar) si, optional,
    -- clasa noua din catalog; regimul si sumele raman. Cauza (raspunsul 9 al expertului contabil): 1 reclasificare, durata ramane; 2 corectarea
    -- incadrarii, cu durata fiscala ramasa noua optionala (durata totala in intervalul clasei corecte, 65440 la validare).
    IF @ChangeKind = 'RECLASS'
    BEGIN
        IF EXISTS (SELECT 1 FROM @Lines WHERE ReclassCause IS NULL)
            THROW 65406, N'Alegeți cauza reclasificării pentru fiecare fișă (reclasificare sau corectarea încadrării).', 1;
        IF EXISTS (SELECT 1 FROM @Lines WHERE RemainingLifeMonths IS NOT NULL AND ReclassCause <> 2)
            THROW 65406, N'Durata fiscală nouă se dă numai la corectarea încadrării; la reclasificare durata rămâne.', 1;
        IF EXISTS (SELECT 1 FROM @Lines AS l JOIN fa.Asset AS a ON a.Id = l.AssetId WHERE a.Status NOT IN (2, 3, 4))
            THROW 65401, N'Se reclasifică numai fișele în funcțiune, în conservare sau amortizate complet.', 1;
        IF EXISTS (SELECT 1 FROM @Lines WHERE NewAssetGroupId IS NULL)
            THROW 65406, N'Alegeți grupa nouă pentru fiecare fișă.', 1;
        IF EXISTS (SELECT 1 FROM @Lines AS l JOIN fa.Asset AS a ON a.Id = l.AssetId WHERE a.AssetGroupId = l.NewAssetGroupId)
            THROW 65450, N'Grupa nouă este aceeași cu grupa curentă a fișei.', 1;
        IF EXISTS (SELECT 1 FROM @Lines AS l
                   JOIN fa.Asset AS a ON a.Id = l.AssetId
                   JOIN fa.AssetGroup AS o ON o.Id = a.AssetGroupId
                   LEFT JOIN fa.AssetGroup AS n ON n.Id = l.NewAssetGroupId AND n.CompanyId = @CompanyId AND n.IsActive = 1
                   WHERE n.Id IS NULL OR n.Nature <> o.Nature OR n.Nature IN (4, 5))
            THROW 65406, N'Grupa nouă trebuie să fie o grupă activă a firmei, de aceeași natură (corporală, necorporală, teren).', 1;
        IF EXISTS (SELECT 1 FROM @Lines AS l
                   WHERE l.NewClassificationId IS NOT NULL
                     AND NOT EXISTS (SELECT 1 FROM fa.AssetClassification AS c WHERE c.Id = l.NewClassificationId AND c.IsSelectable = 1 AND c.ValidTo IS NULL))
            THROW 65406, N'Clasa nouă trebuie să fie o clasă în vigoare a catalogului, cu durate.', 1;
        IF EXISTS (SELECT 1 FROM @Lines WHERE BookCode IS NOT NULL OR Amount IS NOT NULL OR RecoverableValue IS NOT NULL
                   OR AsComponent = 1 OR SourceDocumentType IS NOT NULL)
            THROW 65406, N'Reclasificarea are pe linie numai grupa, cauza și, opțional, clasa nouă și durata fiscală.', 1;
    END;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fa.AssetValueChange (CompanyId, TransactionTypeId, ChangeKind, DocumentDate, EffectiveMonth, ReasonId, ConstructionId, Status, Notes,
            CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @ChangeKind, @DocumentDate, @EffectiveMonth, @ReasonId, @ConstructionId, 1, @Notes, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @Current binary(8);
        SELECT @Status = Status, @Current = RowVersion FROM fa.AssetValueChange WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 65015, N'Documentul nu există în firma curentă.', 1;
        IF @Status <> 1
            THROW 65405, N'Documentul nu mai este ciornă; nu se mai modifică.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 65016, N'Documentul a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;

        UPDATE fa.AssetValueChange
        SET DocumentDate = @DocumentDate, EffectiveMonth = @EffectiveMonth, ReasonId = @ReasonId, ConstructionId = @ConstructionId, Notes = @Notes,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

        DELETE FROM fa.AssetValueChangeLine WHERE AssetValueChangeId = @Id;
    END

    INSERT INTO fa.AssetValueChangeLine (AssetValueChangeId, LineNumber, AssetId, BookCode, Amount, RemainingLifeMonths, AsComponent, ComponentName,
        SourceDocumentType, SourceDocumentId, SourceLineId, NewAssetGroupId, NewDepreciationProfileId, NewSalvageValue, NewUnitsTotal, Notes, RecoverableValue,
        NewClassificationId, ReclassCause, ReplacementCost)
    SELECT @Id, LineNumber, AssetId, BookCode, Amount, RemainingLifeMonths, AsComponent, ComponentName, SourceDocumentType, SourceDocumentId, SourceLineId,
           NewAssetGroupId, NewDepreciationProfileId, NewSalvageValue, NewUnitsTotal, Notes, RecoverableValue, NewClassificationId, ReclassCause, ReplacementCost
    FROM @Lines;

    SELECT Id, RowVersion FROM fa.AssetValueChange WHERE Id = @Id;
END;
