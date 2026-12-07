using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace QPass.Server;

// Экраны сотрудников, преподавателей, старосты, уведомления и списки выбора для форм
// Эндпоинты для сотрудников и старосты
public static class StaffApi
{
    // Статусы незавершенных талонов
    private static readonly string[] OpenStatuses = { "Waiting", "Soon", "Called", "InProgress", "CancelRequested" };

    // Вызов Map и регистрация всех адресов этого файла
    public static void Map(RouteGroupBuilder g)
    {
        // ---------- Списки для выпадающих полей форм ----------
        g.MapGet("/options/{name}", async (string name, HttpContext http, QueueDb db) =>
        {
            var me = Access.Me(http);
            var blank = new { id = "", title = "— не выбрано —" };

            switch (name)
            {
                case "departments":
                    return Results.Ok((await db.Departments.Where(d => d.IsActive).OrderBy(d => d.Name).ToListAsync())
                        .Select(d => new { id = d.Id.ToString(), title = d.Name }));

                case "staff-users":
                case "staff-users-blank":
                {
                    var users = await db.Users.Where(u => u.IsActive && u.Role == "Staff").OrderBy(u => u.FullName).ToListAsync();
                    var items = users.Select(u => new { id = u.Id.ToString(), title = $"{u.FullName} ({u.Login})" }).ToList();
                    if (name == "staff-users-blank") items.Insert(0, blank);
                    return Results.Ok(items);
                }

                case "users":
                    return Results.Ok((await db.Users.OrderBy(u => u.FullName).ToListAsync())
                        .Select(u => new { id = u.Id.ToString(), title = $"{u.FullName} ({u.Login})" }));

                case "services-or-all":
                case "services":
                case "live-services":
                {
                    // Старосте нужны все услуги, сотруднику - его, администратору - все
                    var q = db.Services.Where(s => s.IsActive);
                    if (me.Role == "Staff" && name != "services-or-all")
                    {
                        var scope = await Access.ScopeServicesAsync(db, me);
                        q = q.Where(s => scope.Contains(s.Id));
                    }
                    if (name == "live-services") q = q.Where(s => s.QueueMode != "Time");

                    var list = await q.OrderBy(s => s.DepartmentId).ThenBy(s => s.Name).ToListAsync();
                    var depts = await db.Departments.ToDictionaryAsync(d => d.Id, d => d.Name);
                    var items = list.Select(s => new { id = s.Id.ToString(), title = $"{depts[s.DepartmentId]} — {s.Name}" }).ToList();
                    if (name == "services-or-all") items.Insert(0, new { id = "", title = "Все услуги подразделения" });
                    return Results.Ok(items);
                }
            }
            return Results.Json(new { error = "Неизвестный список." }, statusCode: 404);
        });

        // ---------- Уведомления пользователя ----------
        g.MapGet("/notifications", async (HttpContext http, QueueDb db) =>
        {
            var me = Access.Me(http);
            var now = DateTime.Now;
            var items = await db.Notifications
                .Where(n => n.UserId == me.Id && n.Channel == "App" && n.SendAt <= now && n.Status != "Cancelled")
                .OrderByDescending(n => n.SendAt).ThenByDescending(n => n.Id)
                .Take(50).ToListAsync();

            var ticketIds = items.Where(n => n.TicketId != null).Select(n => n.TicketId!.Value).ToList();
            var numbers = await db.Tickets.Where(t => ticketIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Number);

            var rows = items.Select(n =>
            {
                numbers.TryGetValue(n.TicketId ?? 0, out var num);
                var text = n.Message ?? n.Type switch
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
                    "TelegramLinked" => "Telegram привязан.",
                    _ => n.Type,
                };
                return Tbl.Row(n.Id, ("time", Fmt.Dt(n.SendAt)), ("text", text), ("read", n.IsRead));
            });
            return Tbl.Make(rows, ("time", "Время"), ("text", "Уведомление"), ("read", "Прочитано"));
        });

