using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace QPass.Client;

// Вспомогательные тексты и окна сообщений
// Ui — маленькие помощники для экранов: форматирование дат и статусов, окна сообщений и звуки.
// Все функции static, поэтому вызываются просто Ui.Error("..."), без создания объекта.
public static class Ui
{
    private static readonly string[] Weekdays = { "вс", "пн", "вт", "ср", "чт", "пт", "сб" };

    // Дата в формате запроса к серверу
    // Дата для адреса запроса в виде 2026-12-07 (так её понимает сервер).
    public static string ApiDate(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Day(DateTime d) => $"{d:dd.MM.yyyy} ({Weekdays[(int)d.DayOfWeek]})";

    // Технический статус талона -> русский текст для пользователя.
    public static string Status(string status) => status switch
    {
        "Waiting" => "Ожидает посещения",
        "Soon" => "Скоро приём",
        "Called" => "Вызван(а)",
        "InProgress" => "В процессе",
        "Completed" => "Завершена",
        "CancelledByUser" => "Отменена вами",
        "CancelledByDept" => "Отменена подразделением",
        "NoShow" => "Неявка",
        "CancelRequested" => "Запрошена отмена",
        _ => status,
    };

    // Категории обращений в поддержку (ключ уходит на сервер, название видит пользователь).
    public static readonly CategoryItem[] SupportCategories =
    {
        new("Reputation", "Репутация / ошибочная неявка"),
        new("Booking", "Запись или отмена"),
        new("Notifications", "Уведомления"),
        new("Login", "Вход и привязка Telegram"),
        new("Other", "Другое"),
    };

    public static string SupportCategory(string key) =>
        SupportCategories.FirstOrDefault(c => c.Key == key)?.Title ?? key;

    public static string SupportStatus(string status) => status switch
    {
        "New" => "Новое",
        "InProgress" => "В работе",
        "Closed" => "Закрыто",
        _ => status,
    };

    // Время слота: 10:30–11:00 · Ирина Петровна · мест: 1
    // Строка слота для списка времени: "10:30–11:00 · Ирина Петровна · мест: 1".
    public static string SlotText(SlotInfo s, bool withFree)
    {
        var text = $"{s.Start:HH:mm}–{s.End:HH:mm}";
        if (!string.IsNullOrEmpty(s.Staff)) text += $" · {s.Staff}";
        else if (!string.IsNullOrEmpty(s.Title)) text += $" · {s.Title}";
        if (withFree && s.Free != null) text += $" · мест: {s.Free}";
        return text;
    }

    // Описание талона в несколько строк
    // Описание талона в несколько строк (номер, время, место, статус) — для окна после записи и для списков.
    public static string TicketText(TicketInfo t)
    {
        var lines = new List<string> { $"{t.Number} — {t.Department.Name}, {t.Service.Name}" };
        if (t.Slot != null)
        {
            lines.Add($"Время: {Day(t.Slot.Start)} {t.Slot.Start:HH:mm}–{t.Slot.End:HH:mm}");
            if (!string.IsNullOrEmpty(t.Slot.Location)) lines.Add($"Место: {t.Slot.Location}");
            if (!string.IsNullOrEmpty(t.Slot.Staff)) lines.Add($"Ведёт: {t.Slot.Staff}");
        }
        else
        {
            lines.Add("Живая очередь: талон получен сегодня");
            if (t.Position != null) lines.Add($"Перед вами в очереди: {t.Position - 1}");
        }
        lines.Add($"Статус: {Status(t.Status)}");
        return string.Join("\n", lines);
    }

    // ---------- Звуки ----------
    // Файлы success.mp3 и cancel.mp3 лежат в Assets и копируются рядом с программой (см. QPass.csproj)
    private static MediaPlayer? _player;

    // Успешная запись или получение талона
    public static void PlaySuccess() => PlaySound("success.mp3");

    private static MediaPlayer? _alertPlayer;

    // Звук уведомления
    public static void PlayAlert()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "uved.mp3");
            if (!File.Exists(path)) return;

            _alertPlayer ??= new MediaPlayer();
            _alertPlayer.Open(new Uri(path));
            _alertPlayer.Play();
        }
        catch { /* нет звука — не страшно */ }
    }

    // Отмена записи
    public static void PlayCancel() => PlaySound("cancel.mp3");

    private static void PlaySound(string file)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", file);
            if (!File.Exists(path)) return;

            // Плеер хранится в поле, иначе сборщик мусора остановит звук раньше времени
            _player = new MediaPlayer();
            _player.Open(new Uri(path));
            _player.Play();
        }
        catch { /* нет звука — не страшно, работа продолжается */ }
    }

    public static void Error(string message) =>
        MessageBox.Show(message, "QPass", MessageBoxButton.OK, MessageBoxImage.Warning);

    public static void Info(string message, string title = "QPass") =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public static bool Confirm(string message) =>
        MessageBox.Show(message, "QPass", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
}
