-- Catalogul permisiunilor Vanzarilor (02.03, V1 8): coduri tehnice fixe „Sales.*”, comparate exact (SQL-21). MERGE pe Code (MIG-06);
-- seed-ul sales ruleaza dupa cel al Nucleului (ordinea modulelor). Permisiunile partilor V2–V7 se adauga cu partile lor.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.Permission AS target
USING (VALUES
    (N'Sales.CustomerTerms.View',    N'Condițiile comerciale ale clienților în firmă și punctele de livrare'),
    (N'Sales.CustomerTerms.Manage',  N'Modificarea condițiilor comerciale ale clienților, inclusiv limita de credit'),
    (N'Sales.Customer.Block',        N'Blocarea și deblocarea clientului pentru comenzi și livrări noi'),
    (N'Sales.Credit.Release',        N'Deblocările unice ale limitei de credit și ale restanțelor'),
    (N'Sales.Credit.ViewExposure',   N'Soldul și expunerea clientului (agenții doar pe portofoliul lor)'),
    (N'Sales.CustomerItem.Manage',   N'Catalogul clientului și listarea articolelor'),
    (N'Sales.Agent.Manage',          N'Agenții, echipele, zonele și portofoliile'),
    (N'Sales.Document.ChangeAgent',  N'Schimbarea agentului propus pe un document de vânzare'),
    (N'Sales.Return.WithoutSource',  N'Retur de la client fără aviz sursă'),
    (N'Sales.Nomenclature.Manage',   N'Grupele comerciale, canalele, modurile de livrare și motivele'),
    (N'Sales.Settings.Manage',       N'Setările de vânzări ale firmei')
) AS source (Code, Description)
ON target.Code = source.Code
WHEN MATCHED AND target.Description <> source.Description THEN
    UPDATE SET Description = source.Description, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, ModuleCode, Description, CreatedBy) VALUES (source.Code, N'Sales', source.Description, 1);
