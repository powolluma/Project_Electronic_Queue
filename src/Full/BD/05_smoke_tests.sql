/* =====================================================================
   05_smoke_tests.sql — быстрая проверка ключевых правил ТЗ на тестовых данных из 04_seed.sql
   Запускать на dev-базе. Результат — строки OK / FAIL во вкладке «Messages».
   Скрипт сам создаёт тестовый слот и в конце чистит свои данные
   (записи в AuditLogs остаются — журнал неизменяем).
   ===================================================================== */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
USE ElectronicQueue;
GO
DECLARE @s1 int = (SELECT Id FROM dbo.Users WHERE Login = N'student1');
DECLARE @s2 int = (SELECT Id FROM dbo.Users WHERE Login = N'student2');
DECLARE @admin int = (SELECT Id FROM dbo.Users WHERE Login = N'admin');
DECLARE @canteen int = (SELECT Id FROM dbo.Users WHERE Login = N'canteen1');
DECLARE @conSvc int = (SELECT Id FROM dbo.Services WHERE Code = N'CON');
DECLARE @canSvc int = (SELECT Id FROM dbo.Services WHERE Code = N'CAN');
DECLARE @key uniqueidentifier = NEWID();
DECLARE @slot int, @t1 int, @cnt int, @rep int, @st nvarchar(20);

-- тестовый слот на одно место, через 2 дня
INSERT dbo.TimeSlots (ServiceId, StaffUserId, StartAt, EndAt, Capacity, Location)
VALUES (@conSvc, NULL, DATEADD(DAY, 2, DATEADD(MINUTE, 7, CAST(CAST(SYSDATETIME() AS date) AS datetime2(0)))),
        DATEADD(MINUTE, 30, DATEADD(DAY, 2, DATEADD(MINUTE, 7, CAST(CAST(SYSDATETIME() AS date) AS datetime2(0))))), 1, N'тест');
SET @slot = SCOPE_IDENTITY();

-- 1. Запись + идемпотентность
EXEC dbo.usp_BookSlot @UserId = @s1, @TimeSlotId = @slot, @IdempotencyKey = @key;
EXEC dbo.usp_BookSlot @UserId = @s1, @TimeSlotId = @slot, @IdempotencyKey = @key;   -- повтор
SELECT @cnt = COUNT(*), @t1 = MIN(Id) FROM dbo.Tickets WHERE UserId = @s1 AND TimeSlotId = @slot;
PRINT CASE WHEN @cnt = 1 THEN N'OK   1. повторный запрос не создал дубль' ELSE N'FAIL 1. талонов: ' + CAST(@cnt AS nvarchar(10)) END;

-- 2. Вторая активная запись того же студента
BEGIN TRY
    EXEC dbo.usp_BookSlot @UserId = @s1, @TimeSlotId = @slot;
    PRINT N'FAIL 2. ожидалась ошибка 50007';
END TRY
BEGIN CATCH
    PRINT CASE WHEN ERROR_NUMBER() = 50007 THEN N'OK   2. вторая активная запись запрещена' ELSE N'FAIL 2. ' + ERROR_MESSAGE() END;
END CATCH

-- 3. Вместимость: слот на 1 место уже занят
BEGIN TRY
    EXEC dbo.usp_BookSlot @UserId = @s2, @TimeSlotId = @slot;
    PRINT N'FAIL 3. ожидалась ошибка 50005';
END TRY
BEGIN CATCH
    PRINT CASE WHEN ERROR_NUMBER() = 50005 THEN N'OK   3. последнее место получает один студент' ELSE N'FAIL 3. ' + ERROR_MESSAGE() END;
END CATCH

-- 4. Напоминания: запись на +2 дня -> подтверждение + за 24 ч + за 1 ч (только канал App, Telegram не привязан)
SELECT @cnt = COUNT(*) FROM dbo.Notifications WHERE TicketId = @t1 AND Status = N'Pending';
PRINT CASE WHEN @cnt = 3 THEN N'OK   4. созданы подтверждение и 2 напоминания' ELSE N'FAIL 4. уведомлений: ' + CAST(@cnt AS nvarchar(10)) END;

-- 5. Живой талон: выдача, повтор запрещён, вызов, завершение (репутация не меняется)
EXEC dbo.usp_IssueLiveTicket @UserId = @s1, @ServiceId = @canSvc;
BEGIN TRY
    EXEC dbo.usp_IssueLiveTicket @UserId = @s1, @ServiceId = @canSvc;
    PRINT N'FAIL 5a. ожидалась ошибка 50010';
