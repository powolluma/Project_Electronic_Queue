/* =====================================================================
   Электронная очередь колледжа — 01_schema.sql
   MS SQL Server 2019+ (минимум 2016 SP1: CREATE OR ALTER, filtered indexes)
   Создаёт БД, таблицы, ограничения, индексы.
   Основа — ER-диаграмма команды (uml/db_uml) + требования ТЗ.
   Скрипт НЕ перезапускаемый: для чистого пересоздания -> DROP DATABASE ElectronicQueue.
   ===================================================================== */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF DB_ID(N'ElectronicQueue') IS NULL
    CREATE DATABASE ElectronicQueue COLLATE Cyrillic_General_CI_AS;
GO
USE ElectronicQueue;
GO

/* ---------- Подразделения ---------- */
CREATE TABLE dbo.Departments (
    Id          int IDENTITY(1,1) NOT NULL,
    Name        nvarchar(100) NOT NULL,
    Description nvarchar(500) NULL,
    Location    nvarchar(200) NULL,                       -- корпус / кабинет по умолчанию
    IsActive    bit NOT NULL CONSTRAINT DF_Departments_IsActive DEFAULT (1),
    CONSTRAINT PK_Departments PRIMARY KEY (Id),
    CONSTRAINT UQ_Departments_Name UNIQUE (Name)
);
GO

/* ---------- Пользователи ----------
   Role     : Admin | Student | Staff
   Category : Administrator | Student, Headman | Teacher, AdminStaff, CanteenStaff,
              PoolStaff, BusDriver, BusDispatcher, SysAdmin
   AdminStaff   = сотрудник администрации и военно-учётного стола
   CanteenStaff = сотрудник столовой и раздевалки                          */
CREATE TABLE dbo.Users (
    Id           int IDENTITY(1,1) NOT NULL,
    DepartmentId int NULL,                                -- «домашнее» подразделение сотрудника
    FullName     nvarchar(150) NOT NULL,
    Login        nvarchar(50)  NOT NULL,
    PasswordHash nvarchar(255) NOT NULL,                  -- стойкий хеш (PBKDF2/BCrypt), формирует сервер
    Role         nvarchar(20)  NOT NULL,
    Category     nvarchar(20)  NOT NULL,
    StudyGroup   nvarchar(30)  NULL,
    Reputation   int NOT NULL CONSTRAINT DF_Users_Reputation DEFAULT (100),
    IsActive     bit NOT NULL CONSTRAINT DF_Users_IsActive DEFAULT (1),
    CreatedAt    datetime2(0) NOT NULL CONSTRAINT DF_Users_CreatedAt DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_Users PRIMARY KEY (Id),
    CONSTRAINT UQ_Users_Login UNIQUE (Login),
    CONSTRAINT FK_Users_Departments FOREIGN KEY (DepartmentId) REFERENCES dbo.Departments (Id),
    CONSTRAINT CK_Users_Reputation CHECK (Reputation BETWEEN 0 AND 100),
    CONSTRAINT CK_Users_Role CHECK (Role IN (N'Admin', N'Student', N'Staff')),
    CONSTRAINT CK_Users_RoleCategory CHECK (
           (Role = N'Admin'   AND Category = N'Administrator')
        OR (Role = N'Student' AND Category IN (N'Student', N'Headman'))
        OR (Role = N'Staff'   AND Category IN (N'Teacher', N'AdminStaff', N'CanteenStaff',
                                               N'PoolStaff', N'BusDriver', N'BusDispatcher', N'SysAdmin')))
);
GO

/* ---------- Услуги ----------
   QueueMode: Time (по времени) | Ticket (электронные талоны) | Both */
