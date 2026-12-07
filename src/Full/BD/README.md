# БД «Электронная очередь колледжа» (MS SQL Server)

## Развёртывание
Выполнять по порядку в SSMS / Azure Data Studio (SQL Server 2019+, подойдёт и 2016 SP1+):

| Файл | Что делает |
|---|---|
| `01_schema.sql` | создаёт БД `ElectronicQueue`, 15 таблиц, ограничения, индексы, триггер неизменяемости журнала |
| `02_views_functions.sql` | функции (`fn_PolicyInt`, `fn_ReputationLevel`, `fn_BookingHorizonDays`) и 4 представления |
| `03_procedures.sql` | 16 процедур для операций, где нужна атомарность (запись, талон, отмена, перенос, вызов, репутация) |
| `04_seed.sql` | политика записи; подразделения, услуги, тестовые пользователи и слоты на 14 дней (только в пустой БД) |
| `05_smoke_tests.sql` | проверка ключевых правил ТЗ, результат `OK` / `FAIL` во вкладке Messages |

Для EF Core: `dotnet ef dbcontext scaffold` (database-first). `Tickets.RowVer` — `rowversion`, отметить как concurrency token. Процедуры вызываются через `FromSql` / `ExecuteSqlRaw` или Dapper; ошибки приходят как `SqlException.Number` 50001–50018 (список — в шапке `03_procedures.sql`).

## Как ТЗ превращено в ограничения БД
| Правило ТЗ | Где гарантируется |
|---|---|
| Одна активная личная предварительная запись (4.1) | уникальный индекс `UX_Tickets_OneActivePersonalBooking` |
| Не более одной личной записи в день; самоотмена лимит не восстанавливает, отмена подразделением — восстанавливает (4.1) | `UX_Tickets_DailyBookingLimit` + `Tickets.CountsTowardDailyLimit` |
| Нельзя держать два живых талона одной локации (4.1) | `UX_Tickets_OneActiveLivePerDept` |
| Староста: групповые/срочные записи вне личных лимитов (5) | `IsGroup` / `IsUrgent` исключены из предикатов индексов |
| Последнее место получает один (9.3) | `usp_BookSlot`: блокировка строки слота `UPDLOCK, HOLDLOCK` |
| Повторный запрос не создаёт дубль (9.3) | `Tickets.IdempotencyKey` + `UX_Tickets_Idempotency` |
| Репутация 0–100; повторная обработка не начисляет дважды (4.3, 4.4) | `CK_Users_Reputation`, `UX_RepChanges_TicketAuto` |
| Ручные правки — только с причиной, журнал «кто/когда/причина/было/стало» (4.4) | `CK_RepChanges_Manual`, `AuditLogs`, триггер запрещает UPDATE/DELETE |
| Уведомления без дублей, при переносе пересчитываются (6, 9.3) | `Notifications.DedupKey`, `usp_ScheduleReminders` |
| Токен привязки Telegram одноразовый, с сроком (9.2) | `TelegramLinks.LinkCode` + `CodeExpiresAt`, уникальные индексы |
| Талон принадлежит услуге своего подразделения | составные FK `Tickets → Services(Id, DepartmentId)` и `→ TimeSlots(Id, ServiceId)` |

## Что изменено относительно ER-диаграммы команды (`uml/db_uml`)
Все 11 исходных таблиц сохранены с теми же именами и связями. Добавлено (стоит обновить диаграмму):
- **Users** `+StudyGroup, IsActive, CreatedAt`, проверка сочетания Role/Category.
- **Services** `+Code, Description, SlotMinutes, DefaultCapacity, LiveWaitMinutes, IsMandatory, IsIssuingPaused`.
- **TimeSlots** `+StaffUserId, Location, Title, IsCancelled, CancelReason` — без `StaffUserId` нельзя выбрать преподавателя (экран 4 в Figma), без `Location` — «Корпус 1, каб. 204» (экран 5).
- **Tickets** `+DepartmentId, QueueDate, IsGroup, IsUrgent, GroupName, AffectedCount, Topic, UrgentReason, ReviewState, StaffComment, CountsTowardDailyLimit, VisitedLate, LateCancelAccepted, IdempotencyKey, ProcessedByUserId, CalledAt/StartedAt/FinishedAt, RescheduleCount, RowVer`.
- **TelegramLinks** `TelegramId` стал nullable (код выдаётся до привязки).
- **Notifications** `+Message, Status, Attempts, IsRead, DedupKey`; **SupportRequests** `+AssignedToUserId, EscalatedToAdmin, UpdatedAt, ClosedAt`; **ReputationChanges** `+Source, ChangedByUserId`; **UserRestrictions** `+Type, CreatedByUserId, Revoked*`.
- **Новые таблицы:** `ServiceAccess` (услуги по категориям), `StaffAssignments` (ответственные за подразделения/услуги, п. 3.1), `TicketCounters` (нумерация талонов по дням), `PolicySettings` (30 мин, 10 мин, +10/−10/−20, порог неявок и т.д.).

## Допущения и вопросы к команде
1. **Расхождение ТЗ и `docs/bot.docx`:** в боте «не более 1 активной записи в подразделение в день», в ТЗ — одна в день по всем подразделениям. Реализовано по ТЗ.
2. **Срок переноса записи** в ТЗ не задан — взято 30 минут (`RescheduleCutoffMinutes`).
3. **Критический уровень (0–19)**: ограничение создаётся только по правилу «3 неявки за 30 дней → 24 ч». При <20 баллов `fn_BookingHorizonDays` возвращает 0 (запись закрыта, кроме обязательных услуг). Восстановление до 20 после окончания ограничения — задача фонового сервиса сервера.
4. **Статус «Скоро приём»** хранится в БД, но переключает его фоновый сервис (порог в ТЗ не указан, предлагаю 1 час).
5. Время — локальное `datetime2` (`SYSDATETIME()`), один часовой пояс колледжа.
6. `IsMandatory = 1` (столовая, раздевалка, автобус, пересдача) обходит ограничения и горизонт записи (п. 4.4); дневной лимит остаётся, исключения оформляет сотрудник/админ с `CountsTowardDailyLimit = 0`.
7. Пароли в seed — заглушка `!`; хеши создаёт сервер.

## Что остаётся на ASP.NET Core
Проверка ролей и прав на каждый запрос; фоновый сервис (рассылка `Notifications` со статусом `Pending` и `SendAt <= now`, статус «Скоро приём», восстановление репутации до 20, закрытие просроченных живых талонов); генерация/проверка кода привязки Telegram; CRUD слотов, групповых/срочных обращений и техподдержки; хеширование паролей.
