-- Readiness audit: part of the load-test kit (see README.md).
-- Read-only. Lists the memory notifications SQL Server received from Windows, oldest first.
-- RESOURCE_MEMPHYSICAL_LOW means the engine was told memory was low; it answers by shrinking
-- its caches, the query-plan cache included, and every query is then compiled again.
-- Columns: time, notification, process indicator, system indicator, available physical MB.
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

SELECT CONVERT(varchar(23), DATEADD(ms, -1 * CONVERT(int, si.ms_ticks - rb.timestamp), SYSDATETIME()), 126) AS at,
       rb.x.value('(//Notification)[1]', 'varchar(60)') AS notification,
       rb.x.value('(//IndicatorsProcess)[1]', 'int') AS ind_process,
       rb.x.value('(//IndicatorsSystem)[1]', 'int') AS ind_system,
       rb.x.value('(//AvailablePhysicalMemory)[1]', 'bigint') / 1024 AS avail_phys_mb
FROM (SELECT timestamp, CONVERT(xml, record) AS x
      FROM sys.dm_os_ring_buffers
      WHERE ring_buffer_type = 'RING_BUFFER_RESOURCE_MONITOR') rb
CROSS JOIN sys.dm_os_sys_info si
ORDER BY rb.timestamp;
