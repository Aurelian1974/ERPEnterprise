CREATE OR ALTER VIEW fin.v_PartnerGroupCompany
AS
-- Firma din grup pe care o reprezinta un partener (C5 3.7), pentru eliminarile si diferentele intra-grup: legatura partenerului efectiv (N5.6, SP-24),
-- iar daca el nu o are, cea a inregistrarilor unite in el: unirea nu muta legatura, deci altfel eliminarile ar disparea pentru tot grupul de
-- inregistrari. Toti partenerii au rand (NUCLEU 7, lista inchisa D1).
SELECT p.Id AS PartnerId, COALESCE(k.IntraGroupCompanyId, g.GroupCompanyId) AS GroupCompanyId
FROM core.Partner AS p
LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = p.Id
JOIN core.Partner AS k ON k.Id = COALESCE(e.EffectivePartnerId, p.Id)
LEFT JOIN (SELECT x.EffectivePartnerId, MAX(m.IntraGroupCompanyId) AS GroupCompanyId
           FROM core.v_PartnerEffective AS x JOIN core.Partner AS m ON m.Id = x.PartnerId
           GROUP BY x.EffectivePartnerId) AS g ON g.EffectivePartnerId = k.Id;
