-- Rol exclusiv (02.01, 3.4; Fin 1.27): un utilizator cu un rol exclusiv (de exemplu „Deblocare an”) nu are niciun alt rol. Marcajul il pun seed-urile modulelor pe rolurile lor de sistem.
ALTER TABLE core.Role ADD IsExclusive bit NOT NULL CONSTRAINT DF_Role_IsExclusive DEFAULT (0);
