-- Donatia si aportul (02.15 M5 3.5; pasul M5.5): pe iesire contractul (de sponsorizare, de donatie sau actul aportului), marcajul de sponsorizare
-- (limita din impozitul pe profit, C4) si contul titlurilor primite la aport (261, 262, 263 sau 265 ori un analitic al lor, cheia ContributedInvestment).
-- Valoarea de aport (raportul de evaluare) e venitul liniei (IncomeAmount). Coloane noi, nule sau cu valoare implicita: compatibile cu datele existente.
ALTER TABLE fa.AssetDisposal ADD
    ContractRef            nvarchar(100)  NULL,
    IsSponsorship          bit            NOT NULL CONSTRAINT DF_AssetDisposal_IsSponsorship DEFAULT (0),
    InvestmentAccountCode  varchar(20)    NULL;
GO

ALTER TABLE fa.AssetDisposal ADD
    CONSTRAINT CK_AssetDisposal_Sponsorship CHECK (IsSponsorship = 0 OR DisposalKind = 'DONATION'),
    CONSTRAINT CK_AssetDisposal_Investment CHECK (InvestmentAccountCode IS NULL
        OR (DisposalKind = 'CONTRIBUTION' AND (InvestmentAccountCode LIKE '26[1235]' OR InvestmentAccountCode LIKE '26[1235].%')));
GO
