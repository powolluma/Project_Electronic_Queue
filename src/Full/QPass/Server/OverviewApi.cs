using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace QPass.Server;

// Экран "Обзор" (у сотрудников — "Главная"): один адрес /api/overview для всех ролей.
// Сервер смотрит, кто спрашивает, и собирает нужную витрину (OverviewDto, см. Dto.cs):
//   студент и староста — ближайшая запись и репутация;
//   техподдержка       — счётчики и последние обращения;
//   преподаватель, сотрудники подразделений и администратор — плитки, ближайшие записи и быстрые действия.
// MapGet / MapPost и параметры лямбды объяснены в начале StaffApi.cs.
public static class OverviewApi
{
    public static void Map(RouteGroupBuilder grp)
    {
        grp.MapGet("/overview", async (HttpContext http, QueueDb db) =>
        {
            var me = Access.Me(http);
            if (me.Role == "Student") return await StudentAsync(db, me);
            if (me.Category == "SysAdmin") return await SupportAsync(db, me);
            return await StaffAsync(db, me);
        });
    }

    // ---------- Студент и староста ----------
    private static async Task<OverviewDto> StudentAsync(QueueDb db, User me)
    {
        // Берём активные талоны и выбираем ближайший по времени (живой талон без времени идёт в конец)
        var active = await db.Tickets.Where(t => t.UserId == me.Id && Helpers.ActiveStatuses.Contains(t.Status)).ToListAsync();
        var dtos = await Helpers.ToTicketDtosAsync(db, active);
        var next = dtos.OrderBy(d => d.Slot?.Start ?? DateTime.MaxValue).FirstOrDefault();

        var nextRows = new List<OverviewRow>();
        if (next == null)
            nextRows.Add(new OverviewRow("У вас пока нет записей", ""));
        else
        {
            nextRows.Add(new OverviewRow($"{next.Number} · {next.Service.Name}", Fmt.Status(next.Status)));
            nextRows.Add(new OverviewRow(next.Slot != null ? Fmt.Dt(next.Slot.Start) : "Живая очередь", ""));
        }

        var horizon = Helpers.HorizonDays(me.Reputation);
        var repRows = new List<OverviewRow>
        {
            new("Репутация", $"{me.Reputation} / 100"),
            new("Уровень", Helpers.Level(me.Reputation)),
            new("Бронирование", horizon > 0 ? $"на {horizon} дн. вперёд" : "закрыто"),
        };

        return new OverviewDto("Обзор",
            "Здесь можно посмотреть актуальные записи, историю записей, проверить талон и ознакомиться с правилами.",
            "cards", new(), null,
            new() { new("Ближайшая запись", nextRows), new("Ваша репутация", repRows) },
            new() { new("Записаться", "book"), new("История записей", "my-bookings"), new("Правила", "rules") });
    }

    // ---------- Техподдержка ----------
    private static async Task<OverviewDto> SupportAsync(QueueDb db, User me)
    {
        var all = await db.SupportRequests.ToListAsync();
        var tiles = new List<OverviewTile>
        {
            new(all.Count(r => r.Status == "New").ToString(), "Новых обращений"),
            new(all.Count(r => r.Status == "InProgress").ToString(), "В работе"),
            new(all.Count(r => r.Status == "Closed").ToString(), "Закрыто"),
            new(all.Count(r => r.EscalatedToAdmin).ToString(), "Передано администратору"),
        };

        var last = all.OrderByDescending(r => r.CreatedAt).Take(5).ToList();
        var names = await Access.UserNamesAsync(db, last.Select(r => r.UserId));
        var rows = last.Select(r => new List<string>
        {
            $"{r.CreatedAt:dd.MM HH:mm}", names.GetValueOrDefault(r.UserId, ""),
            Fmt.SupportCategory(r.Category), Fmt.SupportStatus(r.Status),
        }).ToList();

        return new OverviewDto($"Добро пожаловать, {FirstNames(me.FullName)}!", "Панель техподдержки", "dashboard", tiles,
            new OverviewTable("Последние обращения", new() { "Время", "Пользователь", "Категория", "Статус" }, rows),
            new(),
            new() { new("Обращения", "support-inbox"), new("Проверка записей", "booking-check"), new("Журнал действий", "audit") });
    }

