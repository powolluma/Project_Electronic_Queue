using System.Windows;
using System.Windows.Controls;

namespace QPass.Client;

// Вкладки «Мой талон» (только активные) и «Мои записи» (активные + история)
// Вкладки "Мой талон" и "Мои записи". Одно и то же окно: параметр withHistory добавляет список истории.
public partial class TicketsView : UserControl
{
    private readonly UserSession _session;

    public TicketsView(UserSession session, bool withHistory)
    {
        InitializeComponent();
        _session = session;

        var history = withHistory ? Visibility.Visible : Visibility.Collapsed;
        HistoryTitle.Visibility = history;
        HistoryList.Visibility = history;

        Loaded += async (_, _) => await LoadAsync();
    }

    // Загрузка активных талонов и истории
    // Загружаем активные талоны (и историю, если вкладка её показывает). Select превращает каждый талон в TicketItem для показа в списке.
    private async Task LoadAsync()
    {
        try
        {
            var active = await ApiClient.GetAsync<List<TicketInfo>>("/api/tickets/active", _session.Token);
            ActiveList.ItemsSource = active.Select(t => new TicketItem(t)).ToList();
            EmptyText.Visibility = active.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (HistoryList.Visibility == Visibility.Visible)
            {
                var past = await ApiClient.GetAsync<List<TicketInfo>>("/api/tickets/history", _session.Token);
                HistoryList.ItemsSource = past.Select(t => new TicketItem(t)).ToList();
            }
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }

    // Кнопка "Обновить". "=>" вместо тела — короткая запись метода из одной строки.
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    // Отмена: если до приёма меньше 30 минут, нужна причина (решает сотрудник)
    // Отмена записи. Если до приёма меньше 30 минут (NeedsReason), спрашиваем причину: сотрудник решит, уважительная ли она.
    // "is not TicketItem item" — проверка типа: если в списке ничего не выбрано, показываем подсказку и выходим.
    // После успешной отмены играет звук отмены (cancel.mp3).
    private async void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveList.SelectedItem is not TicketItem item)
        {
            Ui.Error("Выберите талон в списке.");
            return;
        }

        var ticket = item.Ticket;
        string? reason = null;
        if (ticket.NeedsReason)
        {
            var dialog = new InputDialog("Поздняя отмена",
                "До приёма меньше 30 минут. Укажите причину: сотрудник решит, уважительная ли она " +
                "(если нет, репутация снизится на 10).") { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() != true) return;
            reason = dialog.Value;
        }
        else if (!Ui.Confirm($"Отменить {ticket.Number}?"))
        {
            return;
        }

        try
        {
            var result = await ApiClient.PostAsync<TicketInfo>($"/api/tickets/{ticket.Id}/cancel", _session.Token, new { reason });
            Ui.PlayCancel();
            Ui.Info(result.Status == "CancelRequested"
                ? "Запрос на отмену отправлен сотруднику."
                : $"Запись {result.Number} отменена.");
            await LoadAsync();
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }

    // Перенос записи на другое время
    // Перенос записи на другое время: открывается диалог выбора даты и слота (RescheduleDialog в Dialogs.cs). Электронный талон перенести нельзя.
    private async void Reschedule_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveList.SelectedItem is not TicketItem item)
        {
            Ui.Error("Выберите запись в списке.");
            return;
        }
        if (item.Ticket.Kind != "Booking")
        {
            Ui.Error("Электронный талон перенести нельзя.");
            return;
        }

        var dialog = new RescheduleDialog(_session, item.Ticket) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.SelectedSlotId == null) return;

        try
        {
            var result = await ApiClient.PostAsync<TicketInfo>($"/api/tickets/{item.Ticket.Id}/reschedule",
                _session.Token, new { slotId = dialog.SelectedSlotId });
            Ui.PlaySuccess();
            Ui.Info($"Запись перенесена.\n\n{Ui.TicketText(result)}");
            await LoadAsync();
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }
}
