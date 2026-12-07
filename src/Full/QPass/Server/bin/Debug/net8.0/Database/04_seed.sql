/* =====================================================================
   04_seed.sql — начальные данные (справочники + тестовые данные для разработки)
   Политика записи заполняется всегда; подразделения, пользователи и слоты — только в пустой БД.
   ВАЖНО: PasswordHash = '!' — это заглушка, по ней войти нельзя. Хеши паролей создаёт сервер
          (например, отдельная команда/эндпоинт «seed-passwords» в ASP.NET Core). Тестовые аккаунты — только для dev.
   ===================================================================== */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
USE ElectronicQueue;
GO

/* ---------- Политика записи ---------- */
MERGE dbo.PolicySettings AS t
USING (VALUES
    (N'CancelFreeMinutes',       N'30',  N'Самостоятельная отмена не позднее чем за N минут до приёма'),
    (N'RescheduleCutoffMinutes', N'30',  N'Перенос записи не позднее чем за N минут до приёма (допущение, в ТЗ срок не задан)'),
    (N'LateToleranceMinutes',    N'10',  N'Допустимое ожидание после назначенного времени'),
    (N'RepOnTime',               N'10',  N'Репутация: своевременное посещение'),
    (N'RepLateCancel',           N'-10', N'Репутация: поздняя отмена без уважительной причины'),
    (N'RepNoShow',               N'-20', N'Репутация: неявка без отмены'),
    (N'NoShowLimit',             N'3',   N'Число неявок за период, после которого вводится ограничение'),
    (N'NoShowWindowDays',        N'30',  N'Период подсчёта неявок, дней'),
    (N'NoShowCooldownHours',     N'24',  N'Срок ограничения новых записей, часов')
) AS s (SettingName, SettingValue, Description)
ON t.SettingName = s.SettingName
WHEN NOT MATCHED THEN INSERT (SettingName, SettingValue, Description) VALUES (s.SettingName, s.SettingValue, s.Description);
GO

