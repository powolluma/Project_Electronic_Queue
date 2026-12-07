namespace QPass.Client;

// Вкладки главного окна по ролям
// Каталог вкладок: какие пункты меню видит каждая роль. Здесь меню только задаётся,
// а что открывается по каждому пункту — решает MainWindow.CreateView по Key.
// static — объект создавать не нужно, обращаемся MenuCatalog.For(...).
public static class MenuCatalog
{
    // Вспомогательный метод для создания вкладки
    // Короткая запись для создания вкладки, чтобы не повторять "new MenuTab { ... }" десятки раз.
    private static MenuTab M(string key, string icon, string title, string description) =>
        new MenuTab { Key = key, Title = title, Icon = icon, Description = description };

    // Студент 
    // Вкладки по группам: сначала студент, потом сотрудники, преподаватель, бассейн, автобус, техподдержка, администратор. Одну вкладку можно давать нескольким ролям.
    private static readonly MenuTab StudentHome = M("student-home", "🏠", "Обзор", "Ближайшая запись, репутация и быстрые действия.");
    private static readonly MenuTab Book = M("book", "📅", "Записаться", "Выбор подразделения, услуги и свободного времени либо получение электронного талона.");
    private static readonly MenuTab MyTicket = M("my-ticket", "🎫", "Мой талон", "Активный талон: номер, время, место и текущий статус очереди.");
    private static readonly MenuTab MyBookings = M("my-bookings", "🗂", "Мои записи", "Активные записи и история посещений, отмена и перенос.");
    private static readonly MenuTab Reputation = M("reputation", "⭐", "Репутация", "Текущий показатель, уровень и действующие ограничения с причиной.");
    private static readonly MenuTab Notifications = M("notifications", "🔔", "Уведомления", "Подтверждения записи, напоминания, вызовы и изменения репутации.");
    private static readonly MenuTab Support = M("support", "💬", "Техподдержка", "Создание обращения и просмотр ответа.");
    private static readonly MenuTab GroupRequests = M("group-requests", "👥", "Групповые обращения", "Обращения от имени учебной группы: подразделение, тема, срок решения.");
    private static readonly MenuTab UrgentRequests = M("urgent-requests", "⚡", "Срочные заявки", "Срочные заявки старосты с указанием причины.");

    // Сотрудники
    private static readonly MenuTab StaffHome = M("staff-home", "🏠", "Главная", "Состояние очереди, текущая нагрузка.");
    private static readonly MenuTab LiveQueue = M("live-queue", "🧾", "Электронная очередь", "Список талонов, ожидание, статусы.");
    private static readonly MenuTab CurrentVisitor = M("current-visitor", "🙋", "Текущий посетитель", "Информация о талоне и действия с ним.");
    private static readonly MenuTab QueueControl = M("queue-control", "🎛", "Управление очередью", "Вызвать следующего, завершить обслуживание, отметить неявку.");
    private static readonly MenuTab Availability = M("availability", "🕒", "Расписание и доступность", "Настройка времени и доступных мест.");
    private static readonly MenuTab StaffRequests = M("staff-requests", "📨", "Обращения", "Групповые и срочные обращения старост для подразделения.");

    // Преподаватель
    private static readonly MenuTab TeacherHome = M("teacher-home", "🏠", "Главная", "Ближайшие приёмы, количество записавшихся студентов.");
    private static readonly MenuTab Timetable = M("timetable", "🗓", "Расписание", "Календарь консультаций и пересдач.");
    private static readonly MenuTab Slots = M("slots", "🧩", "Управление слотами", "Добавление времени, продолжительность приёма, количество мест.");
    private static readonly MenuTab BookingList = M("booking-list", "📋", "Список записей", "Студенты, время записи, статусы.");
    private static readonly MenuTab Reception = M("reception", "✅", "Управление приёмом", "Подтверждение посещения, отметка неявки, отмена и перенос приёма.");

    // Бассейн
    private static readonly MenuTab PoolSessions = M("pool-sessions", "🏊", "Расписание сеансов", "Сеансы по расписанию и количество мест.");
    private static readonly MenuTab PoolVisitors = M("pool-visitors", "📋", "Список записавшихся", "Кто записан на сеанс.");
    private static readonly MenuTab PoolAttendance = M("pool-attendance", "✅", "Посещения и неявки", "Контроль посещений и отметка неявок.");

