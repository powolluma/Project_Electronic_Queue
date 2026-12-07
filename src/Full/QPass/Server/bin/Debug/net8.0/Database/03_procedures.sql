/* =====================================================================
   03_procedures.sql — операции, где важна атомарность (п. 9.3 ТЗ)

   Коды ошибок (THROW) — сервер переводит их в понятные сообщения клиентам:
     50001 пользователь не найден или заблокирован
     50002 действует ограничение на предварительную запись
     50003 слот недоступен (нет / отменён / уже начался / то же время)
     50004 услуга не подходит для этого режима, отключена или выдача приостановлена
     50005 нет свободных мест
     50006 исчерпан дневной лимит предварительных записей
     50007 уже есть активная предварительная запись
     50008 дата вне горизонта записи для текущей репутации
     50009 услуга недоступна для категории пользователя
     50010 уже есть активный талон в этой локации
     50011 недопустимый статус талона для операции
     50012 не указана причина
     50013 талон принадлежит другому пользователю
     50014 талон/объект не найден
     50015 требуются права администратора
     50016 срок ожидания ещё не истёк
     50017 истёк срок переноса записи
     50018 значение вне допустимого диапазона

   Права доступа (кто может вызывать) проверяет ASP.NET Core ДО вызова процедур.
   Процедуры предназначены для вызова БЕЗ внешней транзакции (каждая сама открывает свою).
   ===================================================================== */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
USE ElectronicQueue;
GO

/* ---------- Служебные ---------- */

/* Следующий номер талона по услуге на дату (вызывать только внутри транзакции) */
CREATE OR ALTER PROCEDURE dbo.usp_NextTicketNumber
    @ServiceId int, @QueueDate date, @Number nvarchar(20) OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @n int;
    UPDATE dbo.TicketCounters WITH (UPDLOCK, HOLDLOCK)
       SET @n = LastNumber = LastNumber + 1
     WHERE ServiceId = @ServiceId AND QueueDate = @QueueDate;
    IF @@ROWCOUNT = 0
    BEGIN
        SET @n = 1;
        INSERT dbo.TicketCounters (ServiceId, QueueDate, LastNumber) VALUES (@ServiceId, @QueueDate, 1);
    END
    SELECT @Number = Code + N'-' + FORMAT(@n, N'000') FROM dbo.Services WHERE Id = @ServiceId;
END
GO

/* Поставить уведомление в очередь: всегда в приложение, в Telegram — если аккаунт привязан */
CREATE OR ALTER PROCEDURE dbo.usp_Notify
    @UserId int, @Type nvarchar(30), @DedupKey nvarchar(100),
    @TicketId int = NULL, @SendAt datetime2(0) = NULL, @Message nvarchar(1000) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET @SendAt = ISNULL(@SendAt, SYSDATETIME());
    INSERT dbo.Notifications (UserId, TicketId, Type, Channel, SendAt, Status, DedupKey, Message)
    SELECT @UserId, @TicketId, @Type, c.Channel, @SendAt, N'Pending', @DedupKey, @Message
    FROM (SELECT N'App' AS Channel
          UNION ALL
          SELECT N'Telegram'
          WHERE EXISTS (SELECT 1 FROM dbo.TelegramLinks WHERE UserId = @UserId AND TelegramId IS NOT NULL)) AS c
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Notifications n
                      WHERE n.DedupKey = @DedupKey AND n.Channel = c.Channel AND n.Status <> N'Cancelled');
END
GO

/* Отменить ещё не отправленные напоминания по талону */
CREATE OR ALTER PROCEDURE dbo.usp_CancelPendingReminders @TicketId int
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.Notifications SET Status = N'Cancelled'
    WHERE TicketId = @TicketId AND Status = N'Pending' AND Type IN (N'Reminder24h', N'Reminder1h');
END
GO

