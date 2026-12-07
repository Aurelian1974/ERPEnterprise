-- Vanzari V7 (02.03, V7 3.3): importul tintelor din Excel. Randurile fisierului au dimensiunea si codul (agent, zona, echipa = agentul conducator,
-- grupa de articole, canal, client); sales.usp_SalesTarget_ResolveCodes le transforma in identificatori inainte de salvare.
CREATE TYPE sales.TargetCodeList AS TABLE (
    RowNo     int           NOT NULL PRIMARY KEY,
    Dimension tinyint       NOT NULL,
    Code      nvarchar(50)  NOT NULL
);
GO
