namespace QPass.Client;

// Описание вкладок-таблиц: откуда брать список и какие кнопки показывать.
// Сами правила доступа проверяет сервер; здесь только то, что видит пользователь.
// Здесь описано, что показывает каждая вкладка-таблица и какие у неё кнопки. Права доступа проверяет сервер,
// клиент лишь не показывает лишнего. Чтобы добавить новую вкладку: 1) пункт в MenuCatalog.cs,
// 2) адрес списка и кнопки здесь, 3) маршрут на сервере.
public static class TabConfigs
{
    // ---------- Поля форм ----------
    // Короткие помощники для описания полей формы (чтобы не писать "new FormField(...)" каждый раз).
    private static FormField Text(string key, string label, string? def = null) => new(key, label, FieldKind.Text, Default: def);
    private static FormField Multi(string key, string label) => new(key, label, FieldKind.Multiline);
    private static FormField Number(string key, string label, string? def = null) => new(key, label, FieldKind.Number, Default: def);
    private static FormField Date(string key, string label) => new(key, label, FieldKind.Date);
    private static FormField Combo(string key, string label, string optionsPath) => new(key, label, FieldKind.Combo, OptionsPath: optionsPath);
    private static FormField Static(string key, string label, params (string Id, string Title)[] items) =>
        new(key, label, FieldKind.Combo, Options: items.Select(i => new OptionInfo(i.Id, i.Title)).ToArray());

    // Категории пользователей для выпадающего списка при создании и смене роли.
    private static readonly string[] Categories =
    {
        "Student", "Headman", "Teacher", "AdminStaff", "CanteenStaff", "PoolStaff",
        "BusDriver", "BusDispatcher", "SysAdmin", "Administrator",
    };

    // Поле "Категория" со списком из русских названий.
    private static FormField CategoryField() =>
        Static("category", "Категория пользователя", Categories.Select(c => (c, MenuCatalog.CategoryTitle(c))).ToArray());

    // ---------- Готовые наборы кнопок ----------

    // Действия с записью на слот
    // Кнопки для списка записавшихся: вызвать, завершить, отметить неявку, отменить, решение по поздней отмене.
    private static TableAction[] VisitorActions(bool full) => full
        ? new[]
        {
            new TableAction("Завершить приём", "/api/staff/tickets/{id}/complete"),
            new TableAction("Завершить (с опозданием)", "/api/staff/tickets/{id}/complete?late=true"),
            new TableAction("Неявка", "/api/staff/tickets/{id}/noshow", Confirm: "Отметить неявку?"),
            new TableAction("Отменить", "/api/staff/tickets/{id}/cancel", new[] { Multi("text", "Причина отмены") }),
            new TableAction("Причина отмены уважительна", "/api/staff/tickets/{id}/late-cancel?accepted=true", Confirm: "Принять причину отмены?"),
            new TableAction("Причина неуважительна", "/api/staff/tickets/{id}/late-cancel?accepted=false", Confirm: "Отклонить причину (репутация −10)?"),
        }
        : new[]
        {
            new TableAction("Завершить приём", "/api/staff/tickets/{id}/complete"),
            new TableAction("Неявка", "/api/staff/tickets/{id}/noshow", Confirm: "Отметить неявку?"),
        };

    // Управление слотами: добавить и отменить
    // Кнопки управления слотами: "Добавить слот" (форма с услугой, датой, временем, местами) и "Отменить слот".
    private static TableAction[] SlotActions(bool admin)
    {
        var fields = new List<FormField>
        {
            Combo("serviceId", "Услуга", "/api/options/services"),
            Date("date", "Дата"),
            Text("time", "Время начала (например, 10:30)", "10:00"),
            Number("minutes", "Длительность, минут", "30"),
            Number("capacity", "Количество мест", "1"),
            Text("location", "Место (кабинет)"),
            Text("title", "Название (рейс, сеанс) — необязательно"),
        };
        if (admin) fields.Insert(1, Combo("staffId", "Кто ведёт", "/api/options/staff-users-blank"));

        return new[]
        {
            new TableAction("Добавить слот", "/api/staff/slots", fields.ToArray(), NeedsRow: false),
            new TableAction("Отменить слот", "/api/staff/slots/{id}/cancel", new[] { Multi("text", "Причина отмены (записавшимся придёт уведомление)") }),
        };
    }