/* Подтверждение + напоминания за 24 ч и 1 ч (п. 6 ТЗ). При переносе старые напоминания снимаются. */
CREATE OR ALTER PROCEDURE dbo.usp_ScheduleReminders @TicketId int, @IsReschedule bit = 0
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @UserId int, @Start datetime2(0), @Now datetime2(0) = SYSDATETIME();
    SELECT @UserId = t.UserId, @Start = s.StartAt
    FROM dbo.Tickets t JOIN dbo.TimeSlots s ON s.Id = t.TimeSlotId
    WHERE t.Id = @TicketId AND t.Kind = N'Booking';
    IF @Start IS NULL RETURN;

    EXEC dbo.usp_CancelPendingReminders @TicketId = @TicketId;

    DECLARE @stamp nvarchar(12) = FORMAT(@Start, N'yyyyMMddHHmm');
    DECLARE @tid nvarchar(12) = CAST(@TicketId AS nvarchar(12));
    DECLARE @first nvarchar(30) = CASE WHEN @IsReschedule = 1 THEN N'Rescheduled' ELSE N'BookingConfirmed' END;
    DECLARE @key nvarchar(100), @at datetime2(0);

    SET @key = @first + N':' + @tid + N':' + @stamp;
    EXEC dbo.usp_Notify @UserId = @UserId, @Type = @first, @DedupKey = @key, @TicketId = @TicketId;

    IF DATEDIFF(MINUTE, @Now, @Start) > 24 * 60           -- запись создана заранее
    BEGIN
        SET @key = N'Reminder24h:' + @tid + N':' + @stamp;
        SET @at = DATEADD(HOUR, -24, @Start);
        EXEC dbo.usp_Notify @UserId = @UserId, @Type = N'Reminder24h', @DedupKey = @key, @TicketId = @TicketId, @SendAt = @at;
    END
    IF DATEDIFF(MINUTE, @Now, @Start) > 60
    BEGIN
        SET @key = N'Reminder1h:' + @tid + N':' + @stamp;
        SET @at = DATEADD(HOUR, -1, @Start);
        EXEC dbo.usp_Notify @UserId = @UserId, @Type = N'Reminder1h', @DedupKey = @key, @TicketId = @TicketId, @SendAt = @at;
    END
END
GO

/* Результирующая выборка по талону (для ответов клиентам) */
CREATE OR ALTER PROCEDURE dbo.usp_TicketResult @TicketId int, @IsReplay bit = 0
AS
BEGIN
    SET NOCOUNT ON;
    SELECT t.Id AS TicketId, t.Number, t.Kind, t.Status, t.QueueDate,
           s.StartAt AS SlotStartAt, s.EndAt AS SlotEndAt, s.Location,
           @IsReplay AS IsReplay
    FROM dbo.Tickets t LEFT JOIN dbo.TimeSlots s ON s.Id = t.TimeSlotId
    WHERE t.Id = @TicketId;
END
GO

/* ---------- Репутация ---------- */

/* Применить изменение репутации с ограничением 0..100 и записью в историю. Внутренняя. */
CREATE OR ALTER PROCEDURE dbo.usp_ApplyReputation
    @UserId int, @Delta int, @Reason nvarchar(300),
    @TicketId int = NULL, @Source nvarchar(10) = N'Auto', @ChangedByUserId int = NULL
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @Old int, @New int, @ChangeId int;
    SELECT @Old = Reputation FROM dbo.Users WITH (UPDLOCK) WHERE Id = @UserId;
    IF @Old IS NULL THROW 50001, N'Пользователь не найден.', 1;

    SET @New = CASE WHEN @Old + @Delta > 100 THEN 100 WHEN @Old + @Delta < 0 THEN 0 ELSE @Old + @Delta END;

    INSERT dbo.ReputationChanges (UserId, TicketId, Delta, OldValue, NewValue, Reason, Source, ChangedByUserId)
    VALUES (@UserId, @TicketId, @New - @Old, @Old, @New, @Reason, @Source, @ChangedByUserId);
    SET @ChangeId = SCOPE_IDENTITY();

    IF @New <> @Old
    BEGIN
        UPDATE dbo.Users SET Reputation = @New WHERE Id = @UserId;
        DECLARE @key nvarchar(100) = N'Reputation:' + CAST(@ChangeId AS nvarchar(12));
        EXEC dbo.usp_Notify @UserId = @UserId, @Type = N'ReputationChanged', @DedupKey = @key, @TicketId = @TicketId;
    END
END
GO

/* Ручное изменение репутации администратором (п. 3.1, 4.3) */
CREATE OR ALTER PROCEDURE dbo.usp_AdminSetReputation
    @AdminUserId int, @UserId int, @NewValue int, @Reason nvarchar(300)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Id = @AdminUserId AND Role = N'Admin' AND IsActive = 1)
        THROW 50015, N'Менять репутацию может только администратор.', 1;
    IF NULLIF(LTRIM(RTRIM(@Reason)), N'') IS NULL
        THROW 50012, N'Укажите причину изменения репутации.', 1;
    IF @NewValue NOT BETWEEN 0 AND 100
        THROW 50018, N'Репутация должна быть от 0 до 100.', 1;

    BEGIN TRAN;
    DECLARE @Old int;
    SELECT @Old = Reputation FROM dbo.Users WITH (UPDLOCK) WHERE Id = @UserId;
    IF @Old IS NULL THROW 50014, N'Пользователь не найден.', 1;

    DECLARE @Delta int = @NewValue - @Old;
    EXEC dbo.usp_ApplyReputation @UserId = @UserId, @Delta = @Delta, @Reason = @Reason,
                                 @TicketId = NULL, @Source = N'Manual', @ChangedByUserId = @AdminUserId;

    INSERT dbo.AuditLogs (ActorUserId, Action, EntityName, EntityId, OldValue, NewValue, Reason)
    VALUES (@AdminUserId, N'Reputation.Set', N'User', @UserId, CAST(@Old AS nvarchar(10)), CAST(@NewValue AS nvarchar(10)), @Reason);
    COMMIT;