IF NOT EXISTS (SELECT 1 FROM dbo.Departments)
BEGIN
    /* ---------- Подразделения ---------- */
    INSERT dbo.Departments (Name, Description, Location) VALUES
        (N'Администрация',          N'Учебная часть: справки и документы',          N'Корпус 1, каб. 101'),
        (N'Столовая',               N'Живая очередь на обед',                       N'Корпус 1, 1 этаж'),
        (N'Раздевалка',             N'Выдача одежды',                               N'Корпус 1, гардероб'),
        (N'Корпоративный автобус',  N'Рейсы между корпусами и центром',             N'Остановка у главного входа'),
        (N'Бассейн',                N'Сеансы по расписанию',                        N'Спорткомплекс'),
        (N'Военно-учётный стол',    N'Постановка на воинский учёт, справки',        N'Корпус 1, каб. 105'),
        (N'Преподаватели',          N'Консультации и пересдачи',                    N'Корпус 1'),
        (N'Техподдержка',           N'Системные администраторы',                    N'Корпус 2, каб. 12');

    /* ---------- Услуги ---------- */
    INSERT dbo.Services (DepartmentId, Name, Code, Description, QueueMode, SlotMinutes, DefaultCapacity, LiveWaitMinutes, IsMandatory)
    SELECT d.Id, v.Name, v.Code, v.Descr, v.Mode, v.SlotMin, v.Cap, v.Wait, v.Mand
    FROM (VALUES
        (N'Администрация',         N'Справки и документы',  N'ADM',  N'Справки, документы, обращения в учебную часть', N'Both',   15,   1,  10, 0),
        (N'Столовая',              N'Обед',                 N'CAN',  N'Талон в живую очередь',                          N'Ticket', NULL, 1,   5, 1),
        (N'Раздевалка',            N'Выдача одежды',        N'CLK',  N'Талон в живую очередь',                          N'Ticket', NULL, 1,   5, 1),
        (N'Корпоративный автобус', N'Рейс',                 N'BUS',  N'Запись на рейс (учитывается вместимость)',       N'Time',   45,   40,  1, 1),
        (N'Бассейн',               N'Сеанс',                N'POOL', N'Запись на сеанс (учитывается вместимость)',      N'Time',   45,   12, 10, 0),
        (N'Военно-учётный стол',   N'Приём',                N'MIL',  N'Военно-учётный стол',                            N'Both',   15,   1,  10, 0),
        (N'Преподаватели',         N'Консультация',         N'CON',  N'Консультация у преподавателя',                   N'Time',   30,   1,  10, 0),
        (N'Преподаватели',         N'Пересдача',            N'RET',  N'Пересдача у преподавателя',                      N'Time',   60,   5,  10, 1)
    ) AS v (Dept, Name, Code, Descr, Mode, SlotMin, Cap, Wait, Mand)
    JOIN dbo.Departments d ON d.Name = v.Dept;

    /* ---------- Тестовые пользователи (dev) ---------- */
    INSERT dbo.Users (DepartmentId, FullName, Login, PasswordHash, Role, Category, StudyGroup)
    SELECT d.Id, v.FullName, v.Login, N'!', v.Role, v.Cat, v.Grp
    FROM (VALUES
        (NULL,                    N'Администратор сервиса',    N'admin',      N'Admin',   N'Administrator', NULL),
        (N'Техподдержка',         N'Системный администратор',  N'support',    N'Staff',   N'SysAdmin',      NULL),
        (N'Преподаватели',        N'Ирина Петровна (тест)',    N'teacher1',   N'Staff',   N'Teacher',       NULL),
        (N'Преподаватели',        N'Пётр Сергеевич (тест)',    N'teacher2',   N'Staff',   N'Teacher',       NULL),
        (N'Администрация',        N'Сотрудник учебной части',  N'adminstaff', N'Staff',   N'AdminStaff',    NULL),
        (N'Столовая',             N'Сотрудник столовой',       N'canteen1',   N'Staff',   N'CanteenStaff',  NULL),
        (N'Бассейн',              N'Сотрудник бассейна',       N'pool1',      N'Staff',   N'PoolStaff',     NULL),
        (N'Корпоративный автобус',N'Диспетчер автобуса',       N'dispatcher', N'Staff',   N'BusDispatcher', NULL),
        (N'Корпоративный автобус',N'Водитель автобуса',        N'driver1',    N'Staff',   N'BusDriver',     NULL),
        (NULL,                    N'Студент Первый',           N'student1',   N'Student', N'Student',       N'ИС-21'),
        (NULL,                    N'Студент Второй',           N'student2',   N'Student', N'Student',       N'ИС-21'),
        (NULL,                    N'Староста Группы',          N'headman1',   N'Student', N'Headman',       N'ИС-21')
    ) AS v (Dept, FullName, Login, Role, Cat, Grp)
    LEFT JOIN dbo.Departments d ON d.Name = v.Dept;

    /* ---------- Ответственные ---------- */
    INSERT dbo.StaffAssignments (UserId, DepartmentId, ServiceId)
    SELECT u.Id, d.Id, NULL
    FROM (VALUES (N'teacher1', N'Преподаватели'), (N'teacher2', N'Преподаватели'),
                 (N'adminstaff', N'Администрация'), (N'adminstaff', N'Военно-учётный стол'),
                 (N'canteen1', N'Столовая'), (N'canteen1', N'Раздевалка'),
                 (N'pool1', N'Бассейн'), (N'dispatcher', N'Корпоративный автобус'),
                 (N'driver1', N'Корпоративный автобус')) AS v (Login, Dept)
    JOIN dbo.Users u ON u.Login = v.Login
    JOIN dbo.Departments d ON d.Name = v.Dept;

    /* ---------- Слоты на ближайшие 14 дней (только будни) ---------- */
    DECLARE @Today date = CAST(SYSDATETIME() AS date);
    CREATE TABLE #WorkDays (D date NOT NULL PRIMARY KEY);
    INSERT #WorkDays (D)
    SELECT x.D
    FROM (SELECT TOP (14) DATEADD(DAY, ROW_NUMBER() OVER (ORDER BY (SELECT NULL)), @Today) AS D
          FROM sys.all_objects) x
    WHERE DATEDIFF(DAY, '19000101', x.D) % 7 < 5;          -- 1900-01-01 — понедельник

    -- консультации: 4 слота у teacher1, 3 слота у teacher2
    INSERT dbo.TimeSlots (ServiceId, StaffUserId, StartAt, EndAt, Capacity, Location)
    SELECT s.Id, u.Id, DATEADD(MINUTE, m.Mins, CAST(w.D AS datetime2(0))),
           DATEADD(MINUTE, m.Mins + s.SlotMinutes, CAST(w.D AS datetime2(0))), 1, N'Корпус 1, каб. 204'
    FROM #WorkDays w
    CROSS JOIN (VALUES (600), (630), (660), (690)) AS m (Mins)
    JOIN dbo.Services s ON s.Code = N'CON'
    JOIN dbo.Users u ON u.Login = N'teacher1';

    INSERT dbo.TimeSlots (ServiceId, StaffUserId, StartAt, EndAt, Capacity, Location)
    SELECT s.Id, u.Id, DATEADD(MINUTE, m.Mins, CAST(w.D AS datetime2(0))),
           DATEADD(MINUTE, m.Mins + s.SlotMinutes, CAST(w.D AS datetime2(0))), 1, N'Корпус 2, каб. 310'
    FROM #WorkDays w
    CROSS JOIN (VALUES (840), (870), (900)) AS m (Mins)
    JOIN dbo.Services s ON s.Code = N'CON'
    JOIN dbo.Users u ON u.Login = N'teacher2';

    -- пересдачи у teacher2 (до 5 человек)
    INSERT dbo.TimeSlots (ServiceId, StaffUserId, StartAt, EndAt, Capacity, Location)
    SELECT s.Id, u.Id, DATEADD(MINUTE, 780, CAST(w.D AS datetime2(0))),
           DATEADD(MINUTE, 780 + s.SlotMinutes, CAST(w.D AS datetime2(0))), s.DefaultCapacity, N'Корпус 2, каб. 310'
    FROM #WorkDays w
    JOIN dbo.Services s ON s.Code = N'RET'
    JOIN dbo.Users u ON u.Login = N'teacher2';

    -- бассейн: 3 сеанса в день
    INSERT dbo.TimeSlots (ServiceId, StaffUserId, StartAt, EndAt, Capacity, Location, Title)
    SELECT s.Id, u.Id, DATEADD(MINUTE, m.Mins, CAST(w.D AS datetime2(0))),
           DATEADD(MINUTE, m.Mins + s.SlotMinutes, CAST(w.D AS datetime2(0))), s.DefaultCapacity, N'Спорткомплекс', N'Сеанс плавания'
    FROM #WorkDays w
    CROSS JOIN (VALUES (480), (570), (660)) AS m (Mins)
    JOIN dbo.Services s ON s.Code = N'POOL'
    JOIN dbo.Users u ON u.Login = N'pool1';

    -- автобус: два рейса в день
    INSERT dbo.TimeSlots (ServiceId, StaffUserId, StartAt, EndAt, Capacity, Location, Title)
    SELECT s.Id, u.Id, DATEADD(MINUTE, m.Mins, CAST(w.D AS datetime2(0))),
           DATEADD(MINUTE, m.Mins + s.SlotMinutes, CAST(w.D AS datetime2(0))), s.DefaultCapacity,
           N'Остановка у главного входа', m.Title
    FROM #WorkDays w
    CROSS JOIN (VALUES (450, N'Колледж → центр, утро'), (990, N'Колледж → центр, вечер')) AS m (Mins, Title)
    JOIN dbo.Services s ON s.Code = N'BUS'
    JOIN dbo.Users u ON u.Login = N'dispatcher';

    DROP TABLE #WorkDays;
END
GO
