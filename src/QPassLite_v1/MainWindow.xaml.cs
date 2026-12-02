using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace QPass.Client;

public partial class MainWindow : Window
{
    private readonly UserSession _session;

    public MainWindow(UserSession session)
    {
        InitializeComponent();
        _session = session;

        UserNameText.Text = session.FullName;
        UserRoleText.Text = session.CategoryTitle;
        InitialsText.Text = Initials(session.FullName);
        UserExtraText.Text = BuildExtra(session);
        UserExtraText.Visibility = string.IsNullOrEmpty(UserExtraText.Text) ? Visibility.Collapsed : Visibility.Visible;
        DateText.Text = DateTime.Now.ToString("d MMMM yyyy", new CultureInfo("ru-RU"));

        MenuList.ItemsSource = session.Menu;
        if (session.Menu.Count > 0)
            MenuList.SelectedIndex = 0;
    }

    private void MenuList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MenuList.SelectedItem is not MenuTab tab) return;

        PageTitle.Text = tab.Title;
        PageSubtitle.Text = tab.Description;
        PageIcon.Text = tab.Icon;
        PlaceholderTitle.Text = tab.Title;
        PlaceholderText.Text = tab.Description;
    }

    private void Logout_Click(object sender, RoutedEventArgs e)
    {
        new LoginWindow().Show();
        Close();
    }

    private static string Initials(string fullName)
    {
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "?",
            1 => parts[0][..1].ToUpperInvariant(),
            _ => (parts[0][..1] + parts[1][..1]).ToUpperInvariant(),
        };
    }

    private static string BuildExtra(UserSession s)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(s.StudyGroup)) lines.Add($"Группа: {s.StudyGroup}");
        if (!string.IsNullOrWhiteSpace(s.Department)) lines.Add(s.Department!);
        if (s.Role == "Student") lines.Add($"Репутация: {s.Reputation}");
        return string.Join("\n", lines);
    }
}