    // Автобус
    private static readonly MenuTab BusTrips = M("bus-trips", "🚌", "Рейсы", "Рейсы и количество свободных мест.");
    private static readonly MenuTab BusPassengers = M("bus-passengers", "🧍", "Пассажиры", "Список пассажиров, подтверждение посадки.");
    private static readonly MenuTab BusSchedule = M("bus-schedule", "🗓", "Управление расписанием", "Расписание и отмена рейсов.");

    // Техподдержка
    private static readonly MenuTab SupportHome = M("support-home", "🏠", "Главная", "Сводка по обращениям и состоянию системы.");
    private static readonly MenuTab SupportInbox = M("support-inbox", "📨", "Обращения", "Общий список заявок: ответить, закрыть или передать администратору.");
    private static readonly MenuTab BookingCheck = M("booking-check", "🔍", "Проверка записей", "История записи и технические сбои.");
    private static readonly MenuTab AuditView = M("audit", "📜", "Журнал действий", "Кто, когда и какие изменения выполнял.");

    // Администратор
    // Меню администратора — готовый массив.
    private static readonly MenuTab[] Admin =
    {
        M("admin-overview", "🏠", "Главная", "Общая статистика: количество записей, посещений, отмен и неявок."),
        M("admin-users", "👤", "Пользователи", "Список пользователей, поиск, фильтры, карточка пользователя."),
        M("admin-roles", "🛡", "Управление ролями", "Назначение прав и изменение ролей."),
        M("admin-departments", "🏢", "Подразделения", "Добавление, редактирование и удаление."),
        M("admin-services", "🧰", "Услуги", "Создание и настройка доступных услуг."),
        M("admin-schedules", "🗓", "Расписания", "Управление временными слотами и правилами записи."),
        M("admin-staff", "💼", "Сотрудники", "Назначение сотрудников подразделениям и услугам."),
        M("admin-reputation", "⭐", "Репутация", "Изменение баллов, исправление ошибочных отметок."),
        M("admin-restrictions", "⛔", "Ограничения", "Просмотр и снятие ограничений."),
        M("admin-requests", "📨", "Обращения", "Рассмотрение спорных заявок и ошибок репутации."),
        M("admin-audit", "📜", "Журнал действий", "Кто, когда и какие изменения выполнял."),
    };

    // Чтение и возврат вкладок в зависимости от роли
    // Главная функция: по категории пользователя возвращает его вкладки.
    // Это и есть "одна роль Сотрудник, но разные функции": роль у всех сотрудников Staff, а меню зависит от категории
    // (преподаватель — слоты и записавшиеся, сотрудник столовой — живая очередь, техподдержка — обращения).
    // Вкладка "Уведомления" есть и у преподавателя и сотрудников — там видно, что кто-то записался.
    public static IReadOnlyList<MenuTab> For(string role, string category) => category switch
    {
        "Administrator" => Admin,
        "Student" => new[] { StudentHome, Book, MyTicket, MyBookings, Reputation, Notifications, Support },
        "Headman" => new[] { StudentHome, Book, MyTicket, MyBookings, GroupRequests, UrgentRequests, Reputation, Notifications, Support },
        "Teacher" => new[] { TeacherHome, Timetable, Slots, BookingList, Reception, Notifications, Book, MyBookings },
        "AdminStaff" or "CanteenStaff" => new[] { StaffHome, LiveQueue, CurrentVisitor, QueueControl, Availability, StaffRequests, Notifications },
        "PoolStaff" => new[] { StaffHome, PoolSessions, PoolVisitors, PoolAttendance, Notifications },
        "BusDriver" => new[] { StaffHome, BusTrips, BusPassengers },
        "BusDispatcher" => new[] { StaffHome, BusTrips, BusPassengers, BusSchedule },
        "SysAdmin" => new[] { SupportHome, SupportInbox, BookingCheck, AuditView },
        _ => new[] { StaffHome },
    };

    // Перевод ролей в текст
    // Русское название категории для шапки окна.
    public static string CategoryTitle(string category) => category switch
    {
        "Administrator" => "Администратор сервиса",
        "Student" => "Студент",
        "Headman" => "Староста",
        "Teacher" => "Преподаватель",
        "AdminStaff" => "Сотрудник администрации",
        "CanteenStaff" => "Сотрудник столовой и раздевалки",
        "PoolStaff" => "Сотрудник бассейна",
        "BusDriver" => "Водитель автобуса",
        "BusDispatcher" => "Диспетчер автобуса",
        "SysAdmin" => "Системный администратор",
        _ => category,
    };
}