END
GO

/* ---------- Бронирование ---------- */

/* Предварительная запись на слот (личная). Атомарна: место получает только один. */
CREATE OR ALTER PROCEDURE dbo.usp_BookSlot
    @UserId int, @TimeSlotId int, @IdempotencyKey uniqueidentifier = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @TicketId int;

    IF @IdempotencyKey IS NOT NULL
    BEGIN
        SELECT @TicketId = Id FROM dbo.Tickets WHERE UserId = @UserId AND IdempotencyKey = @IdempotencyKey;
        IF @TicketId IS NOT NULL
        BEGIN
            EXEC dbo.usp_TicketResult @TicketId = @TicketId, @IsReplay = 1;
            RETURN;
        END
    END

    BEGIN TRY
        BEGIN TRAN;
        DECLARE @Now datetime2(0) = SYSDATETIME();
        DECLARE @Rep int, @Category nvarchar(20), @UserActive bit;

        -- блокировка строки пользователя сериализует его параллельные запросы
        SELECT @Rep = Reputation, @Category = Category, @UserActive = IsActive
        FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE Id = @UserId;
        IF @UserActive IS NULL OR @UserActive = 0
            THROW 50001, N'Пользователь не найден или заблокирован.', 1;

        DECLARE @ServiceId int, @Start datetime2(0), @Capacity int, @Cancelled bit;
        SELECT @ServiceId = ServiceId, @Start = StartAt, @Capacity = Capacity, @Cancelled = IsCancelled
        FROM dbo.TimeSlots WITH (UPDLOCK, HOLDLOCK) WHERE Id = @TimeSlotId;
        IF @ServiceId IS NULL OR @Cancelled = 1 OR @Start <= @Now
            THROW 50003, N'Это время недоступно для записи.', 1;

        DECLARE @DeptId int, @Mode nvarchar(10), @SvcActive bit, @Mandatory bit;
        SELECT @DeptId = DepartmentId, @Mode = QueueMode, @SvcActive = IsActive, @Mandatory = IsMandatory
        FROM dbo.Services WHERE Id = @ServiceId;
        IF @SvcActive = 0 OR @Mode = N'Ticket'
            THROW 50004, N'Для этой услуги запись по времени недоступна.', 1;

        IF EXISTS (SELECT 1 FROM dbo.ServiceAccess WHERE ServiceId = @ServiceId)
           AND NOT EXISTS (SELECT 1 FROM dbo.ServiceAccess WHERE ServiceId = @ServiceId AND UserCategory = @Category)
            THROW 50009, N'Эта услуга недоступна для вашей категории.', 1;

        IF @Mandatory = 0
        BEGIN
            IF EXISTS (SELECT 1 FROM dbo.UserRestrictions
                       WHERE UserId = @UserId AND RevokedAt IS NULL AND StartAt <= @Now AND EndAt > @Now)
                THROW 50002, N'Действует ограничение на предварительную запись.', 1;
            IF CAST(@Start AS date) > DATEADD(DAY, dbo.fn_BookingHorizonDays(@Rep), CAST(@Now AS date))
                THROW 50008, N'Запись на эту дату недоступна при вашем уровне репутации.', 1;
        END

        IF EXISTS (SELECT 1 FROM dbo.Tickets
                   WHERE UserId = @UserId AND Kind = N'Booking' AND IsGroup = 0 AND IsUrgent = 0
                     AND Status IN (N'Waiting', N'Soon', N'Called', N'InProgress', N'CancelRequested'))
            THROW 50007, N'У вас уже есть активная запись. Откройте текущий талон.', 1;
        IF EXISTS (SELECT 1 FROM dbo.Tickets
                   WHERE UserId = @UserId AND Kind = N'Booking' AND IsGroup = 0 AND IsUrgent = 0
                     AND CountsTowardDailyLimit = 1 AND CreatedDate = CAST(@Now AS date))
            THROW 50006, N'На сегодня лимит предварительных записей исчерпан.', 1;

        DECLARE @Booked int;
        SELECT @Booked = COUNT(*) FROM dbo.Tickets
        WHERE TimeSlotId = @TimeSlotId
          AND Status IN (N'Waiting', N'Soon', N'Called', N'InProgress', N'CancelRequested', N'Completed');
        IF @Booked >= @Capacity
            THROW 50005, N'Свободных мест на это время нет.', 1;

        DECLARE @QDate date = CAST(@Start AS date), @Number nvarchar(20);
        EXEC dbo.usp_NextTicketNumber @ServiceId = @ServiceId, @QueueDate = @QDate, @Number = @Number OUTPUT;

        INSERT dbo.Tickets (UserId, DepartmentId, ServiceId, TimeSlotId, QueueDate, Number, Kind, Status, IdempotencyKey)
        VALUES (@UserId, @DeptId, @ServiceId, @TimeSlotId, @QDate, @Number, N'Booking', N'Waiting', @IdempotencyKey);
        SET @TicketId = SCOPE_IDENTITY();

        EXEC dbo.usp_ScheduleReminders @TicketId = @TicketId, @IsReschedule = 0;
        COMMIT;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRAN;
        DECLARE @msg nvarchar(2048) = ERROR_MESSAGE(), @num int = ERROR_NUMBER();
        IF @num IN (2601, 2627)
        BEGIN
            IF @msg LIKE N'%UX_Tickets_Idempotency%'
            BEGIN
                SELECT @TicketId = Id FROM dbo.Tickets WHERE UserId = @UserId AND IdempotencyKey = @IdempotencyKey;
                IF @TicketId IS NOT NULL
                BEGIN
                    EXEC dbo.usp_TicketResult @TicketId = @TicketId, @IsReplay = 1;
                    RETURN;
                END
            END
            IF @msg LIKE N'%UX_Tickets_DailyBookingLimit%'
                THROW 50006, N'На сегодня лимит предварительных записей исчерпан.', 1;
            IF @msg LIKE N'%UX_Tickets_OneActivePersonalBooking%'
                THROW 50007, N'У вас уже есть активная запись. Откройте текущий талон.', 1;
        END
        ;THROW;
    END CATCH

    EXEC dbo.usp_TicketResult @TicketId = @TicketId, @IsReplay = 0;
