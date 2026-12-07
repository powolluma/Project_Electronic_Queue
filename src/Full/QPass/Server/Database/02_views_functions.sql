/* =====================================================================
   02_views_functions.sql — функции и представления для чтения
   ===================================================================== */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
USE ElectronicQueue;
GO

/* Значение из PolicySettings (целое) с запасным значением */
CREATE OR ALTER FUNCTION dbo.fn_PolicyInt (@Name nvarchar(50), @Default int)
RETURNS int
AS
BEGIN
    DECLARE @v int;
    SELECT @v = TRY_CONVERT(int, SettingValue) FROM dbo.PolicySettings WHERE SettingName = @Name;
    RETURN ISNULL(@v, @Default);
END
GO

/* Уровень репутации (п. 4.3) */
CREATE OR ALTER FUNCTION dbo.fn_ReputationLevel (@Rep int)
RETURNS nvarchar(10)
WITH SCHEMABINDING
AS
BEGIN
    RETURN CASE WHEN @Rep >= 80 THEN N'High'
                WHEN @Rep >= 50 THEN N'Standard'
                WHEN @Rep >= 20 THEN N'Low'
                ELSE N'Critical' END;
END
GO

/* На сколько дней вперёд доступна запись (0 = предварительная запись закрыта) */
CREATE OR ALTER FUNCTION dbo.fn_BookingHorizonDays (@Rep int)
RETURNS int
WITH SCHEMABINDING
AS
BEGIN
    RETURN CASE WHEN @Rep >= 80 THEN 14
                WHEN @Rep >= 50 THEN 7
                WHEN @Rep >= 20 THEN 3
                ELSE 0 END;
END
GO

/* Репутация, уровень, горизонт записи и действующее ограничение — для личного кабинета и бота */
CREATE OR ALTER VIEW dbo.vw_UserReputation
AS
SELECT  u.Id AS UserId,
        u.FullName,
        u.Reputation,
        dbo.fn_ReputationLevel(u.Reputation)    AS Level,
        dbo.fn_BookingHorizonDays(u.Reputation) AS BookingHorizonDays,
        r.RestrictedUntil,
        r.Reason AS RestrictionReason
FROM dbo.Users u
OUTER APPLY (SELECT TOP (1) x.EndAt AS RestrictedUntil, x.Reason
             FROM dbo.UserRestrictions x
             WHERE x.UserId = u.Id AND x.RevokedAt IS NULL
               AND x.StartAt <= SYSDATETIME() AND x.EndAt > SYSDATETIME()
             ORDER BY x.EndAt DESC) r;
GO

/* Свободные места по слотам (занимают места активные и завершённые талоны) */
CREATE OR ALTER VIEW dbo.vw_SlotAvailability
AS
SELECT  s.Id AS TimeSlotId, s.ServiceId, s.StaffUserId, s.StartAt, s.EndAt,
        s.Capacity, s.Location, s.Title, s.IsCancelled,
        b.Booked,
        s.Capacity - b.Booked AS FreePlaces
FROM dbo.TimeSlots s
OUTER APPLY (SELECT COUNT(*) AS Booked
             FROM dbo.Tickets t
             WHERE t.TimeSlotId = s.Id
               AND t.Status IN (N'Waiting', N'Soon', N'Called', N'InProgress', N'CancelRequested', N'Completed')) b;
GO

/* Живая очередь: позиция в очереди среди ожидающих и вызванных (по услуге, за день) */
CREATE OR ALTER VIEW dbo.vw_LiveQueue
AS
SELECT  t.Id AS TicketId, t.ServiceId, t.DepartmentId, t.UserId, t.Number, t.Status, t.QueueDate, t.CreatedAt,
        ROW_NUMBER() OVER (PARTITION BY t.ServiceId, t.QueueDate ORDER BY t.CreatedAt, t.Id) AS Position
FROM dbo.Tickets t
WHERE t.Kind = N'Live' AND t.Status IN (N'Waiting', N'Called');
GO

/* Статистика по услугам для администратора (п. 3.1) */
CREATE OR ALTER VIEW dbo.vw_ServiceStats
AS
SELECT  s.Id AS ServiceId, d.Name AS Department, s.Name AS Service,
        COUNT(t.Id) AS TotalTickets,
        SUM(CASE WHEN t.Status = N'Completed'       THEN 1 ELSE 0 END) AS Completed,
        SUM(CASE WHEN t.Status = N'CancelledByUser' THEN 1 ELSE 0 END) AS CancelledByUser,
        SUM(CASE WHEN t.Status = N'CancelledByDept' THEN 1 ELSE 0 END) AS CancelledByDept,
        SUM(CASE WHEN t.Status = N'NoShow'          THEN 1 ELSE 0 END) AS NoShow
FROM dbo.Services s
JOIN dbo.Departments d ON d.Id = s.DepartmentId
LEFT JOIN dbo.Tickets t ON t.ServiceId = s.Id
GROUP BY s.Id, d.Name, s.Name;
GO
