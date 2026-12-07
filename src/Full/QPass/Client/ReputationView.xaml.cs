using System.Windows;
using System.Windows.Controls;

namespace QPass.Client;

// Вкладка «Репутация»
// Вкладка "Репутация": число, уровень, срок записи вперёд, ограничение и история изменений.
public partial class ReputationView : UserControl
{
    private readonly UserSession _session;

    public ReputationView(UserSession session)
    {
        InitializeComponent();
        _session = session;
        Loaded += async (_, _) => await LoadAsync();
    }

    // Берём данные у сервера и раскладываем по полям экрана. Ограничение красим красным (DangerBrush), его отсутствие — зелёным (OkBrush) — это цвета из App.xaml.
    private async Task LoadAsync()
    {
        try
        {
            var rep = await ApiClient.GetAsync<ReputationInfo>("/api/reputation", _session.Token);
            ValueText.Text = rep.Value.ToString();
            LevelText.Text = $"Уровень: {rep.Level}";
            HorizonText.Text = rep.Horizon > 0
                ? $"Запись доступна на {rep.Horizon} дн. вперёд"
                : "Предварительная запись закрыта (доступны только обязательные услуги)";
            RestrictionText.Text = rep.Restriction != null ? $"Ограничение: {rep.Restriction}" : "Ограничений нет";
            RestrictionText.Foreground = rep.Restriction != null
                ? (System.Windows.Media.Brush)FindResource("DangerBrush")
                : (System.Windows.Media.Brush)FindResource("OkBrush");

            HistoryList.ItemsSource = rep.History
                .Select(h => $"{h.At:dd.MM HH:mm}   {h.Delta:+#;-#;0}   {h.Reason}")
                .ToList();
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }
}
