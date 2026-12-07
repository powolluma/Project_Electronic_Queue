using Microsoft.EntityFrameworkCore;

namespace QPass.Server;

// Вывод ошибки с текстом для пользователя
public class ApiException : Exception
{
    // Status - HTTP-код ответа
    public int Status { get; }
    public ApiException(string message, int status = 400) : base(message) { Status = status; }
}

// Helpers - набор общих функций, которые нужны  эндпоинтам
public static class Helpers
{
    // Статусы активных талонов
    public static readonly string[] ActiveStatuses = { "Waiting", "Soon", "Called", "InProgress", "CancelRequested" };

    // Горизонт записи по репутации
    public static int HorizonDays(int rep) => rep >= 80 ? 14 : rep >= 50 ? 7 : rep >= 20 ? 3 : 0;

    // Словесный уровень репутации для показа в профиле
    public static string Level(int rep) => rep >= 80 ? "Высокий" : rep >= 50 ? "Стандартный" : rep >= 20 ? "Низкий" : "Критический";
    public static async Task<int> PolicyAsync(QueueDb db, string name, int fallback)
    {
        var rows = await db.Database
            .SqlQuery<int>($"SELECT dbo.fn_PolicyInt({name}, {fallback}) AS Value")
            .ToListAsync();
        return rows.FirstOrDefault();
    }

    // Превращает пользователя из базы в безопасный для отправки UserDto
    public static async Task<UserDto> ToUserDtoAsync(QueueDb db, User u)
    {
        string? dept = null;
        if (u.DepartmentId != null)
            dept = await db.Departments.Where(d => d.Id == u.DepartmentId).Select(d => d.Name).FirstOrDefaultAsync();
        return new UserDto(u.Id, u.Login, u.FullName, u.Role, u.Category, dept, u.StudyGroup, u.Reputation);
    }

    // Перегрузки ToDto
    public static ServiceDto ToDto(Service s) =>
        new(s.Id, s.DepartmentId, s.Name, s.Code, s.QueueMode, s.IsMandatory);
    public static DepartmentDto ToDto(Department d) => new(d.Id, d.Name, d.Location);

    // Фамилии преподавателей/ответственных по слотам
    public static async Task<Dictionary<int, string>> StaffNamesAsync(QueueDb db, IEnumerable<int?> staffIds)
    {
        var ids = staffIds.Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
        return await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
    }

    // Список талонов - DTO
    public static async Task<List<TicketDto>> ToTicketDtosAsync(QueueDb db, List<Ticket> tickets)
    {
        var slotIds = tickets.Where(t => t.TimeSlotId != null).Select(t => t.TimeSlotId!.Value).Distinct().ToList();
        var slots = await db.TimeSlots.Where(s => slotIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        var staff = await StaffNamesAsync(db, slots.Values.Select(s => s.StaffUserId));

        var serviceIds = tickets.Select(t => t.ServiceId).Distinct().ToList();
        var services = await db.Services.Where(s => serviceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        var deptIds = services.Values.Select(s => s.DepartmentId).Distinct().ToList();
        var depts = await db.Departments.Where(d => deptIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id);

        var cancelFree = await PolicyAsync(db, "CancelFreeMinutes", 30);
        var now = DateTime.Now;
        var result = new List<TicketDto>();

        // Для каждого талона готовый TicketDto
        foreach (var t in tickets)
        {
            SlotDto? slotDto = null;
            var needsReason = false;
            if (t.TimeSlotId != null && slots.TryGetValue(t.TimeSlotId.Value, out var s))
            {
                staff.TryGetValue(s.StaffUserId ?? 0, out var staffName);
                slotDto = new SlotDto(s.Id, s.ServiceId, s.StartAt, s.EndAt, s.Capacity, s.Location, s.Title, staffName, null);
                // Поздняя отмена записи - причину
                needsReason = t.Kind == "Booking" && (s.StartAt - now).TotalMinutes < cancelFree;
            }

            // Позиция в живой очереди
            int? position = null;
            if (t.Kind == "Live" && t.Status == "Waiting")
            {
                var today = DateTime.Today;
                position = await db.Tickets.CountAsync(x =>
                    x.Kind == "Live" && x.ServiceId == t.ServiceId && x.Status == "Waiting"
                    && x.CreatedAt >= today && (x.CreatedAt < t.CreatedAt || (x.CreatedAt == t.CreatedAt && x.Id <= t.Id)));
            }

            var svc = services[t.ServiceId];
            result.Add(new TicketDto(t.Id, t.Number, t.Kind, t.Status, t.CreatedAt, t.CancelReason,
                                     t.TimeSlotId, slotDto, ToDto(svc), ToDto(depts[svc.DepartmentId]),
                                     position, needsReason));
        }
        return result;
    }

    // Уведомление тому, кто ведёт слот
    public static async Task NotifySlotOwnerAsync(QueueDb db, int ticketId, string type, string verb, string key)
    {
        try
        {
            var t = await db.Tickets.FirstOrDefaultAsync(x => x.Id == ticketId);
            if (t?.TimeSlotId == null) return;                       // живой талон: слота и преподавателя нет

            var slot = await db.TimeSlots.FirstOrDefaultAsync(s => s.Id == t.TimeSlotId);
            if (slot?.StaffUserId == null || slot.StaffUserId == t.UserId) return;

            var student = await db.Users.FirstOrDefaultAsync(u => u.Id == t.UserId);
            var service = await db.Services.FirstOrDefaultAsync(s => s.Id == t.ServiceId);
            var text = $"{student?.FullName} {verb}: {service?.Name}, {Fmt.Dt(slot.StartAt)} ({t.Number}).";
            var owner = slot.StaffUserId.Value;

            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_Notify @UserId = {owner}, @Type = {type}, @DedupKey = {key}, @TicketId = {ticketId}, @Message = {text}");
        }
        catch
        {

        }
    }

    // Поиск и вывод талона по айди
    public static async Task<TicketDto> TicketByIdAsync(QueueDb db, int id)
    {
        var t = await db.Tickets.FirstOrDefaultAsync(x => x.Id == id)
                ?? throw new ApiException("Талон не найден.", 404);
        return (await ToTicketDtosAsync(db, new List<Ticket> { t }))[0];
    }
}
