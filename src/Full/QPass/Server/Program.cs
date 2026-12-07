using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using QPass.Server;

// Вызов сборки
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<QueueDb>(o => o.UseSqlServer(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddSingleton<Tokens>();

// Сборка приложения
var app = builder.Build();

// Чтение настроек из json
var botKey = app.Configuration["Bot:Key"] ?? "";
var devCommands = app.Configuration.GetValue<bool>("Dev:Commands");

// Проверка БД
DbSetup.EnsureDatabase(app.Configuration, app.Logger);
if (app.Configuration.GetValue<bool>("Dev:SeedPasswords"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<QueueDb>();
    await Seeding.SeedPasswordsAsync(db, app.Configuration["Dev:DefaultPassword"] ?? "123456", app.Logger);
}

// Обработчик ошибок
app.Use(async (ctx, next) =>
{
    try
    {
        await next();
    }
    // 50001 и 50018 - Ошибки процедуры: нету сводобных мест и тд
    catch (SqlException ex) when (ex.Number is >= 50001 and <= 50018)
    {
        await Fail(ctx, 400, ex.Message);
    }
    // 2601 и 2627 - сработал уникальный индекс
    catch (SqlException ex) when (ex.Number is 2601 or 2627)
    {

        await Fail(ctx, 400, "Операция уже выполнена или конфликтует с другой записью");
    }
    // ApiException - ошибка из Helpers.cs HTTP
    catch (ApiException ex)
    {
        await Fail(ctx, ex.Status, ex.Message);
    }
    // Остальные
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Ошибка при обработке {Path}", ctx.Request.Path);
        await Fail(ctx, 500, "Внутренняя ошибка сервера.");
    }
});

// Ставит HTTP-статус и отправляет JSON вида error:текст
static Task Fail(HttpContext ctx, int code, string message)
{
    ctx.Response.StatusCode = code;
    return ctx.Response.WriteAsJsonAsync(new { error = message });
}

// Определение запроса от бота
long? BotTelegramId(HttpContext http)
{
    var h = http.Request.Headers;
    if (botKey.Length == 0 || h["X-Bot-Key"].ToString() != botKey) return null;
    return long.TryParse(h["X-Telegram-Id"].ToString(), out var id) ? id : null;
}

// Группа адресов с общим началом
var api = app.MapGroup("/api");

// Проверка сервера видит ли базу
api.MapGet("/health", async (QueueDb db) => new { status = "ok", db = await db.Database.CanConnectAsync() });

// ---------- Уведомления в Telegram (для бота) ----------
bool IsBot(HttpContext http) => botKey.Length > 0 && http.Request.Headers["X-Bot-Key"].ToString() == botKey;

// Отправить неотправленные уведомления Telegram
api.MapGet("/bot/notifications", async (HttpContext http, QueueDb db) =>
{
    if (!IsBot(http)) return Results.Json(new { error = "Нет доступа." }, statusCode: 403);
    var now = DateTime.Now;

    // Соединяем уведомления с привязками телеги
    var items = await (from n in db.Notifications
                       join l in db.TelegramLinks on n.UserId equals l.UserId
                       where n.Channel == "Telegram" && n.Status == "Pending" && n.SendAt <= now && l.TelegramId != null
                       orderby n.Id
                       select new { n, TelegramId = l.TelegramId!.Value }).Take(50).ToListAsync();

    // Номера талонов для тексто
    var ticketIds = items.Where(x => x.n.TicketId != null).Select(x => x.n.TicketId!.Value).ToList();
    var numbers = await db.Tickets.Where(t => ticketIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Number);

    var list = items.Select(x =>
    {
        numbers.TryGetValue(x.n.TicketId ?? 0, out var num);
        // Если есть готовый тип текста
        var text = x.n.Message ?? x.n.Type switch
        {
            "BookingConfirmed" => $"Запись {num} подтверждена.",
            "Reminder24h" => $"Напоминание: приём {num} через сутки.",
            "Reminder1h" => $"Напоминание: приём {num} через час.",
            "Called" => $"Вас вызывают: {num}.",
            "Cancelled" => $"Запись {num} отменена.",
            "Rescheduled" => $"Запись {num} перенесена.",
            "ReputationChanged" => "Изменилась ваша репутация.",
            "RestrictionApplied" => "На запись наложено ограничение.",
            "SupportReply" => "Получен ответ техподдержки.",
            _ => x.n.Type,
        };
        return new BotNotificationDto(x.n.Id, x.TelegramId, text);
    }).ToList();
    return Results.Ok(list);
});

// Бот сообщает результат
// true — отправлено
// false — не вышло
api.MapPost("/bot/notifications/{id:int}/done", async (int id, bool ok, HttpContext http, QueueDb db) =>
{
    if (!IsBot(http)) return Results.Json(new { error = "Нет доступа." }, statusCode: 403);
    var status = ok ? "Sent" : "Failed";
    await db.Database.ExecuteSqlInterpolatedAsync(
        $"UPDATE dbo.Notifications SET Status = {status}, SentAt = SYSDATETIME(), Attempts = Attempts + 1 WHERE Id = {id} AND Channel = N'Telegram'");
    return Results.Ok(new { ok = true });
});

// Вход в приложение
api.MapPost("/auth/login", async (LoginRequest req, QueueDb db, Tokens tokens) =>
{
    var user = await db.Users.FirstOrDefaultAsync(u => u.Login == req.Login && u.IsActive);
    if (user == null || !PasswordHasher.Verify(req.Password, user.PasswordHash))
        throw new ApiException("Неверный логин или пароль.", 401);

    var dto = await Helpers.ToUserDtoAsync(db, user);
    return new { token = tokens.Create(user.Id), user = dto };
});

// Каталог подразделений и услуг
api.MapGet("/catalog", async (QueueDb db) =>
{
    var services = await db.Services.Where(s => s.IsActive).OrderBy(s => s.Id).ToListAsync();
    var deptIds = services.Select(s => s.DepartmentId).Distinct().ToList();
    var depts = await db.Departments.Where(d => d.IsActive && deptIds.Contains(d.Id)).OrderBy(d => d.Id).ToListAsync();
    return new
    {
        departments = depts.Select(Helpers.ToDto),
        services = services.Select(Helpers.ToDto),
    };
});

// Один слот - время приема
api.MapGet("/slots/{id:int}", async (int id, QueueDb db) =>
{
    var s = await db.SlotViews.FirstOrDefaultAsync(x => x.TimeSlotId == id)
            ?? throw new ApiException("Слот не найден.", 404);
    var staff = await Helpers.StaffNamesAsync(db, new[] { s.StaffUserId });
    staff.TryGetValue(s.StaffUserId ?? 0, out var name);
    return new SlotDto(s.TimeSlotId, s.ServiceId, s.StartAt, s.EndAt, s.Capacity, s.Location, s.Title, name, s.FreePlaces);
});

// Привязка телеги
api.MapPost("/telegram/link", async (LinkRequest req, HttpContext http, QueueDb db) =>
{
    var tg = BotTelegramId(http) ?? throw new ApiException("Нет доступа.", 401);
    var code = (req.Code ?? "").Trim();
    var now = DateTime.Now;

    var link = await db.TelegramLinks.FirstOrDefaultAsync(l =>
        l.LinkCode == code && l.CodeExpiresAt > now && l.TelegramId == null);
    if (link == null)
        throw new ApiException("Код неверный или срок его действия истёк.", 404);

    if (await db.TelegramLinks.AnyAsync(l => l.TelegramId == tg))
        throw new ApiException("Этот Telegram уже привязан к другому аккаунту.");

    link.TelegramId = tg;
    link.LinkedAt = now;
    link.LinkCode = null;
    link.CodeExpiresAt = null;
    await db.SaveChangesAsync();

    var user = await db.Users.FirstAsync(u => u.Id == link.UserId);
    return await Helpers.ToUserDtoAsync(db, user);
});

// Проверка пользователя по роли
var secured = api.MapGroup("").AddEndpointFilter(async (EndpointFilterInvocationContext ctx, EndpointFilterDelegate next) =>
{
    var http = ctx.HttpContext;
    var db = http.RequestServices.GetRequiredService<QueueDb>();
    var tokens = http.RequestServices.GetRequiredService<Tokens>();
    User? me = null;

    var auth = http.Request.Headers.Authorization.ToString();
    if (auth.StartsWith("Bearer "))
    {
        var userId = tokens.Find(auth["Bearer ".Length..].Trim());
        if (userId != null)
            me = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.IsActive);
    }
    else if (BotTelegramId(http) is long tg)
    {
        me = await (from l in db.TelegramLinks
                    join u in db.Users on l.UserId equals u.Id
                    where l.TelegramId == tg && u.IsActive
                    select u).FirstOrDefaultAsync();
    }

    if (me == null)
        return Results.Json(new { error = "Требуется вход." }, statusCode: 401);

    http.Items["me"] = me;
    return await next(ctx);
});

// Достать из запроса текущего пользователя
User Me(HttpContext http) => (User)http.Items["me"]!;

// Профиль текущего пользователя
secured.MapGet("/me", async (HttpContext http, QueueDb db) => await Helpers.ToUserDtoAsync(db, Me(http)));

// ---------- Репутация ----------
secured.MapGet("/reputation", async (HttpContext http, QueueDb db) =>
{
    var me = Me(http);
    var now = DateTime.Now;

    var restriction = await db.UserRestrictions
        .Where(r => r.UserId == me.Id && r.RevokedAt == null && r.StartAt <= now && r.EndAt > now)
        .OrderByDescending(r => r.EndAt)
        .FirstOrDefaultAsync();

    var history = await db.ReputationChanges
        .Where(c => c.UserId == me.Id)
        .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
        .Take(5)
        .Select(c => new { at = c.CreatedAt, delta = c.Delta, reason = c.Reason })
        .ToListAsync();

    return new
    {
        value = me.Reputation,
        level = Helpers.Level(me.Reputation),
        horizon = Helpers.HorizonDays(me.Reputation),
        restriction = restriction == null ? null : $"до {restriction.EndAt:dd.MM HH:mm} — {restriction.Reason}",
        history,
    };
});

// ---------- Привязка телеги: код для приложения ----------
// Код привязки
secured.MapPost("/telegram/code", async (HttpContext http, QueueDb db) =>
{
    var me = Me(http);
    var link = await db.TelegramLinks.FirstOrDefaultAsync(l => l.UserId == me.Id);
    if (link?.TelegramId != null)
        throw new ApiException("Telegram уже привязан. Отвязать его можно в боте: «Помощь» → «Отвязать».");

    // Код
    var rnd = new Random();
    string code;
    do { code = rnd.Next(0, 1_000_000).ToString("D6"); }
    while (await db.TelegramLinks.AnyAsync(l => l.LinkCode == code));

    if (link == null)
    {
        link = new TelegramLink { UserId = me.Id };
        db.TelegramLinks.Add(link);
    }
    link.LinkCode = code;
    link.CodeExpiresAt = DateTime.Now.AddMinutes(10);
    await db.SaveChangesAsync();

    return new { code, expiresAt = link.CodeExpiresAt };
});

// Отвязка из телеги
secured.MapPost("/telegram/unlink", async (HttpContext http, QueueDb db) =>
{
    var me = Me(http);
    var link = await db.TelegramLinks.FirstOrDefaultAsync(l => l.UserId == me.Id);
    if (link != null)
    {
        link.TelegramId = null;
        link.LinkedAt = null;
        link.LinkCode = null;
        link.CodeExpiresAt = null;
        await db.SaveChangesAsync();
    }
    return new { ok = true };
});

// ---------- Свободное время ----------
secured.MapGet("/services/{id:int}/days", async (int id, HttpContext http, QueueDb db) =>
{
    var me = Me(http);
    var mandatory = await db.Services.Where(s => s.Id == id).Select(s => s.IsMandatory).FirstOrDefaultAsync();
    var now = DateTime.Now;
    var limit = mandatory ? DateTime.Today.AddYears(10) : DateTime.Today.AddDays(Helpers.HorizonDays(me.Reputation) + 1);

    var starts = await db.SlotViews
        .Where(v => v.ServiceId == id && !v.IsCancelled && v.FreePlaces > 0 && v.StartAt > now && v.StartAt < limit)
        .Select(v => v.StartAt)
        .ToListAsync();

    return starts.Select(d => d.Date).Distinct().OrderBy(d => d).Select(d => d.ToString("yyyy-MM-dd"));
});

// Свободные слоты на выбранный день
secured.MapGet("/services/{id:int}/slots", async (int id, string day, int? exclude, HttpContext http, QueueDb db) =>
{
    var me = Me(http);
    if (!DateTime.TryParse(day, out var date)) throw new ApiException("Неверная дата.");
    var mandatory = await db.Services.Where(s => s.Id == id).Select(s => s.IsMandatory).FirstOrDefaultAsync();
    if (!mandatory && date.Date > DateTime.Today.AddDays(Helpers.HorizonDays(me.Reputation)))
        return new List<SlotDto>();

    var dayStart = date.Date;
    var dayEnd = dayStart.AddDays(1);
    var now = DateTime.Now;

    var rows = await db.SlotViews
        .Where(v => v.ServiceId == id && !v.IsCancelled && v.FreePlaces > 0
                    && v.StartAt > now && v.StartAt >= dayStart && v.StartAt < dayEnd
                    && v.TimeSlotId != exclude)
        .OrderBy(v => v.StartAt)
        .ToListAsync();

    var staff = await Helpers.StaffNamesAsync(db, rows.Select(v => v.StaffUserId));
    return rows.Select(v =>
    {
        staff.TryGetValue(v.StaffUserId ?? 0, out var name);
        return new SlotDto(v.TimeSlotId, v.ServiceId, v.StartAt, v.EndAt, v.Capacity, v.Location, v.Title, name, v.FreePlaces);
    }).ToList();
});

// ---------- Талоны и записи ----------
// Запист на время
secured.MapPost("/tickets/book", async (SlotRequest req, HttpContext http, QueueDb db) =>
{
    var me = Me(http);
    var rows = await db.Database
        .SqlQuery<TicketResultRow>($"EXEC dbo.usp_BookSlot @UserId = {me.Id}, @TimeSlotId = {req.SlotId}")
        .ToListAsync();
    // Уведомление о записи преподователю или сотруднику
    await Helpers.NotifySlotOwnerAsync(db, rows[0].TicketId, "BookingConfirmed", "записался", $"StaffBooked:{rows[0].TicketId}");
    return await Helpers.TicketByIdAsync(db, rows[0].TicketId);
});

// Живой талон
secured.MapPost("/tickets/live", async (LiveRequest req, HttpContext http, QueueDb db) =>
{
    var me = Me(http);
    var rows = await db.Database
        .SqlQuery<TicketResultRow>($"EXEC dbo.usp_IssueLiveTicket @UserId = {me.Id}, @ServiceId = {req.ServiceId}")
        .ToListAsync();
    return await Helpers.TicketByIdAsync(db, rows[0].TicketId);
});

// Мои активные талоны
secured.MapGet("/tickets/active", async (HttpContext http, QueueDb db) =>
{
    var me = Me(http);
    var items = await db.Tickets
        .Where(t => t.UserId == me.Id && Helpers.ActiveStatuses.Contains(t.Status))
        .OrderBy(t => t.CreatedAt)
        .ToListAsync();
    return await Helpers.ToTicketDtosAsync(db, items);
});

// История
secured.MapGet("/tickets/history", async (HttpContext http, QueueDb db) =>
{
    var me = Me(http);
    var items = await db.Tickets
        .Where(t => t.UserId == me.Id && !Helpers.ActiveStatuses.Contains(t.Status))
        .OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id)
        .Take(5)
        .ToListAsync();
    return await Helpers.ToTicketDtosAsync(db, items);
});

