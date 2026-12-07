using System.Windows;
using System.Windows.Controls;

namespace QPass.Client;

// Небольшие окна, которые строятся в коде

// Запрос текста (например, причина поздней отмены)
// Небольшие окна, построенные кодом (без XAML): всё создаётся командами new ...
// Диалог открывается так: new InputDialog(...).ShowDialog() — выполнение ждёт, пока окно не закроют.
// DialogResult = true означает "пользователь нажал кнопку".
//
// Запрос одной строки текста (например, причина поздней отмены).
public class InputDialog : Window
{
    private readonly TextBox _box = new() { Margin = new Thickness(0, 10, 0, 14), Height = 70, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true };
    public string Value => _box.Text.Trim();

    public InputDialog(string title, string prompt)
    {
        Title = title;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;

        var ok = new Button { Content = "Отправить", Style = (Style)Application.Current.FindResource("ChipButton"), Width = 140, HorizontalAlignment = HorizontalAlignment.Left, IsDefault = false };
        ok.Click += (_, _) =>
        {
            if (Value.Length == 0) return;
            DialogResult = true;
        };

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(_box);
        panel.Children.Add(ok);
        Content = panel;
        Loaded += (_, _) => _box.Focus();
    }
}

// Выбор нового времени для переноса записи
// Диалог переноса записи: выбор новой даты и свободного времени.
public class RescheduleDialog : Window
{
    private readonly UserSession _session;
    private readonly TicketInfo _ticket;
    private readonly ComboBox _days = new() { Margin = new Thickness(0, 6, 0, 12), Height = 36 };
    private readonly ListBox _slots = new() { Height = 150, Margin = new Thickness(0, 6, 0, 14) };

    // Выбранный слот (null, если окно закрыли без выбора)
    public int? SelectedSlotId { get; private set; }

    public RescheduleDialog(UserSession session, TicketInfo ticket)
    {
        _session = session;
        _ticket = ticket;

        Title = "Перенос записи";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;

        var ok = new Button { Content = "Перенести", Style = (Style)Application.Current.FindResource("ChipButton"), Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
        ok.Click += (_, _) =>
        {
            if (_slots.SelectedItem is not SlotItem item) return;
            SelectedSlotId = item.Slot.Id;
            DialogResult = true;
        };

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = $"Новая дата для записи {ticket.Number}" });
        panel.Children.Add(_days);
        panel.Children.Add(new TextBlock { Text = "Время" });
        panel.Children.Add(_slots);
        panel.Children.Add(ok);
        Content = panel;

        _days.SelectionChanged += async (_, _) => await LoadSlotsAsync();
        Loaded += async (_, _) => await LoadDaysAsync();
    }

    // Даты, на которые есть свободные слоты этой услуги.
    private async Task LoadDaysAsync()
    {
        try
        {
            var days = await ApiClient.GetAsync<List<string>>($"/api/services/{_ticket.Service.Id}/days", _session.Token);
            _days.ItemsSource = days.Select(d => new DayItem(DateTime.Parse(d))).ToList();
            if (days.Count == 0) Ui.Info("Свободного времени для переноса нет.");
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }

    // Свободное время выбранного дня; параметр exclude исключает слот, в котором запись уже стоит.
    private async Task LoadSlotsAsync()
    {
        if (_days.SelectedItem is not DayItem day) return;
        try
        {
            var path = $"/api/services/{_ticket.Service.Id}/slots?day={Ui.ApiDate(day.Date)}&exclude={_ticket.SlotId}";
            var slots = await ApiClient.GetAsync<List<SlotInfo>>(path, _session.Token);
            _slots.ItemsSource = slots.Select(s => new SlotItem(s)).ToList();
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }
}

// Форма из набора полей (универсальная: используется для всех действий на вкладках-таблицах)
// Универсальная форма: по списку полей сама создаёт поля ввода и собирает введённые значения в словарь Values (ключ поля -> значение).
public class FormDialog : Window
{
    private readonly List<(ResolvedField Field, Control Control)> _controls = new();

    // Введённые значения по ключам полей
    public Dictionary<string, string> Values { get; } = new();

    public FormDialog(string title, List<ResolvedField> fields)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 680;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;

        var panel = new StackPanel { Margin = new Thickness(20) };
        foreach (var f in fields)
        {
            panel.Children.Add(new TextBlock { Text = f.Field.Label, Margin = new Thickness(0, 10, 0, 4), TextWrapping = TextWrapping.Wrap });
            var control = CreateControl(f);
            _controls.Add((f, control));
            panel.Children.Add(control);
        }

        var ok = new Button
        {
            Content = "Готово", Style = (Style)Application.Current.FindResource("ChipButton"),
            Width = 150, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 20, 0, 0),
        };
        ok.Click += (_, _) =>
        {
            foreach (var (field, control) in _controls)
                Values[field.Field.Key] = ReadValue(field, control);
            DialogResult = true;
        };
        panel.Children.Add(ok);

        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    // Для каждого вида поля создаём подходящий элемент: список, календарь, многострочное или обычное поле.
    private static Control CreateControl(ResolvedField f)
    {
        switch (f.Field.Kind)
        {
            case FieldKind.Combo:
                var combo = new ComboBox { Height = 34, ItemsSource = f.Options };
                var index = f.Options?.FindIndex(o => o.Id == f.Field.Default) ?? -1;
                combo.SelectedIndex = index >= 0 ? index : 0;
                return combo;

            case FieldKind.Date:
                return new DatePicker { Height = 34, SelectedDate = DateTime.Today.AddDays(1) };

            case FieldKind.Multiline:
                return new TextBox { Height = 70, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, Text = f.Field.Default ?? "" };

            default:
                return new TextBox { Height = 34, VerticalContentAlignment = VerticalAlignment.Center, Text = f.Field.Default ?? "" };
        }
    }

    // Читаем значение из элемента: у списка — id выбранного варианта, у календаря — дата в формате год-месяц-день, у текста — сам текст.
    private static string ReadValue(ResolvedField f, Control control) => control switch
    {
        ComboBox c => (c.SelectedItem as OptionInfo)?.Id ?? "",
        DatePicker d => d.SelectedDate?.ToString("yyyy-MM-dd") ?? "",
        TextBox t => t.Text.Trim(),
        _ => "",
    };
}