END
GO

/* Электронный талон «здесь и сейчас» */
CREATE OR ALTER PROCEDURE dbo.usp_IssueLiveTicket
    @UserId int, @ServiceId int, @IdempotencyKey uniqueidentifier = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @TicketId int;

    IF @IdempotencyKey IS NOT NULL
    BEGIN
        SELECT @TicketId = Id FROM dbo.Tickets WHERE UserId = @UserId AND IdempotencyKey = @IdempotencyKey;
        IF @TicketId IS NOT NULL
        BEGIN
            EXEC dbo.usp_TicketResult @TicketId = @TicketId, @IsReplay = 1;
            RETURN;
        END
    END

    BEGIN TRY
        BEGIN TRAN;
        DECLARE @Today date = CAST(SYSDATETIME() AS date);
        DECLARE @Category nvarchar(20), @UserActive bit;
        SELECT @Category = Category, @UserActive = IsActive
        FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE Id = @UserId;
        IF @UserActive IS NULL OR @UserActive = 0
            THROW 50001, N'Пользователь не найден или заблокирован.', 1;

        DECLARE @DeptId int, @Mode nvarchar(10), @SvcActive bit, @Paused bit;
        SELECT @DeptId = DepartmentId, @Mode = QueueMode, @SvcActive = IsActive, @Paused = IsIssuingPaused
        FROM dbo.Services WHERE Id = @ServiceId;
        IF @DeptId IS NULL OR @SvcActive = 0 OR @Mode = N'Time' OR @Paused = 1
            THROW 50004, N'Выдача талонов по этой услуге сейчас недоступна.', 1;

        IF EXISTS (SELECT 1 FROM dbo.ServiceAccess WHERE ServiceId = @ServiceId)
           AND NOT EXISTS (SELECT 1 FROM dbo.ServiceAccess WHERE ServiceId = @ServiceId AND UserCategory = @Category)
            THROW 50009, N'Эта услуга недоступна для вашей категории.', 1;

        IF EXISTS (SELECT 1 FROM dbo.Tickets
                   WHERE UserId = @UserId AND DepartmentId = @DeptId AND Kind = N'Live'
                     AND Status IN (N'Waiting', N'Soon', N'Called', N'InProgress'))
            THROW 50010, N'У вас уже есть активный талон в этой локации.', 1;

        DECLARE @Number nvarchar(20);
        EXEC dbo.usp_NextTicketNumber @ServiceId = @ServiceId, @QueueDate = @Today, @Number = @Number OUTPUT;

        INSERT dbo.Tickets (UserId, DepartmentId, ServiceId, TimeSlotId, QueueDate, Number, Kind, Status, IdempotencyKey)
        VALUES (@UserId, @DeptId, @ServiceId, NULL, @Today, @Number, N'Live', N'Waiting', @IdempotencyKey);
        SET @TicketId = SCOPE_IDENTITY();
        COMMIT;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRAN;
        DECLARE @msg nvarchar(2048) = ERROR_MESSAGE(), @num int = ERROR_NUMBER();
        IF @num IN (2601, 2627)
        BEGIN
            IF @msg LIKE N'%UX_Tickets_Idempotency%'
            BEGIN
                SELECT @TicketId = Id FROM dbo.Tickets WHERE UserId = @UserId AND IdempotencyKey = @IdempotencyKey;
                IF @TicketId IS NOT NULL
                BEGIN
                    EXEC dbo.usp_TicketResult @TicketId = @TicketId, @IsReplay = 1;
                    RETURN;
                END
            END
            IF @msg LIKE N'%UX_Tickets_OneActiveLivePerDept%'
                THROW 50010, N'У вас уже есть активный талон в этой локации.', 1;
        END
        ;THROW;
    END CATCH

    EXEC dbo.usp_TicketResult @TicketId = @TicketId, @IsReplay = 0;