// Один талон по номеру
secured.MapGet("/tickets/{id:int}", async (int id, HttpContext http, QueueDb db) =>
{
    var me = Me(http);
    var dto = await Helpers.TicketByIdAsync(db, id);
    // Чужой талон не показываем
    if (!await db.Tickets.AnyAsync(t => t.Id == id && t.UserId == me.Id))
        throw new ApiException("Талон не найден.", 404);
    return dto;
});

// Отмена талона
secured.MapPost("/tickets/{id:int}/cancel", async (int id, CancelRequest req, HttpContext http, QueueDb db) =>
{
    var me = Me(http);
    await db.Database
        .SqlQuery<TicketResultRow>($"EXEC dbo.usp_CancelTicket @TicketId = {id}, @UserId = {me.Id}, @Reason = {req.Reason}")
        .ToListAsync();
    // Сообщение об отмене слота
    await Helpers.NotifySlotOwnerAsync(db, id, "Cancelled", "отменил запись", $"StaffCancelled:{id}");
    return await Helpers.TicketByIdAsync(db, id);
});

// Перенос записи на другой слот
secured.MapPost("/tickets/{id:int}/reschedule", async (int id, SlotRequest req, HttpContext http, QueueDb db) =>
{
    var me = Me(http);
    await db.Database
        .SqlQuery<TicketResultRow>($"EXEC dbo.usp_RescheduleTicket @TicketId = {id}, @UserId = {me.Id}, @NewTimeSlotId = {req.SlotId}")
        .ToListAsync();
    await Helpers.NotifySlotOwnerAsync(db, id, "Rescheduled", "перенёс запись", $"StaffRescheduled:{id}:{req.SlotId}");
    return await Helpers.TicketByIdAsync(db, id);
});

