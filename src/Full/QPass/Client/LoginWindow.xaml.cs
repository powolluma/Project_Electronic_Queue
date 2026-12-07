using System.Windows;

namespace QPass.Client;

// Окно входа. Устройство WPF-окна: внешний вид описан в LoginWindow.xaml (кнопки, поля), а поведение — здесь.
// Элементы из XAML с именем x:Name (LoginBox, PasswordInput, ErrorText...) доступны в этом файле как обычные переменные.
// Обработчики нажатий (Click="LoginButton_Click") тоже подключаются в XAML.
public partial class LoginWindow : Window
{
    // InitializeComponent() строит окно из XAML — всегда первая строка конструктора. Loaded — когда окно открылось, ставим курсор в поле логина.
    public LoginWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => LoginBox.Focus();
    }

    // Кнопка авторизации
    // Кнопка "Войти". async void — особый случай: так пишутся обработчики событий.
    // await — "подожди ответ сервера, не замораживая окно".
    private async void LoginButton_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;

        var login = LoginBox.Text.Trim();
        var password = PasswordInput.Password;
        if (login.Length == 0 || password.Length == 0)
        {
            ShowError("Введите логин и пароль.");
            return;
        }

        // Проверка логина и пароля на сервере
        LoginButton.IsEnabled = false;
        // Отправляем логин и пароль на сервер. Метод возвращает пару: либо сессию (успех), либо текст ошибки.
        var (session, error) = await ApiClient.LoginAsync(login, password);
        LoginButton.IsEnabled = true;
        if (session == null)
        {
            ShowError(error ?? "Неверный логин или пароль.");
            return;
        }

        // Успех: открываем главное окно и закрываем окно входа.
        new MainWindow(session).Show();
        Close();
    }

    // Кнопки ролей 
    // Кнопки "Студент / Староста / Преподаватель / Сотрудник / Администратор" — быстрый вход для демонстрации: подставляют тестовый логин (он в Tag кнопки) и общий тестовый пароль.
    private void RoleChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string login })
        {
            LoginBox.Text = login;
            PasswordInput.Password = ApiClient.DevPassword;
            ErrorText.Visibility = Visibility.Collapsed;
            LoginButton.Focus();
        }
    }

    // Ошибка
    // Показать красный текст ошибки под полями.
    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
