-- R98 (hotarat 17.12.2026): limita de credit ramane numai in conditiile clientului (sales.CustomerTerms). Dispar salvarea limitei de pe fisa partenerului
-- si dreptul ei; randurile din core.PartnerCredit raman, numai de citit, ca utilizatorul sa le treaca in Vanzari (core.usp_PartnerCredit_ListFormer).
SET XACT_ABORT ON;
GO

DROP PROCEDURE IF EXISTS core.usp_PartnerCredit_Save;
GO

DELETE rp FROM core.RolePermission AS rp JOIN core.Permission AS p ON p.Id = rp.PermissionId WHERE p.Code = N'Core.Partner.ManageCredit';
DELETE o FROM core.UserPermissionOverride AS o JOIN core.Permission AS p ON p.Id = o.PermissionId WHERE p.Code = N'Core.Partner.ManageCredit';
DELETE FROM core.Permission WHERE Code = N'Core.Partner.ManageCredit';
GO

-- Lista limitelor vechi se cere pe firma (SQL-16).
CREATE INDEX IX_PartnerCredit_CompanyId ON core.PartnerCredit (CompanyId, PartnerId);
GO
