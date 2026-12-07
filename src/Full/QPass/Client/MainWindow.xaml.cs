using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace QPass.Client;

// Главное окно: слева меню вкладок, справа — экран выбранной вкладки.
// Меню зависит от роли пользователя (см. MenuCatalog.cs). Сами экраны — отдельные UserControl (BookView, TicketsView, TableView...).
public partial class MainWindow : Window
{
    // Поле класса: кто вошёл. readonly — присваивается один раз в конструкторе. Подчёркивание в начале — просто принятое обозначение полей.
    private readonly UserSession _session;

    private readonly DispatcherTimer _alertTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly HashSet<int> _alerted = new();   // уже услышанные уведомления
    private bool _alertsPrimed;                       // первый опрос — молча
    private bool _alertBusy;

    // Конструктор получает сессию от окна входа и заполняет шапку (имя, роль, группа, дата) и меню.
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

        _alertTimer.Tick += async (_, _) => await CheckAlertsAsync();
        _alertTimer.Start();
        Closed += (_, _) => _alertTimer.Stop();   // при выходе таймер должен остановиться
        _ = CheckAlertsAsync();
    }


    private async Task CheckAlertsAsync()
    {
        if (_alertBusy) return;
        _alertBusy = true;
        try
        {
            var list = await ApiClient.GetAsync<List<AlertInfo>>("/api/notifications/alerts", _session.Token);
            var hasNew = false;
            foreach (var a in list)
                if (_alerted.Add(a.Id)) hasNew = true;

            if (hasNew && _alertsPrimed) Ui.PlayAlert();
            _alertsPrimed = true;
        }
        catch (ApiException) {

        }
        finally { _alertBusy = false; }
    }

    // Пользователь выбрал вкладку в меню: обновляем заголовок и подставляем нужный экран.
    private void MenuList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MenuList.SelectedItem is not MenuTab tab) return;

        PageTitle.Text = tab.Title;
        PageSubtitle.Text = tab.Description;
        PageIcon.Text = tab.Icon;
        PlaceholderTitle.Text = tab.Title;
        PlaceholderText.Text = tab.Description;

        // Если для вкладки есть экран — показываем его, иначе заглушку
        var view = CreateView(tab.Key);
        PageHost.Content = view;
        PageHost.Visibility = view != null ? Visibility.Visible : Visibility.Collapsed;
        PlaceholderPanel.Visibility = view != null ? Visibility.Collapsed : Visibility.Visible;
    }

    // Экраны готовых вкладок
    // Выбор экрана по ключу вкладки. "key switch { ... }" — switch-выражение: значение => результат.
    // Для особых вкладок есть свои экраны, все остальные — универсальная таблица TableView, настроенная в TabConfigs.cs.
    // Если экрана нет, вернётся null — тогда показывается заглушка с описанием.
    private UserControl? CreateView(string key) => key switch
    {
        // "Обзор" / "Главная" — один экран для всех ролей (содержимое приходит с сервера)
        "student-home" or "staff-home" or "teacher-home" or "support-home" or "admin-overview" => new DashboardView(_session, OpenTab),
        "book" => new BookView(_session),
        "my-ticket" => new TicketsView(_session, false),
        "my-bookings" => new TicketsView(_session, true),
        "reputation" => new ReputationView(_session),
        "support" => new SupportView(_session),
        // Остальные вкладки — таблицы с кнопками действий (см. TabConfigs.cs)
        _ => TabConfigs.For(key, _session) is { } config ? new TableView(_session, config) : null,
    };

    // Открыть вкладку по ключу (для кнопок "Быстрые действия" на обзоре)
    private void OpenTab(string key)
    {
        if (key == "rules")
        {
            Ui.Info("• Одновременно можно иметь одну активную запись, и не больше одной записи в день.\n" +
                    "• Бесплатная отмена — не позднее чем за 30 минут до приёма.\n" +
                    "• Опоздание допускается до 10 минут.\n" +
                    "• Репутация от 0 до 100: +10 за приём вовремя, −10 за позднюю отмену без уважительной причины, −20 за неявку.\n" +
                    "• Чем выше репутация, тем дальше вперёд можно записываться: от 80 — на 14 дней, от 50 — на 7, от 20 — на 3.",
                    "Правила записи");
            return;
        }
        var tab = _session.Menu.FirstOrDefault(t => t.Key == key);
        if (tab != null) MenuList.SelectedItem = tab;
    }

    // Привязка Telegram: сервер выдаёт одноразовый код, его нужно отправить боту
    // Кнопка "Привязать Telegram": просим у сервера одноразовый код и показываем его. Код нужно отправить боту.
    private async void Telegram_Click(object sender, RoutedEventArgs e)
    {
        var (code, error) = await ApiClient.GetTelegramCodeAsync(_session.Token);
        if (code == null)
        {
            MessageBox.Show(error ?? "Не удалось получить код.", "Telegram", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        MessageBox.Show($"Ваш код: {code}\n\nОтправьте его боту QPass в Telegram.\nКод действует 10 минут.",
            "Привязка Telegram", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // Выход: открываем окно входа заново, это окно закрываем.
    private void Logout_Click(object sender, RoutedEventArgs e)
    {
        new LoginWindow().Show();
        Close();
    }

    // Инициалы для кружка с аватаром: "Иван Петров" -> "ИП".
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

    // Дополнительные строки под именем: группа, подразделение, репутация (репутация только у студентов).
    private static string BuildExtra(UserSession s)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(s.StudyGroup)) lines.Add($"Группа: {s.StudyGroup}");
        if (!string.IsNullOrWhiteSpace(s.Department)) lines.Add(s.Department!);
        if (s.Role == "Student") lines.Add($"Репутация: {s.Reputation}");
        return string.Join("\n", lines);
    }
}