END TRY
BEGIN CATCH
    PRINT CASE WHEN ERROR_NUMBER() = 50010 THEN N'OK   5a. второй живой талон в локации запрещён' ELSE N'FAIL 5a. ' + ERROR_MESSAGE() END;
END CATCH
DECLARE @live int = (SELECT TOP (1) Id FROM dbo.Tickets WHERE UserId = @s1 AND Kind = N'Live' ORDER BY Id DESC);
EXEC dbo.usp_CallNext @ServiceId = @canSvc, @StaffUserId = @canteen, @TicketId = @live;
EXEC dbo.usp_CompleteTicket @TicketId = @live, @StaffUserId = @canteen;
SELECT @st = Status FROM dbo.Tickets WHERE Id = @live;
SELECT @rep = Reputation FROM dbo.Users WHERE Id = @s1;
PRINT CASE WHEN @st = N'Completed' AND @rep = 100 THEN N'OK   5b. живой талон завершён, репутация не изменилась' ELSE N'FAIL 5b. ' + @st END;

-- 6. Неявка: сдвигаем тестовый слот в прошлое (>10 мин), отмечаем неявку дважды
UPDATE dbo.TimeSlots SET StartAt = DATEADD(MINUTE, -30, SYSDATETIME()), EndAt = DATEADD(MINUTE, -1, SYSDATETIME()) WHERE Id = @slot;
EXEC dbo.usp_MarkNoShow @TicketId = @t1, @StaffUserId = @canteen;
EXEC dbo.usp_MarkNoShow @TicketId = @t1, @StaffUserId = @canteen;                    -- повтор не меняет статистику
SELECT @rep = Reputation FROM dbo.Users WHERE Id = @s1;
SELECT @cnt = COUNT(*) FROM dbo.ReputationChanges WHERE TicketId = @t1;
PRINT CASE WHEN @rep = 80 AND @cnt = 1 THEN N'OK   6. неявка: -20 баллов, один раз' ELSE N'FAIL 6. репутация=' + CAST(@rep AS nvarchar(10)) + N', записей=' + CAST(@cnt AS nvarchar(10)) END;

-- 7. Ручная правка репутации: без причины — ошибка, с причиной — успех + журнал
BEGIN TRY
    EXEC dbo.usp_AdminSetReputation @AdminUserId = @admin, @UserId = @s1, @NewValue = 100, @Reason = N'  ';
    PRINT N'FAIL 7a. ожидалась ошибка 50012';
END TRY
BEGIN CATCH
    PRINT CASE WHEN ERROR_NUMBER() = 50012 THEN N'OK   7a. без причины менять репутацию нельзя' ELSE N'FAIL 7a. ' + ERROR_MESSAGE() END;
END CATCH
EXEC dbo.usp_AdminSetReputation @AdminUserId = @admin, @UserId = @s1, @NewValue = 100, @Reason = N'Тест: ошибочная неявка';
SELECT @rep = Reputation FROM dbo.Users WHERE Id = @s1;
PRINT CASE WHEN @rep = 100 THEN N'OK   7b. репутация исправлена администратором' ELSE N'FAIL 7b. ' + CAST(@rep AS nvarchar(10)) END;

-- 8. Журнал неизменяем
BEGIN TRY
    DELETE dbo.AuditLogs;
    PRINT N'FAIL 8. журнал удалось изменить';
END TRY
BEGIN CATCH
    PRINT CASE WHEN ERROR_NUMBER() = 50100 THEN N'OK   8. журнал действий защищён от изменений' ELSE N'FAIL 8. ' + ERROR_MESSAGE() END;
END CATCH

-- очистка тестовых данных
DELETE FROM dbo.Notifications     WHERE UserId IN (@s1, @s2);
DELETE FROM dbo.ReputationChanges WHERE UserId IN (@s1, @s2);
DELETE FROM dbo.UserRestrictions  WHERE UserId IN (@s1, @s2);
DELETE FROM dbo.Tickets           WHERE UserId IN (@s1, @s2);
DELETE FROM dbo.TimeSlots         WHERE Id = @slot;
UPDATE dbo.Users SET Reputation = 100 WHERE Id IN (@s1, @s2);
GO
