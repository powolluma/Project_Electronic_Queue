using Microsoft.EntityFrameworkCore;

namespace QPass.Server;

// Экраны техподдержки и администратора
// Эндпоинты техподдержки и администратора
// Проверили данные - нашли запись в базе - поменяли поля - запись в журнал
public static class AdminApi
{
    // Категория пользователя - роль
    private static string RoleOf(string category) => category switch
    {
        "Administrator" => "Admin",
        "Student" or "Headman" => "Student",
        _ => "Staff",
    };

    // Допустимые категории пользователей
    private static readonly string[] Categories =
    {
        "Administrator", "Student", "Headman", "Teacher", "AdminStaff", "CanteenStaff",
        "PoolStaff", "BusDriver", "BusDispatcher", "SysAdmin",
    };

    // Регистрация всех адресов файла
    public static void Map(RouteGroupBuilder g)
    {
        // ==================================================================
        // Техподдержка
        // ==================================================================

        // Сводка для техподдержки
        g.MapGet("/sys/summary", async (HttpContext http, QueueDb db) =>
        {
            Access.RequireSupport(http);
            var today = DateTime.Today;
            var requests = await db.SupportRequests.ToListAsync();
            var rows = new[]
            {
                Tbl.Row(1, ("item", "Новые обращения"), ("value", requests.Count(r => r.Status == "New"))),
                Tbl.Row(2, ("item", "В работе"), ("value", requests.Count(r => r.Status == "InProgress"))),
                Tbl.Row(3, ("item", "Закрыто"), ("value", requests.Count(r => r.Status == "Closed"))),
                Tbl.Row(4, ("item", "Передано администратору"), ("value", requests.Count(r => r.EscalatedToAdmin && r.Status != "Closed"))),
                Tbl.Row(5, ("item", "Талонов и записей сегодня"), ("value", await db.Tickets.CountAsync(t => t.QueueDate == today))),
                Tbl.Row(6, ("item", "Активных пользователей"), ("value", await db.Users.CountAsync(u => u.IsActive))),
            };
            return Tbl.Make(rows, ("item", "Показатель"), ("value", "Значение"));
        });

        // Список обращений в поддержку
        g.MapGet("/sys/support", async (bool? escalated, HttpContext http, QueueDb db) =>
        {
            Access.RequireSupport(http);
            var q = db.SupportRequests.AsQueryable();
            if (escalated == true) q = q.Where(r => r.EscalatedToAdmin);

            var items = await q.OrderBy(r => r.Status == "Closed").ThenByDescending(r => r.CreatedAt).Take(100).ToListAsync();
            var users = await Access.UserNamesAsync(db, items.Select(r => r.UserId));

            var rows = items.Select(r => Tbl.Row(r.Id, ("num", $"№{r.Id}"), ("user", users[r.UserId]),
                ("category", Fmt.SupportCategory(r.Category)), ("text", r.Description), ("status", Fmt.SupportStatus(r.Status)),
                ("escalated", r.EscalatedToAdmin), ("response", r.Response), ("created", Fmt.Dt(r.CreatedAt))));
            return Tbl.Make(rows, ("num", "№"), ("user", "Пользователь"), ("category", "Категория"), ("text", "Описание"),
                            ("status", "Статус"), ("escalated", "У админа"), ("response", "Ответ"), ("created", "Создано"));
        });

        // Ответить на обращение
        g.MapPost("/sys/support/{id:int}/reply", async (int id, bool close, Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireSupport(http);
            var r = await db.SupportRequests.FirstOrDefaultAsync(x => x.Id == id) ?? throw new ApiException("Обращение не найдено.", 404);
            var now = DateTime.Now;

            r.Response = Body.Required(body, "text");
            r.Status = close ? "Closed" : "InProgress";
            r.AssignedToUserId = me.Id;
            r.UpdatedAt = now;
            r.ClosedAt = close ? now : null;
            await db.SaveChangesAsync();

            // Уведомление пользователя об ответе
            var key = $"SupportReply:{id}:{now:yyyyMMddHHmmss}";
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_Notify @UserId = {r.UserId}, @Type = N'SupportReply', @DedupKey = {key}");
            await Access.AuditAsync(db, me.Id, close ? "Support.Close" : "Support.Reply", "SupportRequest", id, null, r.Status);
            return new { message = close ? "Ответ отправлен, обращение закрыто." : "Ответ отправлен, обращение в работе." };
        });

        // Передать обращение администратору
        g.MapPost("/sys/support/{id:int}/escalate", async (int id, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireSupport(http);
            var r = await db.SupportRequests.FirstOrDefaultAsync(x => x.Id == id) ?? throw new ApiException("Обращение не найдено.", 404);
            r.EscalatedToAdmin = true;
            r.UpdatedAt = DateTime.Now;
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, "Support.Escalate", "SupportRequest", id, null, "EscalatedToAdmin");
            return new { message = "Обращение передано администратору." };
        });