CREATE TABLE dbo.Services (
    Id              int IDENTITY(1,1) NOT NULL,
    DepartmentId    int NOT NULL,
    Name            nvarchar(100) NOT NULL,
    Code            nvarchar(4)   NOT NULL,               -- префикс номера талона: CAN-007
    Description     nvarchar(300) NULL,
    QueueMode       nvarchar(10)  NOT NULL CONSTRAINT DF_Services_QueueMode DEFAULT (N'Both'),
    SlotMinutes     int NULL,                             -- длительность приёма по умолчанию
    DefaultCapacity int NOT NULL CONSTRAINT DF_Services_Capacity DEFAULT (1),
    LiveWaitMinutes int NOT NULL CONSTRAINT DF_Services_LiveWait DEFAULT (10), -- ожидание после вызова (живой талон)
    IsMandatory     bit NOT NULL CONSTRAINT DF_Services_Mandatory DEFAULT (0), -- ограничения репутации не применяются (п. 4.4)
    IsIssuingPaused bit NOT NULL CONSTRAINT DF_Services_Paused DEFAULT (0),    -- сотрудник приостановил выдачу талонов
    IsActive        bit NOT NULL CONSTRAINT DF_Services_IsActive DEFAULT (1),
    CONSTRAINT PK_Services PRIMARY KEY (Id),
    CONSTRAINT UQ_Services_DeptName UNIQUE (DepartmentId, Name),
    CONSTRAINT UQ_Services_Code UNIQUE (Code),
    CONSTRAINT UQ_Services_IdDept UNIQUE (Id, DepartmentId),   -- для составного FK из Tickets
    CONSTRAINT FK_Services_Departments FOREIGN KEY (DepartmentId) REFERENCES dbo.Departments (Id),
    CONSTRAINT CK_Services_QueueMode CHECK (QueueMode IN (N'Time', N'Ticket', N'Both')),
    CONSTRAINT CK_Services_Numbers CHECK (DefaultCapacity > 0 AND LiveWaitMinutes > 0 AND (SlotMinutes IS NULL OR SlotMinutes > 0))
);
GO

/* Доступ к услуге по категории пользователя. Нет строк = доступно всем. */
CREATE TABLE dbo.ServiceAccess (
    ServiceId    int NOT NULL,
    UserCategory nvarchar(20) NOT NULL,
    CONSTRAINT PK_ServiceAccess PRIMARY KEY (ServiceId, UserCategory),
    CONSTRAINT FK_ServiceAccess_Services FOREIGN KEY (ServiceId) REFERENCES dbo.Services (Id) ON DELETE CASCADE
);
GO

/* Ответственные за подразделения/услуги (п. 3.1). ServiceId = NULL -> всё подразделение. */
CREATE TABLE dbo.StaffAssignments (
    Id           int IDENTITY(1,1) NOT NULL,
    UserId       int NOT NULL,
    DepartmentId int NOT NULL,
    ServiceId    int NULL,
    CONSTRAINT PK_StaffAssignments PRIMARY KEY (Id),
    CONSTRAINT UQ_StaffAssignments UNIQUE (UserId, DepartmentId, ServiceId),
    CONSTRAINT FK_StaffAssignments_Users FOREIGN KEY (UserId) REFERENCES dbo.Users (Id),
    CONSTRAINT FK_StaffAssignments_Departments FOREIGN KEY (DepartmentId) REFERENCES dbo.Departments (Id),
    CONSTRAINT FK_StaffAssignments_Services FOREIGN KEY (ServiceId) REFERENCES dbo.Services (Id)
);
GO