// ---------- Техподдержка ----------
// Допустимые категории обращений
var supportCategories = new[] { "Reputation", "Booking", "Notifications", "Login", "Other" };

// Создание обращения в поддержку
secured.MapPost("/support", async (SupportCreateRequest req, HttpContext http, QueueDb db) =>
{
    var me = Me(http);
    var text = (req.Description ?? "").Trim();
    if (!supportCategories.Contains(req.Category)) throw new ApiException("Неизвестная категория обращения.");
    if (text.Length < 5) throw new ApiException("Опишите проблему подробнее (минимум 5 символов).");
    if (text.Length > 2000) text = text[..2000];

    var now = DateTime.Now;
    var r = new SupportRequest
    {
        UserId = me.Id, Category = req.Category, Description = text,
        Status = "New", CreatedAt = now, UpdatedAt = now,
    };
    db.SupportRequests.Add(r);
    await db.SaveChangesAsync();
    return new SupportDto(r.Id, r.Category, r.Description, r.Status, r.Response, r.CreatedAt);
});

// Мои обращения с ответами
secured.MapGet("/support", async (HttpContext http, QueueDb db) =>
{
    var me = Me(http);
    return await db.SupportRequests
        .Where(r => r.UserId == me.Id)
        .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
        .Take(10)
        .Select(r => new SupportDto(r.Id, r.Category, r.Description, r.Status, r.Response, r.CreatedAt))
        .ToListAsync();
});

