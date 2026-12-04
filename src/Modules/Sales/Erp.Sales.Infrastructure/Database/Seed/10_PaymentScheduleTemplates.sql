-- Sabloanele de scadente livrate (02.03, V5 3.8): scadenta in transe, ca procent din suma de plata, la zile dupa data facturii. Sabloane de sistem
-- (CompanyId gol), adaugate doar daca lipsesc (MIG-06); firma isi poate adauga altele.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Templates TABLE (Code nvarchar(20) NOT NULL, Name nvarchar(100) NOT NULL);
INSERT INTO @Templates VALUES
    (N'30-60',    N'50 % la 30 de zile, 50 % la 60 de zile'),
    (N'0-30',     N'30 % la emitere, 70 % la 30 de zile'),
    (N'30-60-90', N'O treime la 30, 60 și 90 de zile');

INSERT INTO sales.PaymentScheduleTemplate (CompanyId, Code, Name, CreatedBy)
SELECT NULL, t.Code, t.Name, 1
FROM @Templates AS t
WHERE NOT EXISTS (SELECT 1 FROM sales.PaymentScheduleTemplate AS x WHERE x.CompanyId IS NULL AND x.CodeKey = UPPER(t.Code));

DECLARE @Lines TABLE (Code nvarchar(20) NOT NULL, Seq tinyint NOT NULL, Pct decimal(9,4) NOT NULL, DaysAfter smallint NOT NULL);
INSERT INTO @Lines VALUES
    (N'30-60', 1, 50, 30), (N'30-60', 2, 50, 60),
    (N'0-30', 1, 30, 0), (N'0-30', 2, 70, 30),
    (N'30-60-90', 1, 33.3333, 30), (N'30-60-90', 2, 33.3333, 60), (N'30-60-90', 3, 33.3334, 90);

INSERT INTO sales.PaymentScheduleTemplateLine (TemplateId, Seq, Pct, DaysAfter)
SELECT t.Id, l.Seq, l.Pct, l.DaysAfter
FROM @Lines AS l
JOIN sales.PaymentScheduleTemplate AS t ON t.CompanyId IS NULL AND t.CodeKey = UPPER(l.Code)
WHERE NOT EXISTS (SELECT 1 FROM sales.PaymentScheduleTemplateLine AS x WHERE x.TemplateId = t.Id);