/* ---------- Временные слоты (консультации, пересдачи, сеансы бассейна, рейсы автобуса) ---------- */
CREATE TABLE dbo.TimeSlots (
    Id           int IDENTITY(1,1) NOT NULL,
    ServiceId    int NOT NULL,
    StaffUserId  int NULL,                                -- преподаватель / ответственный
    StartAt      datetime2(0) NOT NULL,
    EndAt        datetime2(0) NOT NULL,
    Capacity     int NOT NULL CONSTRAINT DF_TimeSlots_Capacity DEFAULT (1),
    Location     nvarchar(100) NULL,                      -- «Корпус 1, каб. 204»
    Title        nvarchar(150) NULL,                      -- название рейса / сеанса
    IsCancelled  bit NOT NULL CONSTRAINT DF_TimeSlots_IsCancelled DEFAULT (0),
    CancelReason nvarchar(300) NULL,
    CONSTRAINT PK_TimeSlots PRIMARY KEY (Id),
    CONSTRAINT UQ_TimeSlots_IdService UNIQUE (Id, ServiceId),
    CONSTRAINT FK_TimeSlots_Services FOREIGN KEY (ServiceId) REFERENCES dbo.Services (Id),
    CONSTRAINT FK_TimeSlots_Staff FOREIGN KEY (StaffUserId) REFERENCES dbo.Users (Id),
    CONSTRAINT CK_TimeSlots_Period CHECK (EndAt > StartAt),
    CONSTRAINT CK_TimeSlots_Capacity CHECK (Capacity > 0),
    CONSTRAINT CK_TimeSlots_CancelReason CHECK (IsCancelled = 0 OR CancelReason IS NOT NULL)
);
CREATE INDEX IX_TimeSlots_Service_Start ON dbo.TimeSlots (ServiceId, StartAt) INCLUDE (StaffUserId, Capacity, IsCancelled);
-- у одного преподавателя не может быть двух действующих слотов на одно время
CREATE UNIQUE INDEX UX_TimeSlots_StaffStart ON dbo.TimeSlots (StaffUserId, StartAt)
    WHERE StaffUserId IS NOT NULL AND IsCancelled = 0;
GO

/* ---------- Талоны / записи ----------
   Kind   : Booking (предварительная запись на слот) | Live (талон «здесь и сейчас»)
   Status : Waiting (Ожидает посещения), Soon (Скоро приём), Called (Пользователь вызван),
            InProgress (В процессе), Completed (Завершена), CancelledByUser, CancelledByDept,
            NoShow (Неявка), CancelRequested (Запрошена отмена)
   IsGroup / IsUrgent — служебные обращения старосты (не входят в личные лимиты и репутацию). */