END
GO

/* ---------- Отмена / перенос ---------- */

/* Отмена пользователем (п. 4.2): >=30 мин — сразу; позже — запрос с причиной */
CREATE OR ALTER PROCEDURE dbo.usp_CancelTicket
    @TicketId int, @UserId int, @Reason nvarchar(300) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    DECLARE @Now datetime2(0) = SYSDATETIME();
    DECLARE @Owner int, @Status nvarchar(20), @Kind nvarchar(10), @Start datetime2(0);
    SELECT @Owner = t.UserId, @Status = t.Status, @Kind = t.Kind, @Start = s.StartAt
    FROM dbo.Tickets t WITH (UPDLOCK)
    LEFT JOIN dbo.TimeSlots s ON s.Id = t.TimeSlotId
    WHERE t.Id = @TicketId;

    IF @Owner IS NULL THROW 50014, N'Талон не найден.', 1;
    IF @Owner <> @UserId THROW 50013, N'Это не ваш талон.', 1;
    IF @Status NOT IN (N'Waiting', N'Soon') THROW 50011, N'Талон уже нельзя отменить.', 1;

    DECLARE @FreeMinutes int = dbo.fn_PolicyInt(N'CancelFreeMinutes', 30);
    DECLARE @key nvarchar(100) = N'Cancelled:' + CAST(@TicketId AS nvarchar(12));

    IF @Kind = N'Booking' AND @Start IS NOT NULL AND DATEDIFF(MINUTE, @Now, @Start) < @FreeMinutes
    BEGIN
        IF NULLIF(LTRIM(RTRIM(@Reason)), N'') IS NULL
            THROW 50012, N'Для поздней отмены укажите причину.', 1;
        UPDATE dbo.Tickets SET Status = N'CancelRequested', CancelReason = @Reason WHERE Id = @TicketId;
    END
    ELSE
    BEGIN
        UPDATE dbo.Tickets
           SET Status = N'CancelledByUser', CancelReason = @Reason, FinishedAt = @Now
         WHERE Id = @TicketId;
        EXEC dbo.usp_CancelPendingReminders @TicketId = @TicketId;
        EXEC dbo.usp_Notify @UserId = @UserId, @Type = N'Cancelled', @DedupKey = @key, @TicketId = @TicketId;
    END
    COMMIT;
    EXEC dbo.usp_TicketResult @TicketId = @TicketId;
END
GO

/* Сотрудник решает по запросу на позднюю отмену: уважительная причина — репутация не меняется, иначе −10 */
CREATE OR ALTER PROCEDURE dbo.usp_ResolveLateCancel
    @TicketId int, @StaffUserId int, @ReasonAccepted bit
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    DECLARE @Now datetime2(0) = SYSDATETIME();
    DECLARE @UserId int, @Status nvarchar(20), @Personal bit;
    SELECT @UserId = UserId, @Status = Status,
           @Personal = CASE WHEN Kind = N'Booking' AND IsGroup = 0 AND IsUrgent = 0 THEN 1 ELSE 0 END
    FROM dbo.Tickets WITH (UPDLOCK) WHERE Id = @TicketId;

    IF @UserId IS NULL THROW 50014, N'Талон не найден.', 1;
    IF @Status <> N'CancelRequested' THROW 50011, N'По этому талону нет запроса на отмену.', 1;

    UPDATE dbo.Tickets
       SET Status = N'CancelledByUser', LateCancelAccepted = @ReasonAccepted,
           ProcessedByUserId = @StaffUserId, FinishedAt = @Now
     WHERE Id = @TicketId;
    EXEC dbo.usp_CancelPendingReminders @TicketId = @TicketId;

    IF @ReasonAccepted = 0 AND @Personal = 1
    BEGIN
        DECLARE @Delta int = dbo.fn_PolicyInt(N'RepLateCancel', -10);
        EXEC dbo.usp_ApplyReputation @UserId = @UserId, @Delta = @Delta,
             @Reason = N'Поздняя отмена без уважительной причины', @TicketId = @TicketId, @Source = N'Auto';
    END

    DECLARE @key nvarchar(100) = N'Cancelled:' + CAST(@TicketId AS nvarchar(12));
    EXEC dbo.usp_Notify @UserId = @UserId, @Type = N'Cancelled', @DedupKey = @key, @TicketId = @TicketId;

    INSERT dbo.AuditLogs (ActorUserId, Action, EntityName, EntityId, OldValue, NewValue)
    VALUES (@StaffUserId, N'Ticket.ResolveLateCancel', N'Ticket', @TicketId, N'CancelRequested',
            CASE WHEN @ReasonAccepted = 1 THEN N'CancelledByUser (reason accepted)' ELSE N'CancelledByUser (reason rejected)' END);
    COMMIT;