    // Кнопки живой очереди: вызвать следующего, завершить, неявка.
    private static TableAction[] QueueActions(bool full) => full
        ? new[]
        {
            new TableAction("Вызвать следующего", "/api/staff/queue/call-next", new[] { Combo("serviceId", "Услуга", "/api/options/live-services") }, NeedsRow: false),
            new TableAction("Вызвать этого", "/api/staff/tickets/{id}/call"),
            new TableAction("Завершить", "/api/staff/tickets/{id}/complete"),
            new TableAction("Завершить (с опозданием)", "/api/staff/tickets/{id}/complete?late=true"),
            new TableAction("Неявка", "/api/staff/tickets/{id}/noshow", Confirm: "Отметить неявку?"),
        }
        : new[]
        {
            new TableAction("Завершить", "/api/staff/tickets/{id}/complete"),
            new TableAction("Неявка", "/api/staff/tickets/{id}/noshow", Confirm: "Отметить неявку?"),
        };

    // Кнопки техподдержки: ответить, закрыть, передать администратору.
    private static TableAction[] SupportActions(bool withEscalate)
    {
        var list = new List<TableAction>
        {
            new("Ответить и закрыть", "/api/sys/support/{id}/reply?close=true", new[] { Multi("text", "Ответ пользователю") }),
            new("Ответить (в работе)", "/api/sys/support/{id}/reply?close=false", new[] { Multi("text", "Ответ пользователю") }),
        };
        if (withEscalate)
            list.Add(new("Передать администратору", "/api/sys/support/{id}/escalate", Confirm: "Передать обращение администратору?"));
        return list.ToArray();
    }

    // Кнопка администратора: сменить категорию (и роль) пользователя.
    private static TableAction ChangeCategory() =>
        new("Изменить категорию", "/api/admin/users/{id}/category", new[] { CategoryField() });

    // Кнопка администратора: вручную изменить репутацию (нужна причина).
    private static TableAction SetReputation() =>
        new("Изменить репутацию", "/api/admin/users/{id}/reputation",
            new[] { Number("value", "Новое значение (0–100)"), Multi("reason", "Причина изменения") });

