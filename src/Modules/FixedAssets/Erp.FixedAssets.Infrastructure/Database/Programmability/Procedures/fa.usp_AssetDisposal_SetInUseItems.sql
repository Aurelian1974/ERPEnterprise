CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_SetInUseItems
    @CompanyId  int,
    @Id         bigint,
    @Items      nvarchar(max)
AS
BEGIN
    -- Articolul obiect de inventar al fiecarei fise din trecerea in OB (02.15 M5 3.7, M6 3.1; pasul M6.4), ca JSON [{"a": fisa, "i": articolul}], in
    -- tranzactia salvarii ciornei: inlocuieste alegerile. Numai pe ciorna IMF-OB (65405), pe fisele principale ale documentului (65406), cu articole
    -- de tip obiect de inventar (65753).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Kind varchar(12), @Status tinyint;
    SELECT @Kind = DisposalKind, @Status = Status FROM fa.AssetDisposal WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Ieșirea nu există în firma curentă.', 1;
    IF @Status <> 1 OR @Kind <> 'TO_OB'
        THROW 65405, N'Articolele obiectelor de inventar se aleg numai pe ciorna trecerii în obiecte de inventar.', 1;

    DECLARE @I TABLE (AssetId bigint NOT NULL PRIMARY KEY, ItemId int NOT NULL);
    INSERT INTO @I (AssetId, ItemId)
    SELECT j.a, MIN(j.i) FROM OPENJSON(@Items) WITH (a bigint '$.a', i int '$.i') AS j WHERE j.a IS NOT NULL AND j.i IS NOT NULL GROUP BY j.a;

    IF EXISTS (SELECT 1 FROM @I AS x WHERE NOT EXISTS (SELECT 1 FROM fa.AssetDisposalLine AS l
                                                     WHERE l.AssetDisposalId = @Id AND l.AssetId = x.AssetId AND l.ParentLineId IS NULL))
        THROW 65406, N'Articolul se alege numai pentru fișele principale ale ieșirii.', 1;
    IF EXISTS (SELECT 1 FROM @I AS x WHERE NOT EXISTS (SELECT 1 FROM core.Item AS i WHERE i.Id = x.ItemId AND i.ItemType = 9 AND i.IsActive = 1))
        THROW 65753, N'Articolul ales nu este un obiect de inventar activ.', 1;

    DELETE FROM fa.AssetDisposalInUseItem WHERE AssetDisposalId = @Id;
    INSERT INTO fa.AssetDisposalInUseItem (AssetDisposalId, AssetId, ItemId)
    SELECT @Id, AssetId, ItemId FROM @I;
END;
