-- R248: toate sesiunile unui cont (SQL-16a), si cele revocate; IX_UserSession_UserAccountId_Active le are numai pe cele active.
CREATE INDEX IX_UserSession_UserAccountId ON ids.UserSession (UserAccountId);
