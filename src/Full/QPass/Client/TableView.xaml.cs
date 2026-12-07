using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace QPass.Client;

// Универсальная вкладка-таблица: список с сервера + кнопки действий (формы, подтверждения)
// Универсальная вкладка-таблица. Получает TableConfig (из TabConfigs.cs) и сама:
//   1) строит кнопки над таблицей;  2) загружает строки с сервера;  3) выполняет действия кнопок.
// Разные вкладки отличаются только конфигурацией.
public partial class TableView : UserControl
{
    private readonly UserSession _session;
    private readonly TableConfig _config;
    // Поле поиска (появляется, если в конфигурации Search = true).
    private readonly TextBox _searchBox = new() { Width = 220, Height = 38, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };

    public TableView(UserSession session, TableConfig config)
    {
        InitializeComponent();
        _session = session;
        _config = config;
        BuildToolbar();
        Loaded += async (_, _) => await LoadAsync();
    }

    // Кнопки: поиск, «Обновить» и действия вкладки
    // Строим панель кнопок в коде: поиск, "Обновить" и кнопки действий этой вкладки.
    private void BuildToolbar()
    {
        if (_config.Search)
        {
            _searchBox.KeyDown += async (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) await LoadAsync(); };
            Toolbar.Children.Add(_searchBox);
            Toolbar.Children.Add(MakeButton("Найти", async () => await LoadAsync()));
        }
        Toolbar.Children.Add(MakeButton("Обновить", async () => await LoadAsync()));

        foreach (var action in _config.Actions)
        {
            // Копия переменной цикла: так каждая кнопка запоминает именно своё действие (замыкание).
            var a = action;
            Toolbar.Children.Add(MakeButton(a.Title, async () => await RunActionAsync(a)));
        }
    }

    // Создание одной кнопки в стиле ChipButton (стиль описан в App.xaml).
    private static Button MakeButton(string text, Func<Task> onClick)
    {
        var button = new Button
        {
            Content = text, Height = 38, Margin = new Thickness(0, 0, 8, 8),
            Style = (Style)Application.Current.FindResource("ChipButton"),
        };
        button.Click += async (_, _) => await onClick();
        return button;
    }

    // Загрузка таблицы с сервера
    // Загрузка таблицы. Если введён поиск, добавляем параметр ?q=... к адресу (EscapeDataString безопасно кодирует текст).
    private async Task LoadAsync()
    {
        try
        {
            var path = _config.ListPath;
            if (_config.Search && _searchBox.Text.Trim().Length > 0)
                path += (path.Contains('?') ? "&" : "?") + "q=" + Uri.EscapeDataString(_searchBox.Text.Trim());

            var data = await ApiClient.GetAsync<TableData>(path, _session.Token);
            ShowTable(data);
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }

    // Показ таблицы: строки с сервера складываем в DataTable (служебный столбец id + столбцы с сервера),
    // DataGrid в TableView.xaml показывает его. id нужен, чтобы знать, какая строка выбрана.
    private void ShowTable(TableData data)
    {
        // Таблица данных: служебный столбец id + столбцы с сервера
        var table = new DataTable();
        table.Columns.Add("id");
        foreach (var c in data.Columns) table.Columns.Add(c.Key);

        foreach (var r in data.Rows)
        {
            var row = table.NewRow();
            row["id"] = r.GetValueOrDefault("id") ?? "";
            foreach (var c in data.Columns) row[c.Key] = r.GetValueOrDefault(c.Key) ?? "";
            table.Rows.Add(row);
        }

        // Длинный текст переносится на следующую строку
        var wrap = new Style(typeof(TextBlock));
        wrap.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        wrap.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(4, 6, 4, 6)));

        Table.Columns.Clear();
        foreach (var c in data.Columns)
        {
            Table.Columns.Add(new DataGridTextColumn
            {
                Header = c.Title, Binding = new Binding($"[{c.Key}]"), ElementStyle = wrap, MaxWidth = 380,
            });
        }

        Table.ItemsSource = table.DefaultView;
        EmptyText.Visibility = data.Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Выполнение действия: форма или подтверждение, затем запрос к серверу
    // Нажатие на кнопку действия:
    //   1) если нужна строка — проверяем, что она выбрана (берём её id);
    //   2) если есть поля — показываем форму (FormDialog), иначе при необходимости спрашиваем подтверждение;
    //   3) отправляем POST на сервер (в адресе {id} заменяется на номер строки);
    //   4) показываем сообщение сервера и перезагружаем таблицу.
    private async Task RunActionAsync(TableAction action)
    {
        string? id = null;
        if (action.NeedsRow)
        {
            id = (Table.SelectedItem as DataRowView)?["id"]?.ToString();
            if (string.IsNullOrEmpty(id))
            {
                Ui.Error("Выберите строку в таблице.");
                return;
            }
        }

        var body = new Dictionary<string, string>();
        if (action.Fields is { Length: > 0 })
        {
            var fields = await ResolveFieldsAsync(action.Fields);
            if (fields == null) return;

            var dialog = new FormDialog(action.Title, fields) { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() != true) return;
            body = dialog.Values;
        }
        else if (action.Confirm != null && !Ui.Confirm(action.Confirm))
        {
            return;
        }

        try
        {
            var result = await ApiClient.PostAsync<ActionResult>(action.Path.Replace("{id}", id ?? ""), _session.Token, body);
            // Отмена (талона или слота сотрудником) сопровождается звуком отмены
            if (action.Path.Contains("/cancel")) Ui.PlayCancel();
            if (!string.IsNullOrEmpty(result.Message)) Ui.Info(result.Message);
            await LoadAsync();
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }

    // Загружает варианты для выпадающих полей
    // Для полей-списков с адресом (OptionsPath) загружаем варианты с сервера перед показом формы.
    private async Task<List<ResolvedField>?> ResolveFieldsAsync(FormField[] fields)
    {
        var result = new List<ResolvedField>();
        try
        {
            foreach (var f in fields)
            {
                List<OptionInfo>? options = f.Options?.ToList();
                if (f.OptionsPath != null)
                    options = await ApiClient.GetAsync<List<OptionInfo>>(f.OptionsPath, _session.Token);
                result.Add(new ResolvedField(f, options));
            }
            return result;
        }
        catch (ApiException ex)
        {
            Ui.Error(ex.Message);
            return null;
        }
    }
}