        // Поиск талонов пользователя по логину или ФИО
        g.MapGet("/sys/tickets", async (string? q, HttpContext http, QueueDb db) =>
        {
            Access.RequireSupport(http);
            var query = from t in db.Tickets join u in db.Users on t.UserId equals u.Id select new { t, u };
            if (!string.IsNullOrWhiteSpace(q))
            {
                var text = q.Trim();
                query = query.Where(x => x.u.Login.Contains(text) || x.u.FullName.Contains(text));
            }
            var items = await query.OrderByDescending(x => x.t.CreatedAt).Take(100).ToListAsync();
            var services = await db.Services.ToDictionaryAsync(s => s.Id, s => s.Name);

            var rows = items.Select(x => Tbl.Row(x.t.Id, ("user", $"{x.u.FullName} ({x.u.Login})"), ("number", x.t.Number),
                ("service", services[x.t.ServiceId]), ("kind", x.t.Kind == "Live" ? "Талон" : x.t.IsGroup ? "Групповая" : x.t.IsUrgent ? "Срочная" : "Запись"),
                ("status", Fmt.Status(x.t.Status)), ("created", Fmt.Dt(x.t.CreatedAt)), ("reason", x.t.CancelReason)));
            return Tbl.Make(rows, ("user", "Пользователь"), ("number", "Номер"), ("service", "Услуга"), ("kind", "Тип"),
                            ("status", "Статус"), ("created", "Создана"), ("reason", "Причина отмены"));
        });

        // Журнал действий
        g.MapGet("/sys/audit", async (HttpContext http, QueueDb db) =>
        {
            Access.RequireSupport(http);
            var items = await db.AuditLogs.OrderByDescending(a => a.Id).Take(150).ToListAsync();
            var users = await Access.UserNamesAsync(db, items.Where(a => a.ActorUserId != null).Select(a => a.ActorUserId!.Value));

            var rows = items.Select(a => Tbl.Row((int)a.Id, ("time", Fmt.Dt(a.CreatedAt)),
                ("who", a.ActorUserId != null && users.TryGetValue(a.ActorUserId.Value, out var n) ? n : "Система"),
                ("action", a.Action), ("entity", $"{a.EntityName} {a.EntityId}"),
                ("old", a.OldValue), ("new", a.NewValue), ("reason", a.Reason)));
            return Tbl.Make(rows, ("time", "Время"), ("who", "Кто"), ("action", "Действие"), ("entity", "Объект"),
                            ("old", "Было"), ("new", "Стало"), ("reason", "Причина"));
        });

        // ==================================================================
        // Администратор
        // ==================================================================