CREATE TABLE dbo.Tickets (
    Id                     int IDENTITY(1,1) NOT NULL,
    UserId                 int NOT NULL,
    DepartmentId           int NOT NULL,                  -- денормализация для индекса «один живой талон на локацию»
    ServiceId              int NOT NULL,
    TimeSlotId             int NULL,
    QueueDate              date NOT NULL,                 -- дата посещения (для живых — день выдачи)
    Number                 nvarchar(20) NOT NULL,         -- CAN-007
    Kind                   nvarchar(10) NOT NULL,
    Status                 nvarchar(20) NOT NULL CONSTRAINT DF_Tickets_Status DEFAULT (N'Waiting'),
    IsGroup                bit NOT NULL CONSTRAINT DF_Tickets_IsGroup DEFAULT (0),
    IsUrgent               bit NOT NULL CONSTRAINT DF_Tickets_IsUrgent DEFAULT (0),
    GroupName              nvarchar(30)  NULL,
    AffectedCount          int NULL,
    Topic                  nvarchar(300) NULL,
    UrgentReason           nvarchar(500) NULL,
    ReviewState            nvarchar(15)  NULL,            -- для служебных: Pending | Scheduled | NeedInfo | Rejected
    StaffComment           nvarchar(500) NULL,
    CancelReason           nvarchar(300) NULL,
    LateCancelAccepted     bit NULL,                      -- решение сотрудника по поздней отмене (1 = уважительная)
    VisitedLate            bit NULL,                      -- пришёл с опозданием
    CountsTowardDailyLimit bit NOT NULL CONSTRAINT DF_Tickets_CountsLimit DEFAULT (1), -- 0 = лимит восстановлен (п. 4.1)
    RescheduleCount        int NOT NULL CONSTRAINT DF_Tickets_Resched DEFAULT (0),
    IdempotencyKey         uniqueidentifier NULL,         -- защита от дублей при повторном запросе (п. 9.3)
    ProcessedByUserId      int NULL,                      -- сотрудник, подтвердивший итоговый статус
    CreatedAt              datetime2(0) NOT NULL CONSTRAINT DF_Tickets_CreatedAt DEFAULT (SYSDATETIME()),
    CalledAt               datetime2(0) NULL,
    StartedAt              datetime2(0) NULL,
    FinishedAt             datetime2(0) NULL,
    CreatedDate            AS CAST(CreatedAt AS date) PERSISTED,
    RowVer                 rowversion NOT NULL,           -- оптимистичная блокировка для EF Core
    CONSTRAINT PK_Tickets PRIMARY KEY (Id),
    CONSTRAINT FK_Tickets_Users FOREIGN KEY (UserId) REFERENCES dbo.Users (Id),
    CONSTRAINT FK_Tickets_Processed FOREIGN KEY (ProcessedByUserId) REFERENCES dbo.Users (Id),
    CONSTRAINT FK_Tickets_Services FOREIGN KEY (ServiceId, DepartmentId) REFERENCES dbo.Services (Id, DepartmentId),
    CONSTRAINT FK_Tickets_TimeSlots FOREIGN KEY (TimeSlotId, ServiceId) REFERENCES dbo.TimeSlots (Id, ServiceId),
    CONSTRAINT CK_Tickets_Kind CHECK (Kind IN (N'Booking', N'Live')),
    CONSTRAINT CK_Tickets_Status CHECK (Status IN (N'Waiting', N'Soon', N'Called', N'InProgress', N'Completed',
                                                   N'CancelledByUser', N'CancelledByDept', N'NoShow', N'CancelRequested')),
    CONSTRAINT CK_Tickets_ReviewState CHECK (ReviewState IS NULL OR ReviewState IN (N'Pending', N'Scheduled', N'NeedInfo', N'Rejected')),
    CONSTRAINT CK_Tickets_Shape CHECK (
           (Kind = N'Live'    AND TimeSlotId IS NULL AND IsGroup = 0 AND IsUrgent = 0)
        OR (Kind = N'Booking' AND (TimeSlotId IS NOT NULL OR IsGroup = 1 OR IsUrgent = 1))),
    CONSTRAINT CK_Tickets_Group  CHECK (IsGroup = 0 OR (GroupName IS NOT NULL AND AffectedCount > 0 AND Topic IS NOT NULL)),
    CONSTRAINT CK_Tickets_Urgent CHECK (IsUrgent = 0 OR UrgentReason IS NOT NULL)
);
GO
-- один номер талона на услугу в день
CREATE UNIQUE INDEX UX_Tickets_Number ON dbo.Tickets (ServiceId, QueueDate, Number);
-- идемпотентность: повторный запрос с тем же ключом не создаёт дубль
CREATE UNIQUE INDEX UX_Tickets_Idempotency ON dbo.Tickets (UserId, IdempotencyKey) WHERE IdempotencyKey IS NOT NULL;
-- у студента одна активная личная предварительная запись (п. 4.1)
CREATE UNIQUE INDEX UX_Tickets_OneActivePersonalBooking ON dbo.Tickets (UserId)
    WHERE Kind = N'Booking' AND IsGroup = 0 AND IsUrgent = 0
      AND Status IN (N'Waiting', N'Soon', N'Called', N'InProgress', N'CancelRequested');
-- не более одной личной предварительной записи за календарный день; отмена самим пользователем лимит не восстанавливает
CREATE UNIQUE INDEX UX_Tickets_DailyBookingLimit ON dbo.Tickets (UserId, CreatedDate)
    WHERE Kind = N'Booking' AND IsGroup = 0 AND IsUrgent = 0 AND CountsTowardDailyLimit = 1;
-- нельзя одновременно держать несколько живых талонов одной локации
CREATE UNIQUE INDEX UX_Tickets_OneActiveLivePerDept ON dbo.Tickets (UserId, DepartmentId)
    WHERE Kind = N'Live' AND Status IN (N'Waiting', N'Soon', N'Called', N'InProgress');
CREATE INDEX IX_Tickets_User ON dbo.Tickets (UserId, Status) INCLUDE (QueueDate, Number, Kind, ServiceId, TimeSlotId);
CREATE INDEX IX_Tickets_Slot ON dbo.Tickets (TimeSlotId, Status) WHERE TimeSlotId IS NOT NULL;
CREATE INDEX IX_Tickets_LiveQueue ON dbo.Tickets (ServiceId, QueueDate, Status, CreatedAt) WHERE Kind = N'Live';
GO

