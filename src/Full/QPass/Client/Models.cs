namespace QPass.Client;

// Вкладка в меню
// КАК ЧИТАТЬ ЭТОТ ФАЙЛ
// Здесь только "формы" данных — классы без логики. Запись "string Key { get; set; } = "";" значит:
// свойство Key (текст), которое можно читать (get) и менять (set), по умолчанию пустая строка.
//
// Вкладка бокового меню. Key — внутреннее имя (по нему MainWindow выбирает экран), Icon — эмодзи, Description — подпись под заголовком.
public class MenuTab
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Icon { get; set; } = "";
    public string Description { get; set; } = "";
}

// Сессия пользователя
// Сессия — всё, что клиент знает о вошедшем пользователе. Создаётся один раз после входа (ApiClient.LoginAsync)
// и передаётся во все экраны. Token — "пропуск", который уходит на сервер с каждым запросом.
// "string?" — знак ? значит, что значения может не быть (null), например у студента нет подразделения.
public class UserSession
{
    public string Token { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Login { get; set; } = "";
    public string Role { get; set; } = "";
    public string Category { get; set; } = "";
    public string CategoryTitle { get; set; } = "";
    public string? Department { get; set; }
    public string? StudyGroup { get; set; }
    public int Reputation { get; set; } = 100;
    public List<MenuTab> Menu { get; set; } = new();
}
