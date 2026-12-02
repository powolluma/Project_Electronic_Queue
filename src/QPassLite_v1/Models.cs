namespace QPass.Client;

// Вкладка в меню
public class MenuTab
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Icon { get; set; } = "";
    public string Description { get; set; } = "";
}

// Сессия пользователя
public class UserSession
{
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