END
GO

/* Отмена по инициативе подразделения: причина обязательна, репутация не меняется, дневной лимит восстанавливается */
CREATE OR ALTER PROCEDURE dbo.usp_CancelByDepartment
    @TicketId int, @StaffUserId int, @Reason nvarchar(300)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF NULLIF(LTRIM(RTRIM(@Reason)), N'') IS NULL THROW 50012, N'Укажите причину отмены.', 1;
    BEGIN TRAN;
    DECLARE @UserId int, @Status nvarchar(20);
    SELECT @UserId = UserId, @Status = Status FROM dbo.Tickets WITH (UPDLOCK) WHERE Id = @TicketId;
    IF @UserId IS NULL THROW 50014, N'Талон не найден.', 1;
    IF @Status NOT IN (N'Waiting', N'Soon', N'Called', N'CancelRequested')
        THROW 50011, N'Талон в этом статусе отменить нельзя.', 1;

    UPDATE dbo.Tickets
       SET Status = N'CancelledByDept', CancelReason = @Reason, CountsTowardDailyLimit = 0,
           ProcessedByUserId = @StaffUserId, FinishedAt = SYSDATETIME()
     WHERE Id = @TicketId;
    EXEC dbo.usp_CancelPendingReminders @TicketId = @TicketId;

    DECLARE @key nvarchar(100) = N'Cancelled:' + CAST(@TicketId AS nvarchar(12));
    EXEC dbo.usp_Notify @UserId = @UserId, @Type = N'Cancelled', @DedupKey = @key, @TicketId = @TicketId;

    INSERT dbo.AuditLogs (ActorUserId, Action, EntityName, EntityId, OldValue, NewValue, Reason)
    VALUES (@StaffUserId, N'Ticket.CancelByDept', N'Ticket', @TicketId, @Status, N'CancelledByDept', @Reason);
    COMMIT;
END
GO

/* Перенос записи на другой слот той же услуги. Старое место освобождается только после успешного занятия нового. */
CREATE OR ALTER PROCEDURE dbo.usp_RescheduleTicket
    @TicketId int, @UserId int, @NewTimeSlotId int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    DECLARE @Now datetime2(0) = SYSDATETIME();
    DECLARE @Owner int, @Status nvarchar(20), @Kind nvarchar(10), @ServiceId int,
            @OldSlot int, @OldStart datetime2(0), @OldDate date, @OldNumber nvarchar(20);
    SELECT @Owner = t.UserId, @Status = t.Status, @Kind = t.Kind, @ServiceId = t.ServiceId,
           @OldSlot = t.TimeSlotId, @OldDate = t.QueueDate, @OldNumber = t.Number, @OldStart = s.StartAt
    FROM dbo.Tickets t WITH (UPDLOCK)
    LEFT JOIN dbo.TimeSlots s ON s.Id = t.TimeSlotId
    WHERE t.Id = @TicketId;

    IF @Owner IS NULL THROW 50014, N'Талон не найден.', 1;
    IF @Owner <> @UserId THROW 50013, N'Это не ваш талон.', 1;
    IF @Kind <> N'Booking' OR @OldSlot IS NULL OR @Status NOT IN (N'Waiting', N'Soon')
        THROW 50011, N'Эту запись перенести нельзя.', 1;
    IF DATEDIFF(MINUTE, @Now, @OldStart) < dbo.fn_PolicyInt(N'RescheduleCutoffMinutes', 30)
        THROW 50017, N'Срок переноса записи истёк.', 1;

    DECLARE @NewService int, @NewStart datetime2(0), @Cap int, @Cancelled bit;
    SELECT @NewService = ServiceId, @NewStart = StartAt, @Cap = Capacity, @Cancelled = IsCancelled
    FROM dbo.TimeSlots WITH (UPDLOCK, HOLDLOCK) WHERE Id = @NewTimeSlotId;
    IF @NewService IS NULL OR @NewService <> @ServiceId OR @Cancelled = 1 OR @NewStart <= @Now OR @NewTimeSlotId = @OldSlot
        THROW 50003, N'Это время недоступно для переноса.', 1;

    DECLARE @Rep int, @Mandatory bit;
    SELECT @Rep = Reputation FROM dbo.Users WHERE Id = @UserId;
    SELECT @Mandatory = IsMandatory FROM dbo.Services WHERE Id = @ServiceId;
    IF @Mandatory = 0 AND CAST(@NewStart AS date) > DATEADD(DAY, dbo.fn_BookingHorizonDays(@Rep), CAST(@Now AS date))
        THROW 50008, N'Запись на эту дату недоступна при вашем уровне репутации.', 1;

    DECLARE @Booked int;
    SELECT @Booked = COUNT(*) FROM dbo.Tickets
    WHERE TimeSlotId = @NewTimeSlotId
      AND Status IN (N'Waiting', N'Soon', N'Called', N'InProgress', N'CancelRequested', N'Completed');
    IF @Booked >= @Cap THROW 50005, N'Свободных мест на это время нет.', 1;

    DECLARE @NewDate date = CAST(@NewStart AS date), @NewNumber nvarchar(20) = @OldNumber;
    IF @NewDate <> @OldDate
        EXEC dbo.usp_NextTicketNumber @ServiceId = @ServiceId, @QueueDate = @NewDate, @Number = @NewNumber OUTPUT;

    UPDATE dbo.Tickets
       SET TimeSlotId = @NewTimeSlotId, QueueDate = @NewDate, Number = @NewNumber,
           Status = N'Waiting', RescheduleCount = RescheduleCount + 1
     WHERE Id = @TicketId;

    EXEC dbo.usp_ScheduleReminders @TicketId = @TicketId, @IsReschedule = 1;
    COMMIT;
    EXEC dbo.usp_TicketResult @TicketId = @TicketId;