    // ---------- Вкладки ----------
    // Главная функция: по ключу вкладки возвращает её конфигурацию. Первый аргумент TableConfig — адрес списка на сервере,
    // второй — массив кнопок (none — без кнопок). Если ключа нет, вернётся null.
    // Например "notifications" => список /api/notifications + кнопки "Прочитано" и "Прочитать все".
    public static TableConfig? For(string key, UserSession session)
    {
        var admin = session.Role == "Admin";
        var none = Array.Empty<TableAction>();

        return key switch
        {
            // Студент и староста
            "notifications" => new("/api/notifications", new[]
            {
                new TableAction("Прочитано", "/api/notifications/{id}/read"),
                new TableAction("Прочитать все", "/api/notifications/read-all", NeedsRow: false),
            }),
            "group-requests" => new("/api/requests/mine?urgent=false", new[]
            {
                new TableAction("Новое обращение", "/api/requests/group", new[]
                {
                    Combo("serviceId", "Подразделение и услуга", "/api/options/services"),
                    Multi("topic", "Тема обращения"),
                    Number("count", "Сколько человек затронуто"),
                }, NeedsRow: false),
            }),
            "urgent-requests" => new("/api/requests/mine?urgent=true", new[]
            {
                new TableAction("Новая срочная заявка", "/api/requests/urgent", new[]
                {
                    Combo("serviceId", "Подразделение и услуга", "/api/options/services"),
                    Multi("reason", "Причина срочности"),
                }, NeedsRow: false),
            }),

            // Сотрудники подразделений
            "staff-home" => new("/api/staff/summary", none),
            "live-queue" => new("/api/staff/queue", none),
            "current-visitor" => new("/api/staff/queue?current=true", QueueActions(false)),
            "queue-control" => new("/api/staff/queue", QueueActions(true)),
            "availability" => new("/api/staff/slots", SlotActions(admin)),
            "staff-requests" => new("/api/staff/requests", new[]
            {
                new TableAction("Назначить время", "/api/staff/requests/{id}/review?state=Scheduled", new[] { Multi("text", "Комментарий (когда и где)") }),
                new TableAction("Запросить данные", "/api/staff/requests/{id}/review?state=NeedInfo", new[] { Multi("text", "Что нужно уточнить") }),
                new TableAction("Отклонить", "/api/staff/requests/{id}/review?state=Rejected", new[] { Multi("text", "Причина отказа") }),
            }),

            // Преподаватель
            "teacher-home" or "timetable" => new("/api/staff/slots", none),
            "slots" => new("/api/staff/slots", SlotActions(false)),
            "booking-list" => new("/api/staff/visitors", none),
            "reception" => new("/api/staff/visitors", VisitorActions(true)),

            // Бассейн
            "pool-sessions" => new("/api/staff/slots", none),
            "pool-visitors" => new("/api/staff/visitors", none),
            "pool-attendance" => new("/api/staff/visitors", VisitorActions(false)),

            // Автобус
            "bus-trips" => new("/api/staff/slots", none),
            "bus-passengers" => new("/api/staff/visitors", VisitorActions(false)),
            "bus-schedule" => new("/api/staff/slots", SlotActions(false)),

            // Техподдержка
            "support-home" => new("/api/sys/summary", none),
            "support-inbox" => new("/api/sys/support", SupportActions(true)),
            "booking-check" => new("/api/sys/tickets", none, Search: true),
            "audit" or "admin-audit" => new("/api/sys/audit", none),

            // Администратор
            "admin-overview" => new("/api/admin/overview", none),
            "admin-users" => new("/api/admin/users", new[]
            {
                new TableAction("Добавить пользователя", "/api/admin/users", new[]
                {
                    Text("login", "Логин"),
                    Text("fullName", "ФИО"),
                    Text("password", "Пароль (не короче 6 символов)"),
                    CategoryField(),
                    Text("group", "Группа (для студентов)"),
                }, NeedsRow: false),
                new TableAction("Заблокировать / разблокировать", "/api/admin/users/{id}/toggle", Confirm: "Изменить доступ пользователя?"),
                new TableAction("Сменить пароль", "/api/admin/users/{id}/password", new[] { Text("text", "Новый пароль") }),
            }, Search: true),
            "admin-roles" => new("/api/admin/users", new[] { ChangeCategory() }, Search: true),
            "admin-reputation" => new("/api/admin/users", new[] { SetReputation() }, Search: true),
            "admin-departments" => new("/api/admin/departments", new[]
            {
                new TableAction("Добавить", "/api/admin/departments", new[]
                {
                    Text("name", "Название"), Text("location", "Расположение"), Text("description", "Описание"),
                }, NeedsRow: false),
                new TableAction("Изменить", "/api/admin/departments/{id}/edit", new[]
                {
                    Text("name", "Новое название (пусто — не менять)"), Text("location", "Новое расположение (пусто — не менять)"),
                    Text("description", "Новое описание (пусто — не менять)"),
                }),
                new TableAction("Включить / отключить", "/api/admin/departments/{id}/toggle", Confirm: "Изменить состояние подразделения?"),
            }),
            "admin-services" => new("/api/admin/services", new[]
            {
                new TableAction("Добавить", "/api/admin/services", new[]
                {
                    Combo("departmentId", "Подразделение", "/api/options/departments"),
                    Text("name", "Название услуги"),
                    Text("code", "Код (до 4 букв, например LIB)"),
                    Static("mode", "Режим", ("Time", "По времени"), ("Ticket", "Электронные талоны"), ("Both", "Время и талоны")),
                    Number("slotMinutes", "Длительность приёма, минут (для записи по времени)"),
                    Number("capacity", "Мест по умолчанию", "1"),
                    Static("mandatory", "Обязательная услуга", ("0", "Нет"), ("1", "Да")),
                }, NeedsRow: false),
                new TableAction("Изменить", "/api/admin/services/{id}/edit", new[]
                {
                    Text("name", "Новое название (пусто — не менять)"),
                    Static("mode", "Режим", ("", "— не менять —"), ("Time", "По времени"), ("Ticket", "Электронные талоны"), ("Both", "Время и талоны")),
                    Static("mandatory", "Обязательная услуга", ("", "— не менять —"), ("0", "Нет"), ("1", "Да")),
                }),
                new TableAction("Включить / отключить", "/api/admin/services/{id}/toggle", Confirm: "Изменить состояние услуги?"),
                new TableAction("Приостановить / возобновить выдачу", "/api/admin/services/{id}/pause", Confirm: "Изменить выдачу талонов?"),
            }),
            "admin-schedules" => new("/api/staff/slots", SlotActions(true)),
            "admin-staff" => new("/api/admin/assignments", new[]
            {
                new TableAction("Назначить сотрудника", "/api/admin/assignments", new[]
                {
                    Combo("userId", "Сотрудник", "/api/options/staff-users"),
                    Combo("departmentId", "Подразделение", "/api/options/departments"),
                    Combo("serviceId", "Услуга (если назначается не всё подразделение)", "/api/options/services-or-all"),
                }, NeedsRow: false),
                new TableAction("Снять назначение", "/api/admin/assignments/{id}/remove", Confirm: "Снять назначение?"),
            }),
            "admin-restrictions" => new("/api/admin/restrictions", new[]
            {
                new TableAction("Добавить ограничение", "/api/admin/restrictions", new[]
                {
                    Combo("userId", "Пользователь", "/api/options/users"),
                    Number("hours", "На сколько часов", "24"),
                    Multi("reason", "Причина"),
                }, NeedsRow: false),
                new TableAction("Снять ограничение", "/api/admin/restrictions/{id}/revoke", new[] { Multi("text", "Причина снятия") }),
            }),
            "admin-requests" => new("/api/sys/support?escalated=true", SupportActions(false)),

            _ => null,
        };
    }
}