        // Сводка для администратора
        g.MapGet("/admin/overview", async (HttpContext http, QueueDb db) =>
        {
            Access.RequireAdmin(http);
            var stats = await db.ServiceStats.OrderBy(s => s.Department).ThenBy(s => s.Service).ToListAsync();
            var rows = stats.Select(s => Tbl.Row(s.ServiceId, ("dept", s.Department), ("service", s.Service),
                ("total", s.TotalTickets), ("done", s.Completed), ("cu", s.CancelledByUser),
                ("cd", s.CancelledByDept), ("noshow", s.NoShow)));
            return Tbl.Make(rows, ("dept", "Подразделение"), ("service", "Услуга"), ("total", "Всего"),
                            ("done", "Завершено"), ("cu", "Отмены пользователей"), ("cd", "Отмены подразделений"), ("noshow", "Неявки"));
        });

        // ---------- Пользователи ----------
        // Список пользователей
        g.MapGet("/admin/users", async (string? q, HttpContext http, QueueDb db) =>
        {
            Access.RequireAdmin(http);
            var query = db.Users.AsQueryable();
            if (!string.IsNullOrWhiteSpace(q))
            {
                var text = q.Trim();
                query = query.Where(u => u.Login.Contains(text) || u.FullName.Contains(text));
            }
            var items = await query.OrderBy(u => u.Role).ThenBy(u => u.FullName).Take(200).ToListAsync();
            var rows = items.Select(u => Tbl.Row(u.Id, ("login", u.Login), ("name", u.FullName), ("role", u.Role),
                ("category", u.Category), ("group", u.StudyGroup), ("rep", u.Reputation), ("active", u.IsActive)));
            return Tbl.Make(rows, ("login", "Логин"), ("name", "ФИО"), ("role", "Роль"), ("category", "Категория"),
                            ("group", "Группа"), ("rep", "Репутация"), ("active", "Активен"));
        });

        // Создать пользователя
        g.MapPost("/admin/users", async (Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var login = Body.Required(body, "login");
            var category = Body.Required(body, "category");
            var password = Body.Required(body, "password");
            if (!Categories.Contains(category)) throw new ApiException("Неизвестная категория.");
            if (password.Length < 6) throw new ApiException("Пароль должен быть не короче 6 символов.");
            if (await db.Users.AnyAsync(u => u.Login == login)) throw new ApiException("Такой логин уже есть.");

            var group = Body.Str(body, "group");
            var user = new User
            {
                Login = login, FullName = Body.Required(body, "fullName"), PasswordHash = PasswordHasher.Hash(password),
                Role = RoleOf(category), Category = category, Reputation = 100, IsActive = true,
                StudyGroup = (category is "Student" or "Headman") && group.Length > 0 ? group : null,
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, "User.Create", "User", user.Id, null, category);
            return new { message = $"Пользователь {login} создан." };
        });

