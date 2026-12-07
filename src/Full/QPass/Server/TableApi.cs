using Microsoft.EntityFrameworkCore;

namespace QPass.Server;

// Таблицы для экранов приложения
public static class Tbl
{
    // собрать одну строку таблицы
    public static Dictionary<string, string?> Row(int id, params (string Key, object? Value)[] cells)
    {
        var row = new Dictionary<string, string?> { ["id"] = id.ToString() };
        foreach (var (key, value) in cells)
            row[key] = value switch { null => "", bool b => b ? "Да" : "Нет", _ => value.ToString() };
        return row;
    }

    // собрать таблицу целиком
    public static object Make(IEnumerable<Dictionary<string, string?>> rows, params (string Key, string Title)[] columns) =>
        new { columns = columns.Select(c => new { key = c.Key, title = c.Title }).ToList(), rows = rows.ToList() };
}

// Форматирование для показа
public static class Fmt
{
    private static readonly string[] Weekdays = { "вс", "пн", "вт", "ср", "чт", "пт", "сб" };

    public static string Dt(DateTime d) => $"{d:dd.MM} ({Weekdays[(int)d.DayOfWeek]}) {d:HH:mm}";
    public static string Day(DateTime d) => $"{d:dd.MM.yyyy} ({Weekdays[(int)d.DayOfWeek]})";

    // Переводит тех статус в слова для таблицы
    public static string Status(string s) => s switch
    {
        "Waiting" => "Ожидает",
        "Soon" => "Скоро приём",
        "Called" => "Вызван",
        "InProgress" => "В процессе",
        "Completed" => "Завершена",
        "CancelledByUser" => "Отменена пользователем",
        "CancelledByDept" => "Отменена подразделением",
        "NoShow" => "Неявка",
        "CancelRequested" => "Запрошена отмена",
        _ => s,
    };

    public static string Review(string? s) => s switch
    {
        "Pending" => "На рассмотрении",
        "Scheduled" => "Назначено",
        "NeedInfo" => "Нужны данные",
        "Rejected" => "Отклонено",
        _ => "",
    };

    public static string SupportCategory(string s) => s switch
    {
        "Reputation" => "Репутация",
        "Booking" => "Запись",
        "Notifications" => "Уведомления",
        "Login" => "Вход / Telegram",
        _ => "Другое",
    };

    public static string SupportStatus(string s) => s switch { "New" => "Новое", "InProgress" => "В работе", _ => "Закрыто" };
}

// Разбор тела запроса
public static class Body
{
    public static string Str(Dictionary<string, string>? b, string key) =>
        b != null && b.TryGetValue(key, out var v) ? (v ?? "").Trim() : "";

    public static int Int(Dictionary<string, string>? b, string key) =>
        int.TryParse(Str(b, key), out var n) ? n : throw new ApiException("Проверьте заполнение полей формы.");

    public static int? IntOrNull(Dictionary<string, string>? b, string key) =>
        int.TryParse(Str(b, key), out var n) ? n : null;

    public static string Required(Dictionary<string, string>? b, string key) =>
        Str(b, key) is { Length: > 0 } s ? s : throw new ApiException("Заполните все поля формы.");
}

// проверки прав и общие запросы про доступ
public static class Access
{
    public static User Me(HttpContext http) => (User)http.Items["me"]!;

    // Сотрудники подразделений и администратор
    public static User RequireStaff(HttpContext http)
    {
        var me = Me(http);
        if (me.Role == "Admin" || (me.Role == "Staff" && me.Category != "SysAdmin")) return me;
        throw new ApiException("Нет доступа.", 403);
    }

    // Техподдержка и администратор
    public static User RequireSupport(HttpContext http)
    {
        var me = Me(http);
        if (me.Role == "Admin" || me.Category == "SysAdmin") return me;
        throw new ApiException("Нет доступа.", 403);
    }

    public static User RequireAdmin(HttpContext http)
    {
        var me = Me(http);
        if (me.Role == "Admin") return me;
        throw new ApiException("Нет доступа.", 403);
    }

    // Какие услуги видит сотрудник
    public static async Task<List<int>> ScopeServicesAsync(QueueDb db, User me)
    {
        if (me.Role == "Admin") return await db.Services.Select(s => s.Id).ToListAsync();

        var assignments = await db.StaffAssignments.Where(a => a.UserId == me.Id).ToListAsync();
        var deptIds = assignments.Where(a => a.ServiceId == null).Select(a => a.DepartmentId).ToList();
        var serviceIds = assignments.Where(a => a.ServiceId != null).Select(a => a.ServiceId!.Value).ToList();
        return await db.Services
            .Where(s => deptIds.Contains(s.DepartmentId) || serviceIds.Contains(s.Id))
            .Select(s => s.Id).ToListAsync();
    }

    // Талон, с которым работает сотрудник
    public static async Task<Ticket> ScopedTicketAsync(QueueDb db, User me, int id)
    {
        var t = await db.Tickets.FirstOrDefaultAsync(x => x.Id == id) ?? throw new ApiException("Талон не найден.", 404);
        var scope = await ScopeServicesAsync(db, me);
        if (!scope.Contains(t.ServiceId)) throw new ApiException("Этот талон относится к другому подразделению.", 403);
        return t;
    }

    // Словарь id-ФИО одним запросом.
    public static async Task<Dictionary<int, string>> UserNamesAsync(QueueDb db, IEnumerable<int> ids)
    {
        var list = ids.Distinct().ToList();
        return await db.Users.Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
    }

    // Запись в журнал действий
    public static Task AuditAsync(QueueDb db, int actorId, string action, string entity, int? entityId,
                                  string? oldValue, string? newValue, string? reason = null) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT dbo.AuditLogs (ActorUserId, Action, EntityName, EntityId, OldValue, NewValue, Reason) VALUES ({actorId}, {action}, {entity}, {entityId}, {oldValue}, {newValue}, {reason})");
}