/* Счётчики номеров талонов (сброс каждый день по услуге) */
CREATE TABLE dbo.TicketCounters (
    ServiceId  int NOT NULL,
    QueueDate  date NOT NULL,
    LastNumber int NOT NULL CONSTRAINT DF_TicketCounters_Last DEFAULT (0),
    CONSTRAINT PK_TicketCounters PRIMARY KEY (ServiceId, QueueDate),
    CONSTRAINT FK_TicketCounters_Services FOREIGN KEY (ServiceId) REFERENCES dbo.Services (Id)
);
GO

/* ---------- История репутации ---------- */
CREATE TABLE dbo.ReputationChanges (
    Id              int IDENTITY(1,1) NOT NULL,
    UserId          int NOT NULL,
    TicketId        int NULL,
    Delta           int NOT NULL,                         -- фактически применённое изменение (с учётом границ 0..100)
    OldValue        int NOT NULL,
    NewValue        int NOT NULL,
    Reason          nvarchar(300) NOT NULL,
    Source          nvarchar(10) NOT NULL CONSTRAINT DF_RepChanges_Source DEFAULT (N'Auto'),
    ChangedByUserId int NULL,                             -- администратор при ручном изменении
    CreatedAt       datetime2(0) NOT NULL CONSTRAINT DF_RepChanges_CreatedAt DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_ReputationChanges PRIMARY KEY (Id),
    CONSTRAINT FK_RepChanges_Users FOREIGN KEY (UserId) REFERENCES dbo.Users (Id),
    CONSTRAINT FK_RepChanges_Tickets FOREIGN KEY (TicketId) REFERENCES dbo.Tickets (Id),
    CONSTRAINT FK_RepChanges_ChangedBy FOREIGN KEY (ChangedByUserId) REFERENCES dbo.Users (Id),
    CONSTRAINT CK_RepChanges_Source CHECK (Source IN (N'Auto', N'Manual')),
    CONSTRAINT CK_RepChanges_Range CHECK (OldValue BETWEEN 0 AND 100 AND NewValue BETWEEN 0 AND 100 AND NewValue = OldValue + Delta),
    CONSTRAINT CK_RepChanges_Manual CHECK (Source = N'Auto' OR (ChangedByUserId IS NOT NULL AND LEN(LTRIM(RTRIM(Reason))) > 0))
);
-- по одному талону автоматическое начисление/списание возможно только один раз
CREATE UNIQUE INDEX UX_RepChanges_TicketAuto ON dbo.ReputationChanges (TicketId) WHERE TicketId IS NOT NULL AND Source = N'Auto';
CREATE INDEX IX_RepChanges_User ON dbo.ReputationChanges (UserId, CreatedAt DESC);
GO

/* ---------- Ограничения на запись ---------- */
CREATE TABLE dbo.UserRestrictions (
    Id              int IDENTITY(1,1) NOT NULL,
    UserId          int NOT NULL,
    Type            nvarchar(15) NOT NULL CONSTRAINT DF_Restr_Type DEFAULT (N'NoShowCooldown'),
    Reason          nvarchar(300) NOT NULL,
    StartAt         datetime2(0) NOT NULL,
    EndAt           datetime2(0) NOT NULL,
    CreatedByUserId int NULL,                             -- NULL = система
    RevokedAt       datetime2(0) NULL,
    RevokedByUserId int NULL,
    RevokeReason    nvarchar(300) NULL,
    CONSTRAINT PK_UserRestrictions PRIMARY KEY (Id),
    CONSTRAINT FK_Restr_Users FOREIGN KEY (UserId) REFERENCES dbo.Users (Id),
    CONSTRAINT FK_Restr_CreatedBy FOREIGN KEY (CreatedByUserId) REFERENCES dbo.Users (Id),
    CONSTRAINT FK_Restr_RevokedBy FOREIGN KEY (RevokedByUserId) REFERENCES dbo.Users (Id),
    CONSTRAINT CK_Restr_Type CHECK (Type IN (N'NoShowCooldown', N'Manual')),
    CONSTRAINT CK_Restr_Period CHECK (EndAt > StartAt),
    CONSTRAINT CK_Restr_Revoke CHECK (RevokedAt IS NULL OR (RevokedByUserId IS NOT NULL AND RevokeReason IS NOT NULL))
);
CREATE INDEX IX_Restr_User_End ON dbo.UserRestrictions (UserId, EndAt);
GO