        // Отметить одно уведомление прочитанным
        g.MapPost("/notifications/{id:int}/read", async (int id, HttpContext http, QueueDb db) =>
        {
            var me = Access.Me(http);
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Notifications SET IsRead = 1 WHERE Id = {id} AND UserId = {me.Id}");
            return new { ok = true };
        });

        // Отметить прочитанными все уведомления
        g.MapPost("/notifications/read-all", async (HttpContext http, QueueDb db) =>
        {
            var me = Access.Me(http);
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Notifications SET IsRead = 1 WHERE UserId = {me.Id} AND Channel = N'App'");
            return new { ok = true };
        });

        // Уведомление звуком о талоне
        g.MapGet("/notifications/alerts", async (HttpContext http, QueueDb db) =>
        {
            var me = Access.Me(http);
            var now = DateTime.Now;
            var types = new[] { "Reminder24h", "Reminder1h", "Called" };

            return await db.Notifications
                .Where(n => n.UserId == me.Id && n.Channel == "App" && !n.IsRead
                            && n.Status != "Cancelled" && n.SendAt <= now && types.Contains(n.Type))
                .OrderByDescending(n => n.Id)
                .Take(50)
                .Select(n => new { id = n.Id, type = n.Type })
                .ToListAsync();
        });

        // ---------- Групповые и срочные обращения старосты ----------
        g.MapGet("/requests/mine", async (bool urgent, HttpContext http, QueueDb db) =>
        {
            var me = Access.Me(http);
            var items = await db.Tickets
                .Where(t => t.UserId == me.Id && ((urgent && t.IsUrgent) || (!urgent && t.IsGroup)))
                .OrderByDescending(t => t.CreatedAt).Take(100).ToListAsync();
            var services = await db.Services.ToDictionaryAsync(s => s.Id, s => s.Name);

            var rows = items.Select(t => Tbl.Row(t.Id,
                ("number", t.Number), ("created", Fmt.Dt(t.CreatedAt)), ("service", services[t.ServiceId]),
                ("topic", urgent ? t.UrgentReason : t.Topic), ("count", t.AffectedCount),
                ("state", Fmt.Review(t.ReviewState)), ("comment", t.StaffComment)));
            return urgent
                ? Tbl.Make(rows, ("number", "Номер"), ("created", "Создана"), ("service", "Услуга"),
                           ("topic", "Причина"), ("state", "Решение"), ("comment", "Комментарий сотрудника"))
                : Tbl.Make(rows, ("number", "Номер"), ("created", "Создано"), ("service", "Услуга"),
                           ("topic", "Тема"), ("count", "Человек"), ("state", "Решение"), ("comment", "Комментарий сотрудника"));
        });

        // Создать групповое обращение
        g.MapPost("/requests/group", async (Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = RequireHeadman(http);
            var count = Body.Int(body, "count");
            if (count <= 0) throw new ApiException("Укажите количество человек.");
            var number = await CreateRequestAsync(db, me, Body.Int(body, "serviceId"), false, Body.Required(body, "topic"), count, null);
            return new { message = $"Групповое обращение {number} отправлено." };
        });

        // Создать срочное обращение
        g.MapPost("/requests/urgent", async (Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = RequireHeadman(http);
            var number = await CreateRequestAsync(db, me, Body.Int(body, "serviceId"), true, null, null, Body.Required(body, "reason"));
            return new { message = $"Срочная заявка {number} отправлена." };
        });

