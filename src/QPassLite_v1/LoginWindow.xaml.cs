using System.Windows;

namespace QPass.Client;

public partial class LoginWindow : Window
{
    public LoginWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => LoginBox.Focus();
    }

    // Кнопка авторизации
    private void LoginButton_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;

        var login = LoginBox.Text.Trim();
        var password = PasswordInput.Password;
        if (login.Length == 0 || password.Length == 0)
        {
            ShowError("Введите логин и пароль.");
            return;
        }

        var session = TestUsers.TryLogin(login, password);
        if (session == null)
        {
            ShowError("Неверный логин или пароль.");
            return;
        }

        new MainWindow(session).Show();
        Close();
    }

    // Кнопки ролей 
    private void RoleChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string login })
        {
            LoginBox.Text = login;
            PasswordInput.Password = TestUsers.Password;
            ErrorText.Visibility = Visibility.Collapsed;
            LoginButton.Focus();
        }
    }

    // Ошибка
    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
