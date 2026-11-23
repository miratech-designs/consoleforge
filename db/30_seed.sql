/*
  Idempotent sample data. Emails are the natural key, so re-running this script
  updates the three demo customers instead of duplicating them.
*/

MERGE dbo.Customers AS target
USING (VALUES
    ('11111111-1111-1111-1111-111111111111', N'Ada Lovelace',  N'ada@example.com',  N'Analytical Engines', N'active'),
    ('22222222-2222-2222-2222-222222222222', N'Grace Hopper',  N'grace@example.com', N'US Navy',            N'active'),
    ('33333333-3333-3333-3333-333333333333', N'Alan Turing',   N'alan@example.com',  NULL,                  N'prospect')
) AS source (Id, Name, Email, Company, Status)
ON target.Email = source.Email
WHEN MATCHED THEN
    UPDATE SET Name       = source.Name,
               Company    = source.Company,
               Status     = source.Status,
               UpdatedUtc = SYSUTCDATETIME()
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Id, Name, Email, Company, Status)
    VALUES (source.Id, source.Name, source.Email, source.Company, source.Status);
GO
