-- Migrare ids (R95; 02.01, 11.2): intervalul de 30 de secunde al ultimului cod din aplicatia de autentificare acceptat pentru cont (timpul Unix / 30).
-- Un cod din acelasi interval sau din unul mai vechi nu se mai accepta (RFC 6238, 5.2). NULL = niciun cod folosit cu cheia curenta.
ALTER TABLE ids.UserAccount ADD LastAuthenticatorStep bigint NULL;