        // ---------- Сводка за сегодня ----------
        g.MapGet("/staff/summary", async (HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireStaff(http);
            var scope = await Access.ScopeServicesAsync(db, me);
            var today = DateTime.Today;
            var tickets = await db.Tickets.Where(t => scope.Contains(t.ServiceId) && t.QueueDate == today).ToListAsync();
            var services = await db.Services.Where(s => scope.Contains(s.Id)).OrderBy(s => s.DepartmentId).ToListAsync();

            var rows = services.Select(s =>
            {
                var list = tickets.Where(t => t.ServiceId == s.Id).ToList();
                return Tbl.Row(s.Id, ("service", s.Name), ("total", list.Count),
                    ("waiting", list.Count(t => t.Status is "Waiting" or "Soon")),
                    ("called", list.Count(t => t.Status is "Called" or "InProgress")),
                    ("done", list.Count(t => t.Status == "Completed")),
                    ("cancel", list.Count(t => t.Status is "CancelledByUser" or "CancelledByDept")),
                    ("noshow", list.Count(t => t.Status == "NoShow")));
            });
            return Tbl.Make(rows, ("service", "Услуга (сегодня)"), ("total", "Всего"), ("waiting", "Ожидают"),
                            ("called", "Идёт приём"), ("done", "Завершено"), ("cancel", "Отменено"), ("noshow", "Неявки"));
        });

        // ---------- Слоты (расписание) ----------
        // Список ближайших слотов сотрудника
        g.MapGet("/staff/slots", async (HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireStaff(http);
            var scope = await Access.ScopeServicesAsync(db, me);
            var fromDate = DateTime.Today;

            var q = db.SlotViews.Where(v => scope.Contains(v.ServiceId) && v.StartAt >= fromDate);
            if (me.Category == "Teacher") q = q.Where(v => v.StaffUserId == me.Id);
            var slots = await q.OrderBy(v => v.StartAt).Take(300).ToListAsync();

            var services = await db.Services.ToDictionaryAsync(s => s.Id, s => s.Name);
            var staff = await Helpers.StaffNamesAsync(db, slots.Select(v => v.StaffUserId));

            var rows = slots.Select(v =>
            {
                staff.TryGetValue(v.StaffUserId ?? 0, out var name);
                return Tbl.Row(v.TimeSlotId,
                    ("time", $"{Fmt.Day(v.StartAt)} {v.StartAt:HH:mm}–{v.EndAt:HH:mm}"),
                    ("service", services[v.ServiceId]), ("place", v.Location ?? v.Title), ("staff", name),
                    ("load", $"{v.Capacity - v.FreePlaces} из {v.Capacity}"),
                    ("state", v.IsCancelled ? "Отменён" : "Активен"));
            });
            return Tbl.Make(rows, ("time", "Время"), ("service", "Услуга"), ("place", "Место"),
                            ("staff", "Ведёт"), ("load", "Записано"), ("state", "Состояние"));
        });

        // Создать слот
        g.MapPost("/staff/slots", async (Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireStaff(http);
            var serviceId = Body.Int(body, "serviceId");
            var scope = await Access.ScopeServicesAsync(db, me);
            if (!scope.Contains(serviceId)) throw new ApiException("Эта услуга вам не назначена.", 403);

            if (!DateTime.TryParse(Body.Required(body, "date"), out var date) || !TimeSpan.TryParse(Body.Required(body, "time"), out var time))
                throw new ApiException("Проверьте дату и время (время в формате 10:30).");
            var minutes = Body.Int(body, "minutes");
            var capacity = Body.Int(body, "capacity");
            if (minutes <= 0 || capacity <= 0) throw new ApiException("Длительность и число мест должны быть больше нуля.");

            var start = date.Date + time;
            if (start <= DateTime.Now) throw new ApiException("Время слота должно быть в будущем.");

            var staffId = me.Role == "Admin" ? Body.IntOrNull(body, "staffId") : me.Id;

            db.TimeSlots.Add(new TimeSlot
            {
                ServiceId = serviceId, StaffUserId = staffId, StartAt = start, EndAt = start.AddMinutes(minutes),
                Capacity = capacity, Location = Body.Str(body, "location") is { Length: > 0 } l ? l : null,
                Title = Body.Str(body, "title") is { Length: > 0 } t ? t : null,
            });
            await db.SaveChangesAsync();
            return new { message = "Слот добавлен." };
        });