// ---------- Экраны сотрудников, техподдержки и администратора ----------
// Подключение адресов из других файлов
StaffApi.Map(secured);
AdminApi.Map(secured);
// Экран Обзор/Главная для всех ролей
OverviewApi.Map(secured);

// ---------- Тестовые команды для демо ----------
if (devCommands)
{
    // Завершить приём или отметить неявку
    secured.MapPost("/dev/finish", async (FinishRequest req, HttpContext http, QueueDb db) =>
    {
        var me = Me(http);
        var t = await db.Tickets
            .Where(x => x.UserId == me.Id && x.Kind == "Booking" && !x.IsGroup && !x.IsUrgent
                        && Helpers.ActiveStatuses.Contains(x.Status))
            .FirstOrDefaultAsync();
        if (t == null) return new { message = "Нет активной личной записи." };

        var now = DateTime.Now;
        if (req.Outcome == "complete")
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.Tickets SET Status = N'Completed', FinishedAt = {now} WHERE Id = {t.Id}");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_ApplyReputation @UserId = {me.Id}, @Delta = 10, @Reason = N'Своевременное посещение', @TicketId = {t.Id}");
            return new { message = $"Приём {t.Number} завершён: +10 к репутации." };
        }

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE dbo.Tickets SET Status = N'NoShow', FinishedAt = {now} WHERE Id = {t.Id}");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"EXEC dbo.usp_ApplyReputation @UserId = {me.Id}, @Delta = -20, @Reason = N'Неявка без отмены записи', @TicketId = {t.Id}");
        return new { message = $"По записи {t.Number} отмечена неявка: −20 к репутации." };
    });

    // Удалить записи пользователя и вернуть репутацию 100
    secured.MapPost("/dev/reset", async (HttpContext http, QueueDb db) =>
    {
        var id = Me(http).Id;
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM dbo.Notifications WHERE UserId = {id}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM dbo.ReputationChanges WHERE UserId = {id}");
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.SupportRequests SET TicketId = NULL WHERE UserId = {id}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM dbo.Tickets WHERE UserId = {id}");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM dbo.UserRestrictions WHERE UserId = {id}");
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Users SET Reputation = 100 WHERE Id = {id}");
        await tx.CommitAsync();
        return new { ok = true };
    });
}

app.Logger.LogInformation("QPass.Server запущен. Проверка: http://localhost:5080/api/health");
app.Run();
