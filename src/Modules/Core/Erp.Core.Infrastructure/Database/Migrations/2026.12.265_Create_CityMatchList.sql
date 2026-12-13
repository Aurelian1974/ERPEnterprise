-- N1.10 (D5): localitatile de legat de SIRUTA dintr-un import (judetul si textul scris), trimise o singura data
-- la core.usp_City_MatchMany.
CREATE TYPE core.CityMatchList AS TABLE (
    CountyCode nvarchar(3)   NOT NULL,
    City       nvarchar(100) NOT NULL,
    PRIMARY KEY (CountyCode, City)
);
GO
