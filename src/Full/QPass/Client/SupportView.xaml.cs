using System.Windows;
using System.Windows.Controls;

namespace QPass.Client;

// Вкладка «Техподдержка»: создание обращения и список своих обращений
// Вкладка "Техподдержка": форма нового обращения и список своих обращений с ответами.
public partial class SupportView : UserControl
{
    private readonly UserSession _session;

    public SupportView(UserSession session)
    {
        InitializeComponent();
        _session = session;

        // Заполняем список категорий и выбираем первую.
        CategoryBox.ItemsSource = Ui.SupportCategories;
        CategoryBox.SelectedIndex = 0;
        Loaded += async (_, _) => await LoadAsync();
    }

    // Список обращений пользователя
    // Список обращений: каждое превращаем в несколько строк текста (номер, категория, статус, ответ).
    private async Task LoadAsync()
    {
        try
        {
            var items = await ApiClient.GetAsync<List<SupportInfo>>("/api/support", _session.Token);
            RequestList.ItemsSource = items.Select(r =>
                $"№{r.Id} · {Ui.SupportCategory(r.Category)} · {r.CreatedAt:dd.MM HH:mm}\n" +
                $"Статус: {Ui.SupportStatus(r.Status)}" +
                (string.IsNullOrEmpty(r.Response) ? "" : $"\nОтвет: {r.Response}")).ToList();
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }

    // Отправка обращения
    // Отправка обращения. Текст проверяет сервер (минимальная длина и т.д.).
    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (CategoryBox.SelectedItem is not CategoryItem category) return;
        try
        {
            var created = await ApiClient.PostAsync<SupportInfo>("/api/support", _session.Token,
                new { category = category.Key, description = DescriptionBox.Text });
            Ui.Info($"Обращение №{created.Id} создано.");
            DescriptionBox.Clear();
            await LoadAsync();
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }
}
