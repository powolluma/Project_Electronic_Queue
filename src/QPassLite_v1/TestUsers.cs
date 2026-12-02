namespace QPass.Client;


// Тестовые пользователи
public static class TestUsers
{
    public const string Password = "123456";

    private static readonly (string Login, string Name, string Role, string Category, string? Dept, string? Group)[] All =
    {
        ("admin",      "Администратор сервиса",   "Admin",   "Administrator", null,                     null),
        ("support",    "Системный администратор", "Staff",   "SysAdmin",      "Техподдержка",           null),
        ("teacher1",   "Ирина Петровна",          "Staff",   "Teacher",       "Преподаватели",          null),
        ("teacher2",   "Пётр Сергеевич",          "Staff",   "Teacher",       "Преподаватели",          null),
        ("adminstaff", "Сотрудник учебной части", "Staff",   "AdminStaff",    "Администрация",          null),
        ("canteen1",   "Сотрудник столовой",      "Staff",   "CanteenStaff",  "Столовая",               null),
        ("pool1",      "Сотрудник бассейна",      "Staff",   "PoolStaff",     "Бассейн",                null),
        ("dispatcher", "Диспетчер автобуса",      "Staff",   "BusDispatcher", "Корпоративный автобус",  null),
        ("student1",   "Студент Первый",          "Student", "Student",       null,                     "РПО 24/1"),
        ("student2",   "Студент Второй",          "Student", "Student",       null,                     "РПО 24/1"),
        ("headman1",   "Староста Группы",         "Student", "Headman",       null,                     "РПО 24/1"),
    };

    // Возврат логинов
    public static IEnumerable<string> Logins => All.Select(u => u.Login);

    // Подбор пароля
    public static UserSession? TryLogin(string login, string password)
    {
        // Проверка пароля
        if (password != Password) return null;
        // Перебор пользователей
        foreach (var u in All)
        {
            // Если пароль не совпал
            if (!string.Equals(u.Login, login, StringComparison.OrdinalIgnoreCase)) continue;
            // Создание сессии пользователя
            return new UserSession
            {
                FullName = u.Name, Login = u.Login, Role = u.Role, Category = u.Category,
                CategoryTitle = MenuCatalog.CategoryTitle(u.Category),
                Department = u.Dept, StudyGroup = u.Group,
                Menu = MenuCatalog.For(u.Role, u.Category).ToList(),
            };
        }
        return null;
    }
}