/* ---------- Привязка Telegram ---------- */
CREATE TABLE dbo.TelegramLinks (
    Id            int IDENTITY(1,1) NOT NULL,
    UserId        int NOT NULL,
    TelegramId    bigint NULL,                            -- NULL, пока привязка не завершена
    LinkCode      nvarchar(6) NULL,                       -- одноразовый 6-значный код
    CodeExpiresAt datetime2(0) NULL,                      -- срок жизни 10 минут
    LinkedAt      datetime2(0) NULL,
    CONSTRAINT PK_TelegramLinks PRIMARY KEY (Id),
    CONSTRAINT UQ_TelegramLinks_User UNIQUE (UserId),
    CONSTRAINT FK_TelegramLinks_Users FOREIGN KEY (UserId) REFERENCES dbo.Users (Id),
    CONSTRAINT CK_TelegramLinks_State CHECK ((TelegramId IS NULL AND LinkedAt IS NULL) OR (TelegramId IS NOT NULL AND LinkedAt IS NOT NULL)),
    CONSTRAINT CK_TelegramLinks_Code CHECK (LinkCode IS NULL OR CodeExpiresAt IS NOT NULL)
);
CREATE UNIQUE INDEX UX_TelegramLinks_TelegramId ON dbo.TelegramLinks (TelegramId) WHERE TelegramId IS NOT NULL;
CREATE UNIQUE INDEX UX_TelegramLinks_Code ON dbo.TelegramLinks (LinkCode) WHERE LinkCode IS NOT NULL;
GO

/* ---------- Уведомления (очередь отправки + лента в приложении) ----------
   Message = NULL -> текст по Type и TicketId формирует сервер. */
CREATE TABLE dbo.Notifications (
    Id        int IDENTITY(1,1) NOT NULL,
    UserId    int NOT NULL,
    TicketId  int NULL,
    Type      nvarchar(30) NOT NULL,
    Channel   nvarchar(10) NOT NULL,
    Message   nvarchar(1000) NULL,
    SendAt    datetime2(0) NOT NULL,
    SentAt    datetime2(0) NULL,
    Status    nvarchar(10) NOT NULL CONSTRAINT DF_Notif_Status DEFAULT (N'Pending'),
    Attempts  tinyint NOT NULL CONSTRAINT DF_Notif_Attempts DEFAULT (0),
    IsRead    bit NOT NULL CONSTRAINT DF_Notif_IsRead DEFAULT (0),
    DedupKey  nvarchar(100) NOT NULL,                     -- «Reminder1h:123:202611261030»
    CONSTRAINT PK_Notifications PRIMARY KEY (Id),
    CONSTRAINT FK_Notif_Users FOREIGN KEY (UserId) REFERENCES dbo.Users (Id),
    CONSTRAINT FK_Notif_Tickets FOREIGN KEY (TicketId) REFERENCES dbo.Tickets (Id),
    CONSTRAINT CK_Notif_Type CHECK (Type IN (N'BookingConfirmed', N'Reminder24h', N'Reminder1h', N'Called', N'Cancelled',
                                             N'Rescheduled', N'ReputationChanged', N'RestrictionApplied', N'SupportReply', N'TelegramLinked')),
    CONSTRAINT CK_Notif_Channel CHECK (Channel IN (N'App', N'Telegram')),
    CONSTRAINT CK_Notif_Status CHECK (Status IN (N'Pending', N'Sent', N'Failed', N'Cancelled'))
);
-- одно и то же событие в один канал дважды не отправляется
CREATE UNIQUE INDEX UX_Notifications_Dedup ON dbo.Notifications (DedupKey, Channel) WHERE Status <> N'Cancelled';
CREATE INDEX IX_Notifications_Due ON dbo.Notifications (SendAt) INCLUDE (UserId, TicketId, Type, Channel) WHERE Status = N'Pending';
CREATE INDEX IX_Notifications_User ON dbo.Notifications (UserId, Channel, IsRead, SendAt DESC);
GO