    // ---------- Преподаватель, сотрудники подразделений, администратор ----------
    private static async Task<OverviewDto> StaffAsync(QueueDb db, User me)
    {
        // Какими услугами управляет человек (администратору доступны все). См. Access.ScopeServicesAsync.
        var scope = await Access.ScopeServicesAsync(db, me);
        IQueryable<Ticket> q = db.Tickets.Where(t => scope.Contains(t.ServiceId));

        // Преподаватель видит только записи на свои слоты
        if (me.Category == "Teacher")
        {
            var mySlots = db.TimeSlots.Where(s => s.StaffUserId == me.Id).Select(s => s.Id);
            q = q.Where(t => t.TimeSlotId != null && mySlots.Contains(t.TimeSlotId.Value));
        }

        // Границы "сегодня" и "эта неделя" (с понедельника)
        var today = DateTime.Today;
        var weekStart = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var weekEnd = weekStart.AddDays(7);

        var active = await q.CountAsync(t => Helpers.ActiveStatuses.Contains(t.Status));
        var weekAll = await q.CountAsync(t => t.QueueDate >= weekStart && t.QueueDate < weekEnd);
        var weekDone = await q.CountAsync(t => t.Status == "Completed" && t.QueueDate >= weekStart && t.QueueDate < weekEnd);
        var weekNoShow = await q.CountAsync(t => t.Status == "NoShow" && t.QueueDate >= weekStart && t.QueueDate < weekEnd);
        var todayAll = await q.CountAsync(t => t.QueueDate == today);
        var todayDone = await q.CountAsync(t => t.Status == "Completed" && t.QueueDate == today);
        var todayNoShow = await q.CountAsync(t => t.Status == "NoShow" && t.QueueDate == today);

        var isAdmin = me.Role == "Admin";
        var tiles = isAdmin
            ? new List<OverviewTile>
            {
                new((await db.Users.CountAsync(u => u.IsActive)).ToString(), "Пользователи"),
                new(active.ToString(), "Активные записи"),
                new(todayDone.ToString(), "Студентов посетили"),
                new(todayNoShow.ToString(), "Неявки"),
            }
            : new List<OverviewTile>
            {
                new(active.ToString(), "Активных записей"),
                new(weekAll.ToString(), "Записей на этой неделе"),
                new(weekDone.ToString(), "Студентов посетили"),
                new(weekNoShow.ToString(), "Неявки"),
            };

        // Ближайшие записи по времени слота; если до них не набралось 5 штук — добавляем ожидающих в живой очереди
        var now = DateTime.Now;
        var upcoming = await (from t in q
                              join s in db.TimeSlots on t.TimeSlotId equals (int?)s.Id
                              where s.StartAt >= now && Helpers.ActiveStatuses.Contains(t.Status)
                              orderby s.StartAt
                              select new { t, s }).Take(5).ToListAsync();
        var live = upcoming.Count >= 5
            ? new List<Ticket>()
            : await q.Where(t => t.Kind == "Live" && t.Status == "Waiting" && t.QueueDate == today)
                     .OrderBy(t => t.CreatedAt).Take(5 - upcoming.Count).ToListAsync();

        var userIds = upcoming.Select(x => x.t.UserId).Concat(live.Select(t => t.UserId));
        var users = await Access.UserNamesAsync(db, userIds);
        var services = await db.Services.ToDictionaryAsync(s => s.Id, s => s.Name);

        var rows = upcoming.Select(x => new List<string>
        {
            $"{x.s.StartAt:dd.MM HH:mm}", users.GetValueOrDefault(x.t.UserId, ""), services[x.t.ServiceId], Fmt.Status(x.t.Status),
        }).ToList();
        rows.AddRange(live.Select(t => new List<string>
        {
            $"{t.CreatedAt:HH:mm}", users.GetValueOrDefault(t.UserId, ""), services[t.ServiceId], Fmt.Status(t.Status),
        }));

        // Боковые блоки
        var panels = new List<OverviewPanel>();
        if (isAdmin)
        {
            // Доля талонов по услугам (топ-5)
            var counts = await db.Tickets.GroupBy(t => t.ServiceId)
                .Select(x => new { ServiceId = x.Key, N = x.Count() }).ToListAsync();
            var total = counts.Sum(c => c.N);
            var statRows = counts.OrderByDescending(c => c.N).Take(5)
                .Select(c => new OverviewRow(services.GetValueOrDefault(c.ServiceId, "—"), $"{Math.Round(100.0 * c.N / total)}%"))
                .ToList();
            panels.Add(new OverviewPanel("Статистика по услугам", statRows));
        }
        else
        {
            var date = today.ToString("d MMMM", new CultureInfo("ru-RU"));
            panels.Add(new OverviewPanel($"Сегодня, {date}", new()
            {
                new("Записей:", todayAll.ToString()),
                new("Посещений:", todayDone.ToString()),
                new("Неявок:", todayNoShow.ToString()),
            }));
        }

        var title = isAdmin ? "Добро пожаловать, Администратор!" : $"Добро пожаловать, {FirstNames(me.FullName)}!";
        var subtitle = isAdmin ? "Панель управления системой электронной очереди"
            : me.Category == "Teacher" ? "Панель преподавателя" : "Панель сотрудника";

        return new OverviewDto(title, subtitle, "dashboard", tiles,
            new OverviewTable("Ближайшие записи", new() { "Время", "Посетитель", "Услуга", "Статус" }, rows),
            panels, ActionsFor(me));
    }

    // Кнопки "Быстрые действия": у каждой категории свои (Tab — ключ вкладки из MenuCatalog.cs на клиенте)
    private static List<OverviewAction> ActionsFor(User me)
    {
        if (me.Role == "Admin")
            return new() { new("Добавить пользователя", "admin-users"), new("Управление расписанием", "admin-schedules"),
                           new("Назначить роль", "admin-roles"), new("Просмотр действий", "admin-audit") };
        return me.Category switch
        {
            "Teacher" => new() { new("Добавить слот", "slots"), new("Открыть расписание", "timetable") },
            "AdminStaff" or "CanteenStaff" => new() { new("Электронная очередь", "live-queue"), new("Управление очередью", "queue-control"),
                                                      new("Расписание и доступность", "availability") },
            "PoolStaff" => new() { new("Расписание сеансов", "pool-sessions"), new("Список записавшихся", "pool-visitors") },
            "BusDriver" => new() { new("Рейсы", "bus-trips"), new("Пассажиры", "bus-passengers") },
            "BusDispatcher" => new() { new("Рейсы", "bus-trips"), new("Пассажиры", "bus-passengers"), new("Управление расписанием", "bus-schedule") },
            _ => new(),
        };
    }

    // "Иванова Елена Сергеевна" -> "Елена Сергеевна" (без фамилии, как на макете); короткое имя оставляем как есть
    private static string FirstNames(string fullName)
    {
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3 ? string.Join(" ", parts.Skip(1)) : fullName;
    }
}
