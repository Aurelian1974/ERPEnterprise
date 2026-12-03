-- 2FA obligatoriu pentru toti utilizatorii (decizie 03.12.2026; revizia GEN-02): conturile existente il primesc la urmatoarea autentificare
-- (pagina /account/2fa). Raman fara: contul tehnic (fara autentificare interactiva), conturile de sistem si administratorii, al caror
-- 2FA e decis la crearea contului (administratorul instalarii il are deja; cel al bazei de dezvoltare ramane fara, prin Erp.DevDatabase).
UPDATE ua
SET TwoFactorRequired = 1
FROM ids.UserAccount AS ua
JOIN core.[User] AS u ON u.SubjectId = ua.SubjectId
WHERE ua.TwoFactorRequired = 0
  AND u.IsSystem = 0
  AND ISNULL(u.ExternalAccessType, '') <> 'TECHNICAL'
  AND NOT EXISTS (
      SELECT 1 FROM core.UserRoleAssignment AS a JOIN core.Role AS r ON r.Id = a.RoleId
      WHERE a.UserId = u.Id AND r.Code = N'ADMIN');