        // Отменить слот
        g.MapPost("/staff/slots/{id:int}/cancel", async (int id, Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireStaff(http);
            var reason = Body.Required(body, "text");
            var slot = await db.TimeSlots.FirstOrDefaultAsync(s => s.Id == id) ?? throw new ApiException("Слот не найден.", 404);
            var scope = await Access.ScopeServicesAsync(db, me);
            if (!scope.Contains(slot.ServiceId)) throw new ApiException("Этот слот относится к другому подразделению.", 403);
            if (slot.IsCancelled) throw new ApiException("Слот уже отменён.");

            var ticketIds = await db.Tickets
                .Where(t => t.TimeSlotId == id && t.Status != "Completed" && OpenStatuses.Contains(t.Status))
                .Select(t => t.Id).ToListAsync();
            foreach (var tid in ticketIds)
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"EXEC dbo.usp_CancelByDepartment @TicketId = {tid}, @StaffUserId = {me.Id}, @Reason = {reason}");

            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.TimeSlots SET IsCancelled = 1, CancelReason = {reason} WHERE Id = {id}");
            await Access.AuditAsync(db, me.Id, "Slot.Cancel", "TimeSlot", id, "Active", "Cancelled", reason);
            return new { message = $"Слот отменён. Отменено записей: {ticketIds.Count}." };
        });

        // ---------- записи на слоты ----------
        g.MapGet("/staff/visitors", async (HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireStaff(http);
            var scope = await Access.ScopeServicesAsync(db, me);
            var fromDate = DateTime.Today;

            var q = from t in db.Tickets
                    join s in db.TimeSlots on t.TimeSlotId equals (int?)s.Id
                    where scope.Contains(t.ServiceId) && s.StartAt >= fromDate
                    select new { t, s };
            if (me.Category == "Teacher") q = q.Where(x => x.s.StaffUserId == me.Id);
            var items = await q.OrderBy(x => x.s.StartAt).ThenBy(x => x.t.Id).Take(300).ToListAsync();

            var userIds = items.Select(x => x.t.UserId).Distinct().ToList();
            var users = await db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
            var services = await db.Services.ToDictionaryAsync(s => s.Id, s => s.Name);

            var rows = items.Select(x =>
            {
                var u = users[x.t.UserId];
                return Tbl.Row(x.t.Id, ("time", Fmt.Dt(x.s.StartAt)), ("service", services[x.t.ServiceId]),
                    ("number", x.t.Number), ("visitor", u.StudyGroup == null ? u.FullName : $"{u.FullName} ({u.StudyGroup})"),
                    ("status", Fmt.Status(x.t.Status)), ("reason", x.t.CancelReason));
            });
            return Tbl.Make(rows, ("time", "Время"), ("service", "Услуга"), ("number", "Номер"),
                            ("visitor", "Посетитель"), ("status", "Статус"), ("reason", "Причина отмены"));
        });

        // ---------- Живая очередь ----------
        g.MapGet("/staff/queue", async (bool? current, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireStaff(http);
            var scope = await Access.ScopeServicesAsync(db, me);
            var today = DateTime.Today;
            var statuses = current == true ? new[] { "Called", "InProgress" } : new[] { "Waiting", "Called", "InProgress" };

            var items = await db.Tickets
                .Where(t => t.Kind == "Live" && scope.Contains(t.ServiceId) && t.QueueDate == today && statuses.Contains(t.Status))
                .OrderBy(t => t.CreatedAt).ThenBy(t => t.Id).ToListAsync();
            var users = await Access.UserNamesAsync(db, items.Select(t => t.UserId));
            var services = await db.Services.ToDictionaryAsync(s => s.Id, s => s.Name);

            var rows = items.Select(t => Tbl.Row(t.Id, ("number", t.Number), ("service", services[t.ServiceId]),
                ("visitor", users[t.UserId]), ("status", Fmt.Status(t.Status)), ("issued", $"{t.CreatedAt:HH:mm}")));
            return Tbl.Make(rows, ("number", "Талон"), ("service", "Услуга"), ("visitor", "Посетитель"),
                            ("status", "Статус"), ("issued", "Выдан"));
        });

        // Вызвать следующего
        g.MapPost("/staff/queue/call-next", async (Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireStaff(http);
            var serviceId = Body.Int(body, "serviceId");
            var scope = await Access.ScopeServicesAsync(db, me);
            if (!scope.Contains(serviceId)) throw new ApiException("Эта услуга вам не назначена.", 403);

            var today = DateTime.Today;
            var next = await db.Tickets
                .Where(t => t.Kind == "Live" && t.ServiceId == serviceId && t.Status == "Waiting" && t.QueueDate == today)
                .OrderBy(t => t.CreatedAt).ThenBy(t => t.Id).FirstOrDefaultAsync();
            if (next == null) return new { message = "Очередь пуста." };

            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_CallNext @ServiceId = {serviceId}, @StaffUserId = {me.Id}");
            return new { message = $"Вызван талон {next.Number}." };
        });

        // ---------- Действия с талоном ----------
        // Вызвать конкретный талон
        g.MapPost("/staff/tickets/{id:int}/call", async (int id, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireStaff(http);
            var t = await Access.ScopedTicketAsync(db, me, id);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_CallNext @ServiceId = {t.ServiceId}, @StaffUserId = {me.Id}, @TicketId = {t.Id}");
            return new { message = $"Талон {t.Number} вызван." };
        });

        // Завершить приём
        g.MapPost("/staff/tickets/{id:int}/complete", async (int id, bool? late, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireStaff(http);
            var t = await Access.ScopedTicketAsync(db, me, id);
            var isLate = late == true;
            if (t.Status is "Waiting" or "Soon")
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"EXEC dbo.usp_CallNext @ServiceId = {t.ServiceId}, @StaffUserId = {me.Id}, @TicketId = {t.Id}");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_CompleteTicket @TicketId = {t.Id}, @StaffUserId = {me.Id}, @IsLate = {isLate}");
            return new { message = isLate ? $"{t.Number}: завершено (с опозданием, без бонуса к репутации)." : $"{t.Number}: приём завершён." };
        });

        // Отметить неявку
        g.MapPost("/staff/tickets/{id:int}/noshow", async (int id, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireStaff(http);
            var t = await Access.ScopedTicketAsync(db, me, id);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_MarkNoShow @TicketId = {t.Id}, @StaffUserId = {me.Id}");
            return new { message = $"{t.Number}: отмечена неявка." };
        });

        // Отмена талона подразделением
        g.MapPost("/staff/tickets/{id:int}/cancel", async (int id, Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireStaff(http);
            var t = await Access.ScopedTicketAsync(db, me, id);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_CancelByDepartment @TicketId = {t.Id}, @StaffUserId = {me.Id}, @Reason = {Body.Str(body, "text")}");
            return new { message = $"{t.Number}: отменено подразделением." };
        });

        // Решение по поздней отмене
        g.MapPost("/staff/tickets/{id:int}/late-cancel", async (int id, bool accepted, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireStaff(http);
            var t = await Access.ScopedTicketAsync(db, me, id);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_ResolveLateCancel @TicketId = {t.Id}, @StaffUserId = {me.Id}, @ReasonAccepted = {accepted}");
            return new { message = accepted ? "Причина принята, репутация не изменилась." : "Причина отклонена: репутация −10." };
        });

        // ---------- Групповые и срочные обращения ----------
        // Групповые и срочные обращения старост по услугам сотрудника
        g.MapGet("/staff/requests", async (HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireStaff(http);
            var scope = await Access.ScopeServicesAsync(db, me);
            var items = await db.Tickets
                .Where(t => scope.Contains(t.ServiceId) && (t.IsGroup || t.IsUrgent))
                .OrderByDescending(t => t.CreatedAt).Take(100).ToListAsync();
            var users = await Access.UserNamesAsync(db, items.Select(t => t.UserId));
            var services = await db.Services.ToDictionaryAsync(s => s.Id, s => s.Name);

            var rows = items.Select(t => Tbl.Row(t.Id, ("kind", t.IsUrgent ? "Срочная" : "Групповая"),
                ("from", $"{users[t.UserId]}{(t.GroupName == null ? "" : $" ({t.GroupName})")}"),
                ("service", services[t.ServiceId]), ("topic", t.IsUrgent ? t.UrgentReason : t.Topic),
                ("count", t.AffectedCount), ("state", Fmt.Review(t.ReviewState)), ("comment", t.StaffComment)));
            return Tbl.Make(rows, ("kind", "Тип"), ("from", "От кого"), ("service", "Услуга"), ("topic", "Тема / причина"),
                            ("count", "Человек"), ("state", "Решение"), ("comment", "Комментарий"));
        });

        // Решение по обращению
        g.MapPost("/staff/requests/{id:int}/review", async (int id, string state, Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireStaff(http);
            if (state is not ("Scheduled" or "NeedInfo" or "Rejected")) throw new ApiException("Неизвестное решение.");
            var t = await Access.ScopedTicketAsync(db, me, id);
            if (!t.IsGroup && !t.IsUrgent) throw new ApiException("Это не групповое и не срочное обращение.");
            var comment = Body.Required(body, "text");

            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.Tickets SET ReviewState = {state}, StaffComment = {comment}, ProcessedByUserId = {me.Id} WHERE Id = {id}");
            if (state == "Rejected")
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE dbo.Tickets SET Status = N'CancelledByDept', FinishedAt = SYSDATETIME() WHERE Id = {id}");
            await Access.AuditAsync(db, me.Id, "Request.Review", "Ticket", id, t.ReviewState, state, comment);
            return new { message = $"Решение по {t.Number} сохранено." };
        });
    }

    // Проверка роли
    private static User RequireHeadman(HttpContext http)
    {
        var me = Access.Me(http);
        if (me.Category != "Headman") throw new ApiException("Групповые и срочные обращения доступны только старосте.", 403);
        return me;
    }

    // Групповое/срочное обращение
    private static async Task<string> CreateRequestAsync(QueueDb db, User me, int serviceId, bool urgent,
                                                         string? topic, int? count, string? reason)
    {
        var svc = await db.Services.FirstOrDefaultAsync(s => s.Id == serviceId && s.IsActive)
                  ?? throw new ApiException("Услуга не найдена.");
        var today = DateTime.Today;

        await using var tx = await db.Database.BeginTransactionAsync();
        var number = new SqlParameter("@Number", SqlDbType.NVarChar, 20) { Direction = ParameterDirection.Output };
        await db.Database.ExecuteSqlRawAsync(
            "EXEC dbo.usp_NextTicketNumber @ServiceId, @QueueDate, @Number OUTPUT",
            new SqlParameter("@ServiceId", serviceId), new SqlParameter("@QueueDate", today), number);

        var ticket = new Ticket
        {
            UserId = me.Id, DepartmentId = svc.DepartmentId, ServiceId = serviceId, Number = (string)number.Value,
            Kind = "Booking", Status = "Waiting", IsGroup = !urgent, IsUrgent = urgent, QueueDate = today,
            GroupName = me.StudyGroup, AffectedCount = count, Topic = topic, UrgentReason = reason,
            ReviewState = "Pending", CreatedAt = DateTime.Now,
        };
        db.Tickets.Add(ticket);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return ticket.Number;
    }
}