END
GO

/* ---------- Работа оператора ---------- */

/* Вызвать следующего из живой очереди (или конкретный талон). Пустой результат = очередь пуста. */
CREATE OR ALTER PROCEDURE dbo.usp_CallNext
    @ServiceId int, @StaffUserId int, @TicketId int = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    DECLARE @Id int, @UserId int;

    IF @TicketId IS NULL
        SELECT TOP (1) @Id = t.Id, @UserId = t.UserId
        FROM dbo.Tickets t WITH (UPDLOCK, READPAST, ROWLOCK)
        WHERE t.ServiceId = @ServiceId AND t.Kind = N'Live' AND t.Status = N'Waiting'
          AND t.QueueDate = CAST(SYSDATETIME() AS date)
        ORDER BY t.CreatedAt, t.Id;
    ELSE
        SELECT @Id = t.Id, @UserId = t.UserId
        FROM dbo.Tickets t WITH (UPDLOCK)
        WHERE t.Id = @TicketId AND t.ServiceId = @ServiceId AND t.Status IN (N'Waiting', N'Soon');

    IF @Id IS NULL
    BEGIN
        COMMIT;
        RETURN;
    END

    UPDATE dbo.Tickets
       SET Status = N'Called', CalledAt = SYSDATETIME(), ProcessedByUserId = @StaffUserId
     WHERE Id = @Id;

    DECLARE @key nvarchar(100) = N'Called:' + CAST(@Id AS nvarchar(12));
    EXEC dbo.usp_Notify @UserId = @UserId, @Type = N'Called', @DedupKey = @key, @TicketId = @Id;
    COMMIT;
    EXEC dbo.usp_TicketResult @TicketId = @Id;
END
GO

/* Завершить приём. Своевременное посещение личной записи: +10 к репутации. Повтор безопасен. */
CREATE OR ALTER PROCEDURE dbo.usp_CompleteTicket
    @TicketId int, @StaffUserId int, @IsLate bit = 0
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    DECLARE @UserId int, @Status nvarchar(20), @Personal bit;
    SELECT @UserId = UserId, @Status = Status,
           @Personal = CASE WHEN Kind = N'Booking' AND IsGroup = 0 AND IsUrgent = 0 THEN 1 ELSE 0 END
    FROM dbo.Tickets WITH (UPDLOCK) WHERE Id = @TicketId;

    IF @UserId IS NULL THROW 50014, N'Талон не найден.', 1;
    IF @Status = N'Completed'
    BEGIN
        COMMIT;
        EXEC dbo.usp_TicketResult @TicketId = @TicketId, @IsReplay = 1;
        RETURN;
    END
    IF @Status NOT IN (N'Called', N'InProgress') THROW 50011, N'Завершить можно только вызванный или принимаемый талон.', 1;

    UPDATE dbo.Tickets
       SET Status = N'Completed', VisitedLate = @IsLate, ProcessedByUserId = @StaffUserId,
           StartedAt = ISNULL(StartedAt, CalledAt), FinishedAt = SYSDATETIME()
     WHERE Id = @TicketId;

    IF @Personal = 1 AND @IsLate = 0
    BEGIN
        DECLARE @Delta int = dbo.fn_PolicyInt(N'RepOnTime', 10);
        EXEC dbo.usp_ApplyReputation @UserId = @UserId, @Delta = @Delta,
             @Reason = N'Своевременное посещение', @TicketId = @TicketId, @Source = N'Auto';
    END
    COMMIT;
    EXEC dbo.usp_TicketResult @TicketId = @TicketId, @IsReplay = 0;
