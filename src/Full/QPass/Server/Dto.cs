namespace QPass.Server;

// Объекты, которые сервер отдает клиентам в JSON
// record - это короткая запись простого контейнера для данных

// Форма JSON-сообщения между клиентом и сервером:
// Request - то что присылают
// Dto - то что отправляем обратно


// --- Запросы  ---
// Вход
public record LoginRequest(string Login, string Password);

// Выбранный слот
public record SlotRequest(int SlotId);

// Услуга на которую берем  талон.
public record LiveRequest(int ServiceId);

// Причина отмены
public record CancelRequest(string? Reason);

// Новое обращение в техподдержку
public record SupportCreateRequest(string Category, string Description);

// Код привязки телеги
public record LinkRequest(string Code);

// Тестовая команда
public record FinishRequest(string Outcome);

// --- Ответы ---
// Профиль пользователя
public record UserDto(int Id, string Login, string FullName, string Role, string Category,
                      string? Department, string? StudyGroup, int Reputation);

// Подразделение: номер, название, расположение
public record DepartmentDto(int Id, string Name, string? Location);
// Услуга
public record ServiceDto(int Id, int DepartmentId, string Name, string Code, string Mode, bool Mandatory);

// Слот - время приема
public record SlotDto(int Id, int ServiceId, DateTime Start, DateTime End, int Capacity,
                      string? Location, string? Title, string? Staff, int? Free);

// Талон со всеми нужными данными
public record TicketDto(int Id, string Number, string Kind, string Status, DateTime CreatedAt,
                        string? CancelReason, int? SlotId, SlotDto? Slot,
                        ServiceDto Service, DepartmentDto Department,
                        int? Position, bool NeedsReason);

// Уведомление для отправки в телегу
public record BotNotificationDto(int Id, long TelegramId, string Text);

// Обращение в техподдержку с ответом
public record SupportDto(int Id, string Category, string Description, string Status,
                         string? Response, DateTime CreatedAt);

// ---------- Экран Обзор/Главная----------
// Плитка с числом
public record OverviewTile(string Value, string Label);

// Строка в блоке
public record OverviewRow(string Label, string Value);

// Блок с заголовком и строками
public record OverviewPanel(string Title, List<OverviewRow> Rows);

// Таблица Ближайшие записи
public record OverviewTable(string Title, List<string> Columns, List<List<string>> Rows);

// Кнопка быстрого действия
public record OverviewAction(string Title, string Tab);

// Весь экран Layout: cards, dashboard, таблица и боковые блоки
public record OverviewDto(string Title, string Subtitle, string Layout, List<OverviewTile> Tiles,
                          OverviewTable? Table, List<OverviewPanel> Panels, List<OverviewAction> Actions);
