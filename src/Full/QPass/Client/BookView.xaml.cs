using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace QPass.Client;

// Вкладка «Записаться»: подразделение → услуга → дата → время либо электронный талон
// Вкладка "Записаться". Цепочка выбора: подразделение -> услуга -> дата -> время (либо живой талон).
// Каждый выбор вызывает событие SelectionChanged, а в обработчике мы подгружаем следующий список с сервера.
// Внешний вид — в BookView.xaml. Из XAML используются: DeptBox, ServiceBox, DayBox, SlotList, LivePanel, TimePanel.
public partial class BookView : UserControl
{
    private readonly UserSession _session;
    // Каталог (подразделения и услуги) загружаем один раз и держим в памяти.
    private CatalogInfo? _catalog;
    private ServiceInfo? _service;

    public BookView(UserSession session)
    {
        InitializeComponent();
        _session = session;
        // Когда вкладка открылась (Loaded) — загружаем каталог. "(_, _) =>" — лямбда с двумя неиспользуемыми параметрами.
        Loaded += async (_, _) => await LoadCatalogAsync();
    }

    // Список подразделений
    // Загрузка каталога с сервера и заполнение списка подразделений (ItemsSource — "откуда брать элементы списка").
    private async Task LoadCatalogAsync()
    {
        if (_catalog != null) return;
        try
        {
            _catalog = await ApiClient.GetAsync<CatalogInfo>("/api/catalog", _session.Token);
            DeptBox.ItemsSource = _catalog.Departments;
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }

    // Выбрано подразделение: показываем его услуги
    // Выбрано подразделение: показываем только его услуги (LINQ Where — фильтр списка).
    private void DeptBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DeptBox.SelectedItem is not DepartmentInfo dept || _catalog == null) return;
        ServiceBox.ItemsSource = _catalog.Services.Where(s => s.DepartmentId == dept.Id).ToList();
        LivePanel.Visibility = Visibility.Collapsed;
        TimePanel.Visibility = Visibility.Collapsed;
    }

    // Выбрана услуга: талон, время или оба варианта (зависит от режима услуги)
    // Выбрана услуга: режим услуги решает, что показывать — кнопку живого талона, выбор времени или оба варианта.
    private async void ServiceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _service = ServiceBox.SelectedItem as ServiceInfo;
        if (_service == null) return;

        LivePanel.Visibility = _service.Mode is "Ticket" or "Both" ? Visibility.Visible : Visibility.Collapsed;
        TimePanel.Visibility = _service.Mode is "Time" or "Both" ? Visibility.Visible : Visibility.Collapsed;
        if (TimePanel.Visibility == Visibility.Visible)
            await LoadDaysAsync();
    }

    // Даты, на которые есть свободное время
    // Загружаем даты, на которые есть свободные слоты.
    private async Task LoadDaysAsync()
    {
        if (_service == null) return;
        try
        {
            var days = await ApiClient.GetAsync<List<string>>($"/api/services/{_service.Id}/days", _session.Token);
            DayBox.ItemsSource = days.Select(d => new DayItem(DateTime.Parse(d, CultureInfo.InvariantCulture))).ToList();
            SlotList.ItemsSource = null;
            NoTimeText.Visibility = days.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }

    // Выбрана дата: показываем свободные слоты
    // Выбрана дата: загружаем свободное время на этот день.
    private async void DayBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_service == null || DayBox.SelectedItem is not DayItem day) return;
        try
        {
            var path = $"/api/services/{_service.Id}/slots?day={Ui.ApiDate(day.Date)}";
            var slots = await ApiClient.GetAsync<List<SlotInfo>>(path, _session.Token);
            SlotList.ItemsSource = slots.Select(s => new SlotItem(s)).ToList();
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }

    // Запись на выбранное время
    // Кнопка "Записаться": POST /api/tickets/book со слотом.
    // При успехе играет звук успеха (success.mp3) и показывается талон. Преподавателю при этом уходит уведомление (делает сервер).
    // Ошибки правил (лимит записей, нет мест, ограничение) приходят текстом от сервера и показываются как есть.
    private async void Book_Click(object sender, RoutedEventArgs e)
    {
        if (SlotList.SelectedItem is not SlotItem item)
        {
            Ui.Error("Выберите время.");
            return;
        }
        try
        {
            var ticket = await ApiClient.PostAsync<TicketInfo>("/api/tickets/book", _session.Token, new { slotId = item.Slot.Id });
            Ui.PlaySuccess();
            Ui.Info($"Вы записаны.\n\n{Ui.TicketText(ticket)}");
            await LoadDaysAsync();
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }

    // Электронный талон в живую очередь
    // Кнопка "Получить талон": живая очередь без выбора времени. Тоже со звуком успеха.
    private async void Live_Click(object sender, RoutedEventArgs e)
    {
        if (_service == null) return;
        try
        {
            var ticket = await ApiClient.PostAsync<TicketInfo>("/api/tickets/live", _session.Token, new { serviceId = _service.Id });
            Ui.PlaySuccess();
            Ui.Info($"Талон получен.\n\n{Ui.TicketText(ticket)}");
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }
}