        // Заблокировать/разблокировать
        g.MapPost("/admin/users/{id:int}/toggle", async (int id, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            if (id == me.Id) throw new ApiException("Нельзя заблокировать самого себя.");
            var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id) ?? throw new ApiException("Пользователь не найден.", 404);
            u.IsActive = !u.IsActive;
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, u.IsActive ? "User.Unblock" : "User.Block", "User", id, null, u.IsActive ? "active" : "blocked");
            return new { message = u.IsActive ? "Пользователь разблокирован." : "Пользователь заблокирован." };
        });

        // Сменить категорию
        g.MapPost("/admin/users/{id:int}/category", async (int id, Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var category = Body.Required(body, "category");
            if (!Categories.Contains(category)) throw new ApiException("Неизвестная категория.");
            if (id == me.Id) throw new ApiException("Свою роль изменить нельзя.");
            var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id) ?? throw new ApiException("Пользователь не найден.", 404);

            var old = u.Category;
            u.Category = category;
            u.Role = RoleOf(category);
            if (u.Role != "Student") u.StudyGroup = null;
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, "User.ChangeRole", "User", id, old, category);
            return new { message = $"Категория изменена: {old} → {category}." };
        });

        // Сбросить пароль пользователю
        g.MapPost("/admin/users/{id:int}/password", async (int id, Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var password = Body.Required(body, "text");
            if (password.Length < 6) throw new ApiException("Пароль должен быть не короче 6 символов.");
            var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id) ?? throw new ApiException("Пользователь не найден.", 404);
            u.PasswordHash = PasswordHasher.Hash(password);
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, "User.ResetPassword", "User", id, null, null);
            return new { message = "Пароль изменён." };
        });

        // Репутация меняется процедурой БД
        g.MapPost("/admin/users/{id:int}/reputation", async (int id, Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var value = Body.Int(body, "value");
            var reason = Body.Str(body, "reason");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_AdminSetReputation @AdminUserId = {me.Id}, @UserId = {id}, @NewValue = {value}, @Reason = {reason}");
            return new { message = $"Репутация изменена: {value}." };
        });

        // ---------- Подразделения ----------
        // Список подразделений
        g.MapGet("/admin/departments", async (HttpContext http, QueueDb db) =>
        {
            Access.RequireAdmin(http);
            var items = await db.Departments.OrderBy(d => d.Id).ToListAsync();
            var rows = items.Select(d => Tbl.Row(d.Id, ("name", d.Name), ("location", d.Location),
                ("description", d.Description), ("active", d.IsActive)));
            return Tbl.Make(rows, ("name", "Название"), ("location", "Расположение"), ("description", "Описание"), ("active", "Активно"));
        });

        // Создать подразделение
        g.MapPost("/admin/departments", async (Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var name = Body.Required(body, "name");
            if (await db.Departments.AnyAsync(d => d.Name == name)) throw new ApiException("Подразделение с таким названием уже есть.");
            var d = new Department
            {
                Name = name, IsActive = true,
                Location = Body.Str(body, "location") is { Length: > 0 } l ? l : null,
                Description = Body.Str(body, "description") is { Length: > 0 } ds ? ds : null,
            };
            db.Departments.Add(d);
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, "Department.Create", "Department", d.Id, null, name);
            return new { message = "Подразделение добавлено." };
        });

        // Изменить подразделение
        g.MapPost("/admin/departments/{id:int}/edit", async (int id, Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var d = await db.Departments.FirstOrDefaultAsync(x => x.Id == id) ?? throw new ApiException("Подразделение не найдено.", 404);
            var old = d.Name;
            if (Body.Str(body, "name") is { Length: > 0 } name) d.Name = name;
            if (Body.Str(body, "location") is { Length: > 0 } location) d.Location = location;
            if (Body.Str(body, "description") is { Length: > 0 } description) d.Description = description;
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, "Department.Edit", "Department", id, old, d.Name);
            return new { message = "Подразделение изменено." };
        });


        // Включить/выключить подразделение
        g.MapPost("/admin/departments/{id:int}/toggle", async (int id, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var d = await db.Departments.FirstOrDefaultAsync(x => x.Id == id) ?? throw new ApiException("Подразделение не найдено.", 404);
            d.IsActive = !d.IsActive;
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, d.IsActive ? "Department.Enable" : "Department.Disable", "Department", id, null, d.Name);
            return new { message = d.IsActive ? "Подразделение включено." : "Подразделение отключено." };
        });

        // ---------- Услуги ----------
        // Список услуг с режимом очереди и состоянием.
        g.MapGet("/admin/services", async (HttpContext http, QueueDb db) =>
        {
            Access.RequireAdmin(http);
            var items = await db.Services.OrderBy(s => s.DepartmentId).ThenBy(s => s.Id).ToListAsync();
            var depts = await db.Departments.ToDictionaryAsync(d => d.Id, d => d.Name);
            var rows = items.Select(s => Tbl.Row(s.Id, ("dept", depts[s.DepartmentId]), ("name", s.Name), ("code", s.Code),
                ("mode", s.QueueMode switch { "Time" => "По времени", "Ticket" => "Талоны", _ => "Время и талоны" }),
                ("mandatory", s.IsMandatory), ("paused", s.IsIssuingPaused), ("active", s.IsActive)));
            return Tbl.Make(rows, ("dept", "Подразделение"), ("name", "Услуга"), ("code", "Код"), ("mode", "Режим"),
                            ("mandatory", "Обязательная"), ("paused", "Выдача приостановлена"), ("active", "Активна"));
        });

        // Создать услугу
        g.MapPost("/admin/services", async (Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var deptId = Body.Int(body, "departmentId");
            var mode = Body.Required(body, "mode");
            var code = Body.Required(body, "code").ToUpperInvariant();
            if (mode is not ("Time" or "Ticket" or "Both")) throw new ApiException("Неизвестный режим.");
            if (code.Length > 4) throw new ApiException("Код — не более 4 символов.");
            if (await db.Services.AnyAsync(s => s.Code == code)) throw new ApiException("Такой код уже занят.");

            var s = new Service
            {
                DepartmentId = deptId, Name = Body.Required(body, "name"), Code = code, QueueMode = mode,
                SlotMinutes = Body.IntOrNull(body, "slotMinutes"), DefaultCapacity = Body.IntOrNull(body, "capacity") ?? 1,
                LiveWaitMinutes = 10, IsMandatory = Body.Str(body, "mandatory") == "1", IsActive = true,
            };
            db.Services.Add(s);
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, "Service.Create", "Service", s.Id, null, s.Name);
            return new { message = "Услуга добавлена." };
        });

        // Изменить услугу
        g.MapPost("/admin/services/{id:int}/edit", async (int id, Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var s = await db.Services.FirstOrDefaultAsync(x => x.Id == id) ?? throw new ApiException("Услуга не найдена.", 404);
            if (Body.Str(body, "name") is { Length: > 0 } name) s.Name = name;
            if (Body.Str(body, "mode") is "Time" or "Ticket" or "Both") s.QueueMode = Body.Str(body, "mode");
            if (Body.Str(body, "mandatory") is "0" or "1") s.IsMandatory = Body.Str(body, "mandatory") == "1";
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, "Service.Edit", "Service", id, null, s.Name);
            return new { message = "Услуга изменена." };
        });

        // Включить/выключить услугу
        g.MapPost("/admin/services/{id:int}/toggle", async (int id, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var s = await db.Services.FirstOrDefaultAsync(x => x.Id == id) ?? throw new ApiException("Услуга не найдена.", 404);
            s.IsActive = !s.IsActive;
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, s.IsActive ? "Service.Enable" : "Service.Disable", "Service", id, null, s.Name);
            return new { message = s.IsActive ? "Услуга включена." : "Услуга отключена." };
        });

        // Приостановить или возобновить выдачу живых талонов
        g.MapPost("/admin/services/{id:int}/pause", async (int id, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var s = await db.Services.FirstOrDefaultAsync(x => x.Id == id) ?? throw new ApiException("Услуга не найдена.", 404);
            s.IsIssuingPaused = !s.IsIssuingPaused;
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, "Service.Pause", "Service", id, null, s.IsIssuingPaused ? "paused" : "resumed");
            return new { message = s.IsIssuingPaused ? "Выдача талонов приостановлена." : "Выдача талонов возобновлена." };
        });

        // ---------- Назначение сотрудников ----------
        // Кто за какое подразделение/услугу отвечает
        g.MapGet("/admin/assignments", async (HttpContext http, QueueDb db) =>
        {
            Access.RequireAdmin(http);
            var items = await db.StaffAssignments.OrderBy(a => a.UserId).ThenBy(a => a.DepartmentId).ToListAsync();
            var users = await Access.UserNamesAsync(db, items.Select(a => a.UserId));
            var depts = await db.Departments.ToDictionaryAsync(d => d.Id, d => d.Name);
            var services = await db.Services.ToDictionaryAsync(s => s.Id, s => s.Name);

            var rows = items.Select(a => Tbl.Row(a.Id, ("user", users[a.UserId]), ("dept", depts[a.DepartmentId]),
                ("service", a.ServiceId == null ? "Все услуги" : services[a.ServiceId.Value])));
            return Tbl.Make(rows, ("user", "Сотрудник"), ("dept", "Подразделение"), ("service", "Услуга"));
        });

        // Назначить сотрудника на подразделение или услугу
        g.MapPost("/admin/assignments", async (Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var userId = Body.Int(body, "userId");
            var deptId = Body.Int(body, "departmentId");
            var serviceId = Body.IntOrNull(body, "serviceId");
            if (serviceId != null && !await db.Services.AnyAsync(s => s.Id == serviceId && s.DepartmentId == deptId))
                throw new ApiException("Эта услуга не относится к выбранному подразделению.");
            if (await db.StaffAssignments.AnyAsync(a => a.UserId == userId && a.DepartmentId == deptId && a.ServiceId == serviceId))
                throw new ApiException("Такое назначение уже есть.");

            db.StaffAssignments.Add(new StaffAssignment { UserId = userId, DepartmentId = deptId, ServiceId = serviceId });
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, "Staff.Assign", "User", userId, null, $"Department {deptId}");
            return new { message = "Сотрудник назначен." };
        });

        // Снять назначение
        g.MapPost("/admin/assignments/{id:int}/remove", async (int id, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var a = await db.StaffAssignments.FirstOrDefaultAsync(x => x.Id == id) ?? throw new ApiException("Назначение не найдено.", 404);
            db.StaffAssignments.Remove(a);
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, "Staff.Unassign", "User", a.UserId, $"Department {a.DepartmentId}", null);
            return new { message = "Назначение снято." };
        });

        // ---------- Ограничения на запись ----------
        // Действующие ограничения на запись
        g.MapGet("/admin/restrictions", async (HttpContext http, QueueDb db) =>
        {
            Access.RequireAdmin(http);
            var now = DateTime.Now;
            var items = await db.UserRestrictions
                .Where(r => r.RevokedAt == null && r.EndAt > now).OrderBy(r => r.EndAt).ToListAsync();
            var users = await Access.UserNamesAsync(db, items.Select(r => r.UserId));
            var rows = items.Select(r => Tbl.Row(r.Id, ("user", users[r.UserId]),
                ("type", r.Type == "Manual" ? "Вручную" : "Автоматически (неявки)"),
                ("reason", r.Reason), ("from", Fmt.Dt(r.StartAt)), ("until", Fmt.Dt(r.EndAt))));
            return Tbl.Make(rows, ("user", "Пользователь"), ("type", "Тип"), ("reason", "Причина"), ("from", "С"), ("until", "До"));
        });

        // Выдать ограничение вручную на N часов с причиной
        g.MapPost("/admin/restrictions", async (Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var hours = Body.Int(body, "hours");
            if (hours <= 0) throw new ApiException("Срок должен быть больше нуля.");
            var now = DateTime.Now;
            db.UserRestrictions.Add(new UserRestriction
            {
                UserId = Body.Int(body, "userId"), Type = "Manual", Reason = Body.Required(body, "reason"),
                StartAt = now, EndAt = now.AddHours(hours), CreatedByUserId = me.Id,
            });
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, "Restriction.Create", "User", Body.Int(body, "userId"), null, $"{hours} h", Body.Str(body, "reason"));
            return new { message = "Ограничение добавлено." };
        });

        // Снять ограничение досрочно
        g.MapPost("/admin/restrictions/{id:int}/revoke", async (int id, Dictionary<string, string> body, HttpContext http, QueueDb db) =>
        {
            var me = Access.RequireAdmin(http);
            var r = await db.UserRestrictions.FirstOrDefaultAsync(x => x.Id == id) ?? throw new ApiException("Ограничение не найдено.", 404);
            r.RevokedAt = DateTime.Now;
            r.RevokedByUserId = me.Id;
            r.RevokeReason = Body.Required(body, "text");
            await db.SaveChangesAsync();
            await Access.AuditAsync(db, me.Id, "Restriction.Revoke", "User", r.UserId, null, null, r.RevokeReason);
            return new { message = "Ограничение снято." };
        });
    }
}
