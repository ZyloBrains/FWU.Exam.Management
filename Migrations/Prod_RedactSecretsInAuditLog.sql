-- The audit log used to copy every changed column, so older rows hold password
-- hashes, security stamps, gateway keys and SMTP passwords, plus the text of SMS and
-- email messages. The application no longer writes these. This script masks what is
-- already stored: the audit rows stay, with "***" in place of each secret value, and
-- rows copied from the SMS, email and sign-in token tables lose their copied values.
--
-- Run it in a quiet window (it rewrites rows, 5000 at a time). Idempotent: safe to
-- re-run. Take a backup first if the original values could ever be needed, and rotate
-- any gateway key or SMTP password that has been readable here.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;

-- 1. Message and token tables: nothing in these rows is safe to keep.
UPDATE [dbo].[AuditLogs]
SET [ChangesJson] = NULL
WHERE [EntityName] IN (N'SmsLog', N'GumpNowEmailLog', N'IdentityUserToken<string>', N'IdentityUserToken')
  AND [ChangesJson] IS NOT NULL;

DECLARE @MessageRowsCleared int = @@ROWCOUNT;

-- 2. Every other row: mask the secret fields, leave the rest exactly as it was.
DECLARE @LastId int = 0, @BatchMaxId int, @RowsMasked int = 0;

WHILE 1 = 1
BEGIN
    SELECT @BatchMaxId = MAX(b.[Id])
    FROM (SELECT TOP (5000) [Id] FROM [dbo].[AuditLogs] WHERE [Id] > @LastId ORDER BY [Id]) b;

    IF @BatchMaxId IS NULL BREAK;

    UPDATE a
    SET [ChangesJson] = masked.[Json]
    FROM [dbo].[AuditLogs] a
    CROSS APPLY (
        SELECT N'[' + STRING_AGG(CAST(e.[Masked] AS nvarchar(max)), N',') WITHIN GROUP (ORDER BY e.[Position]) + N']' AS [Json]
        FROM (
            SELECT CAST(j.[key] AS int) AS [Position],
                   CASE WHEN s.[IsSecret] = 1
                        THEN CASE WHEN n.[HasNew] = 1
                                  THEN JSON_MODIFY(CASE WHEN o.[HasOld] = 1 THEN JSON_MODIFY(j.[value], '$.old', N'***') ELSE j.[value] END, '$.new', N'***')
                                  ELSE CASE WHEN o.[HasOld] = 1 THEN JSON_MODIFY(j.[value], '$.old', N'***') ELSE j.[value] END
                             END
                        ELSE j.[value]
                   END AS [Masked]
            FROM OPENJSON(a.[ChangesJson]) j
            CROSS APPLY (SELECT JSON_VALUE(j.[value], '$.field') AS [Field]) f
            CROSS APPLY (SELECT CASE WHEN f.[Field] IN (N'PasswordHash', N'SecurityStamp', N'ConcurrencyStamp', N'ApiKey', N'SecretKey', N'AuthorizationKey', N'ProviderKey')
                                       OR f.[Field] LIKE N'%Password%' OR f.[Field] LIKE N'%Secret%'
                                     THEN 1 ELSE 0 END AS [IsSecret]) s
            -- OPENJSON type 0 is a JSON null; anything else is a value to mask.
            CROSS APPLY (SELECT CASE WHEN EXISTS (SELECT 1 FROM OPENJSON(j.[value]) p WHERE p.[key] = N'old' AND p.[type] <> 0) THEN 1 ELSE 0 END AS [HasOld]) o
            CROSS APPLY (SELECT CASE WHEN EXISTS (SELECT 1 FROM OPENJSON(j.[value]) p WHERE p.[key] = N'new' AND p.[type] <> 0) THEN 1 ELSE 0 END AS [HasNew]) n
        ) e
    ) masked
    WHERE a.[Id] > @LastId AND a.[Id] <= @BatchMaxId
      AND a.[ChangesJson] IS NOT NULL
      AND ISJSON(a.[ChangesJson]) = 1
      AND LEFT(LTRIM(a.[ChangesJson]), 1) = N'['
      AND (a.[ChangesJson] LIKE N'%Password%' OR a.[ChangesJson] LIKE N'%Secret%'
           OR a.[ChangesJson] LIKE N'%"SecurityStamp"%' OR a.[ChangesJson] LIKE N'%"ConcurrencyStamp"%'
           OR a.[ChangesJson] LIKE N'%"ApiKey"%' OR a.[ChangesJson] LIKE N'%"AuthorizationKey"%'
           OR a.[ChangesJson] LIKE N'%"ProviderKey"%')
      AND masked.[Json] IS NOT NULL
      AND masked.[Json] <> a.[ChangesJson];

    SET @RowsMasked += @@ROWCOUNT;
    SET @LastId = @BatchMaxId;
END;

SELECT @MessageRowsCleared AS MessageRowsCleared, @RowsMasked AS RowsMasked;
