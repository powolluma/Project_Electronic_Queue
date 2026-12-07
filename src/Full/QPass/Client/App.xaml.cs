using System.Windows;
using System.Windows.Media.Imaging;

namespace QPass.Client;

// App — сама программа. "partial" значит, что класс состоит из двух половин: эта (на C#) и App.xaml (оформление).
// StartupUri="LoginWindow.xaml" в App.xaml говорит, что при запуске первым открывается окно входа.
public partial class App : Application
{
    // Иконка приложения: логотип из папки Assets ставится в заголовок и на панель задач каждого окна
    // Картинка-иконка: берём logo.png, вшитый в программу (pack://application:,,,/ — адрес ресурса внутри .exe).
    // Создаётся при первом обращении (Lazy), когда программа уже запущена.
    private static readonly Lazy<BitmapFrame> Logo = new(() => BitmapFrame.Create(new Uri("pack://application:,,,/Assets/logo.png")));

    // Конструктор — выполняется один раз при запуске программы.
    public App()
    {
        // Обработчик срабатывает при открытии любого окна (вход, главное, диалоги)
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Window { Icon: null } window) window.Icon = Logo.Value;
        }));
    }
}