/* ---------- Техподдержка ---------- */
CREATE TABLE dbo.SupportRequests (
    Id               int IDENTITY(1,1) NOT NULL,         -- номер обращения
    UserId           int NOT NULL,
    TicketId         int NULL,
    Category         nvarchar(20) NOT NULL,
    Description      nvarchar(2000) NOT NULL,
    Status           nvarchar(12) NOT NULL CONSTRAINT DF_Support_Status DEFAULT (N'New'),
    Response         nvarchar(2000) NULL,
    AssignedToUserId int NULL,
    EscalatedToAdmin bit NOT NULL CONSTRAINT DF_Support_Escalated DEFAULT (0),
    CreatedAt        datetime2(0) NOT NULL CONSTRAINT DF_Support_CreatedAt DEFAULT (SYSDATETIME()),
    UpdatedAt        datetime2(0) NOT NULL CONSTRAINT DF_Support_UpdatedAt DEFAULT (SYSDATETIME()),
    ClosedAt         datetime2(0) NULL,
    CONSTRAINT PK_SupportRequests PRIMARY KEY (Id),
    CONSTRAINT FK_Support_Users FOREIGN KEY (UserId) REFERENCES dbo.Users (Id),
    CONSTRAINT FK_Support_Tickets FOREIGN KEY (TicketId) REFERENCES dbo.Tickets (Id),
    CONSTRAINT FK_Support_Assigned FOREIGN KEY (AssignedToUserId) REFERENCES dbo.Users (Id),
    -- Reputation = репутация и ошибочная неявка; Booking = бронирование/отмена; Notifications; Login = вход и привязка Telegram
    CONSTRAINT CK_Support_Category CHECK (Category IN (N'Reputation', N'Booking', N'Notifications', N'Login', N'Other')),
    CONSTRAINT CK_Support_Status CHECK (Status IN (N'New', N'InProgress', N'Closed')),
    CONSTRAINT CK_Support_Closed CHECK (Status <> N'Closed' OR (Response IS NOT NULL AND ClosedAt IS NOT NULL))
);
CREATE INDEX IX_Support_User ON dbo.SupportRequests (UserId, Status);
CREATE INDEX IX_Support_Status ON dbo.SupportRequests (Status, CreatedAt);
GO

/* ---------- Журнал действий (только добавление) ---------- */
CREATE TABLE dbo.AuditLogs (
    Id          bigint IDENTITY(1,1) NOT NULL,
    ActorUserId int NULL,                                 -- NULL = система
    Action      nvarchar(60) NOT NULL,                    -- Reputation.Set, Ticket.CancelByDept ...
    EntityName  nvarchar(40) NOT NULL,
    EntityId    int NULL,
    OldValue    nvarchar(1000) NULL,
    NewValue    nvarchar(1000) NULL,
    Reason      nvarchar(500) NULL,
    CreatedAt   datetime2(0) NOT NULL CONSTRAINT DF_Audit_CreatedAt DEFAULT (SYSDATETIME()),
    CONSTRAINT PK_AuditLogs PRIMARY KEY (Id),
    CONSTRAINT FK_Audit_Users FOREIGN KEY (ActorUserId) REFERENCES dbo.Users (Id)
);
CREATE INDEX IX_Audit_Entity ON dbo.AuditLogs (EntityName, EntityId);
CREATE INDEX IX_Audit_Actor ON dbo.AuditLogs (ActorUserId, CreatedAt);
GO
CREATE TRIGGER dbo.TR_AuditLogs_Immutable ON dbo.AuditLogs
AFTER UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    THROW 50100, N'Журнал действий нельзя изменять или удалять.', 1;
END
GO

/* ---------- Общая политика записи (настраивается администратором) ---------- */
CREATE TABLE dbo.PolicySettings (
    SettingName  nvarchar(50) NOT NULL,
    SettingValue nvarchar(50) NOT NULL,
    Description  nvarchar(200) NULL,
    CONSTRAINT PK_PolicySettings PRIMARY KEY (SettingName)
);
GO
