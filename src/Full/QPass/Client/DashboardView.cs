using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace QPass.Client;

// Вкладка "Обзор" / "Главная": одинаково выглядит у всех ролей, отличается только содержимое.
// Сервер присылает готовую "витрину" (OverviewInfo): заголовок, плитки с числами, таблицу, боковые блоки и кнопки.
// Окно целиком строится кодом (без XAML): мы создаём элементы командами new ... и добавляем их в Children.
public class DashboardView : UserControl
{
    private readonly UserSession _session;
    private readonly Action<string> _open;       // функция "открой вкладку с таким ключом" (её даёт MainWindow)
    private readonly StackPanel _root = new() { Margin = new Thickness(4) };

    public DashboardView(UserSession session, Action<string> open)
    {
        _session = session;
        _open = open;
        Content = new ScrollViewer { Content = _root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Loaded += async (_, _) => await LoadAsync();
    }

    // Загрузка данных с сервера (GET /api/overview) и построение экрана
    private async Task LoadAsync()
    {
        try
        {
            var data = await ApiClient.GetAsync<OverviewInfo>("/api/overview", _session.Token);
            Build(data);
        }
        catch (ApiException ex) { Ui.Error(ex.Message); }
    }

    // Сборка экрана: заголовок -> плитки -> основная часть
    private void Build(OverviewInfo d)
    {
        _root.Children.Clear();

        _root.Children.Add(new TextBlock { Text = d.Title, FontSize = 32, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
        _root.Children.Add(new TextBlock
        {
            Text = d.Subtitle, FontSize = 13, Foreground = Res("MutedBrush"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 18),
        });

        // Плитки с числами в один ряд
        if (d.Tiles.Count > 0)
        {
            var tiles = new UniformGrid { Columns = d.Tiles.Count, Margin = new Thickness(0, 0, 0, 14) };
            foreach (var t in d.Tiles) tiles.Children.Add(TileCard(t));
            _root.Children.Add(tiles);
        }

        if (d.Layout == "cards") BuildCards(d);
        else BuildDashboard(d);
    }

    // Вид для студента: две крупные карточки и широкие кнопки под ними
    private void BuildCards(OverviewInfo d)
    {
        var cards = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 14) };
        foreach (var p in d.Panels) cards.Children.Add(Card(PanelContent(p, 22), new Thickness(0, 0, 12, 0)));
        _root.Children.Add(cards);

        var buttons = new UniformGrid { Columns = Math.Max(1, d.Actions.Count) };
        foreach (var a in d.Actions)
            buttons.Children.Add(ActionButton(a, 64, new Thickness(0, 0, 12, 0)));
        _root.Children.Add(buttons);
    }

    // Вид для сотрудников и администратора: слева таблица, справа боковые блоки и "Быстрые действия"
    private void BuildDashboard(OverviewInfo d)
    {
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });

        if (d.Table != null)
        {
            var table = Card(TableContent(d.Table), new Thickness(0, 0, 14, 0));
            Grid.SetColumn(table, 0);
            body.Children.Add(table);
        }

        var right = new StackPanel();
        foreach (var p in d.Panels) right.Children.Add(Card(PanelContent(p, 17), new Thickness(0)));
        if (d.Actions.Count > 0)
        {
            var box = new StackPanel();
            box.Children.Add(Title("Быстрые действия", 17));
            foreach (var a in d.Actions) box.Children.Add(ActionButton(a, 40, new Thickness(0, 0, 0, 8)));
            right.Children.Add(Card(box, new Thickness(0)));
        }
        Grid.SetColumn(right, 1);
        body.Children.Add(right);
        _root.Children.Add(body);
    }

    // ---------- Кирпичики экрана ----------

    // Белая карточка с рамкой и скруглёнными углами
    private static Border Card(UIElement content, Thickness margin) => new()
    {
        Background = Brushes.White, BorderBrush = Res("LineBrush"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(16), Padding = new Thickness(18),
        Margin = new Thickness(margin.Left, margin.Top, margin.Right, margin.Bottom + 12), Child = content,
    };

    // Плитка: крупное число и подпись
    private static Border TileCard(OverviewTile t)
    {
        var box = new StackPanel();
        box.Children.Add(new TextBlock { Text = t.Value, FontSize = 30, FontWeight = FontWeights.Bold });
        box.Children.Add(new TextBlock { Text = t.Label, FontSize = 14, TextWrapping = TextWrapping.Wrap });
        return Card(box, new Thickness(0, 0, 12, 0));
    }

    private static TextBlock Title(string text, double size) => new()
    {
        Text = text, FontSize = size, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap,
    };

    // Блок со строками "подпись — значение"
    private static StackPanel PanelContent(OverviewPanel p, double titleSize)
    {
        var box = new StackPanel();
        box.Children.Add(Title(p.Title, titleSize));
        foreach (var r in p.Rows)
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = r.Label, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
            var value = new TextBlock { Text = r.Value, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(12, 0, 0, 0) };
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            box.Children.Add(row);
        }
        return box;
    }

    // Таблица: строка заголовков и строки данных (столбцы одинаковой ширины)
    private static StackPanel TableContent(OverviewTable t)
    {
        var box = new StackPanel();
        box.Children.Add(Title(t.Title, 20));
        box.Children.Add(TableRow(t.Columns, true));
        if (t.Rows.Count == 0)
            box.Children.Add(new TextBlock { Text = "Пока нет данных", Foreground = Res("MutedBrush"), Margin = new Thickness(0, 12, 0, 0) });
        foreach (var r in t.Rows) box.Children.Add(TableRow(r, false));
        return box;
    }

    private static Border TableRow(List<string> cells, bool header)
    {
        var grid = new Grid();
        for (var i = 0; i < cells.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var text = new TextBlock
            {
                Text = cells[i], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 8, 7),
                FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = header ? Res("MutedBrush") : Res("TextBrush"),
            };
            Grid.SetColumn(text, i);
            grid.Children.Add(text);
        }
        return new Border { BorderBrush = Res("LineBrush"), BorderThickness = new Thickness(0, 0, 0, 1), Child = grid };
    }

    // Кнопка быстрого действия: по нажатию открывает вкладку (или показывает правила)
    private Button ActionButton(OverviewAction a, double height, Thickness margin)
    {
        var button = new Button
        {
            Content = a.Title, Height = height, Margin = margin,
            Style = (Style)Application.Current.FindResource("ChipButton"),
        };
        button.Click += (_, _) => _open(a.Tab);
        return button;
    }

    // Цвет или кисть из App.xaml по имени
    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);
}