END
GO

/* Отметить неявку (п. 4.2, 4.3, 4.4). Личная запись: −20 и, при 3+ неявках за 30 дней, блокировка записи на 24 ч. */
CREATE OR ALTER PROCEDURE dbo.usp_MarkNoShow
    @TicketId int, @StaffUserId int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;
    DECLARE @Now datetime2(0) = SYSDATETIME();
    DECLARE @UserId int, @Status nvarchar(20), @Kind nvarchar(10), @Personal bit,
            @Start datetime2(0), @CalledAt datetime2(0), @LiveWait int;
    SELECT @UserId = t.UserId, @Status = t.Status, @Kind = t.Kind, @CalledAt = t.CalledAt,
           @Personal = CASE WHEN t.Kind = N'Booking' AND t.IsGroup = 0 AND t.IsUrgent = 0 THEN 1 ELSE 0 END,
           @Start = s.StartAt, @LiveWait = sv.LiveWaitMinutes
    FROM dbo.Tickets t WITH (UPDLOCK)
    JOIN dbo.Services sv ON sv.Id = t.ServiceId
    LEFT JOIN dbo.TimeSlots s ON s.Id = t.TimeSlotId
    WHERE t.Id = @TicketId;

    IF @UserId IS NULL THROW 50014, N'Талон не найден.', 1;
    IF @Status = N'NoShow'
    BEGIN
        COMMIT;
        EXEC dbo.usp_TicketResult @TicketId = @TicketId, @IsReplay = 1;
        RETURN;
    END
    IF @Status NOT IN (N'Waiting', N'Soon', N'Called') THROW 50011, N'Неявку в этом статусе отметить нельзя.', 1;

    -- срок ожидания: запись — 10 мин после начала слота; живой талон — время ожидания услуги после вызова
    IF @Kind = N'Booking' AND @Start IS NOT NULL
       AND @Now < DATEADD(MINUTE, dbo.fn_PolicyInt(N'LateToleranceMinutes', 10), @Start)
        THROW 50016, N'Допустимое время ожидания ещё не истекло.', 1;
    IF @Kind = N'Live' AND (@Status <> N'Called' OR @Now < DATEADD(MINUTE, @LiveWait, @CalledAt))
        THROW 50016, N'Допустимое время ожидания ещё не истекло.', 1;

    UPDATE dbo.Tickets
       SET Status = N'NoShow', ProcessedByUserId = @StaffUserId, FinishedAt = @Now
     WHERE Id = @TicketId;
    EXEC dbo.usp_CancelPendingReminders @TicketId = @TicketId;

    IF @Personal = 1
    BEGIN
        DECLARE @Delta int = dbo.fn_PolicyInt(N'RepNoShow', -20);
        EXEC dbo.usp_ApplyReputation @UserId = @UserId, @Delta = @Delta,
             @Reason = N'Неявка без отмены записи', @TicketId = @TicketId, @Source = N'Auto';

        DECLARE @Cnt int;
        SELECT @Cnt = COUNT(*) FROM dbo.Tickets
        WHERE UserId = @UserId AND Kind = N'Booking' AND IsGroup = 0 AND IsUrgent = 0
          AND Status = N'NoShow'
          AND FinishedAt >= DATEADD(DAY, -dbo.fn_PolicyInt(N'NoShowWindowDays', 30), @Now);

        IF @Cnt >= dbo.fn_PolicyInt(N'NoShowLimit', 3)
        BEGIN
            DECLARE @Until datetime2(0) = DATEADD(HOUR, dbo.fn_PolicyInt(N'NoShowCooldownHours', 24), @Now);
            INSERT dbo.UserRestrictions (UserId, Type, Reason, StartAt, EndAt, CreatedByUserId)
            VALUES (@UserId, N'NoShowCooldown', N'Неявки без отмены за последние 30 дней', @Now, @Until, NULL);
            DECLARE @rid int = SCOPE_IDENTITY();
            DECLARE @rkey nvarchar(100) = N'Restriction:' + CAST(@rid AS nvarchar(12));
            EXEC dbo.usp_Notify @UserId = @UserId, @Type = N'RestrictionApplied', @DedupKey = @rkey, @TicketId = @TicketId;
            INSERT dbo.AuditLogs (ActorUserId, Action, EntityName, EntityId, NewValue, Reason)
            VALUES (NULL, N'Restriction.Create', N'User', @UserId, CONVERT(nvarchar(30), @Until, 120), N'Неявки без отмены за последние 30 дней');
        END
    END
    COMMIT;
    EXEC dbo.usp_TicketResult @TicketId = @TicketId, @IsReplay = 0;
END
GO
