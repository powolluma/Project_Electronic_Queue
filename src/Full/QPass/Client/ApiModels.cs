namespace QPass.Client;

// Ответы сервера, которые показываются на вкладках

// Ответы сервера. record — короткий класс для данных (подробно объяснён в Server/Dto.cs):
// запись "record SlotRequest(int Id)" сама создаёт свойство Id. Когда сервер присылает JSON, клиент автоматически
// превращает его в такой record (ReadFromJsonAsync в ApiClient.cs). Имена полей совпадают с JSON (регистр не важен).
// Эти записи повторяют DTO сервера из Server/Dto.cs.

// Уведомление, о котором нужно сообщить звуком
public record AlertInfo(int Id, string Type);

// Подразделение (столовая, бассейн и т.д.).
public record DepartmentInfo(int Id, string Name, string? Location);
// Услуга. Mode — режим очереди: "Time" (по записи), "Ticket" (живой талон) или "Both" (оба варианта).
public record ServiceInfo(int Id, int DepartmentId, string Name, string Code, string Mode, bool Mandatory);
// Каталог: все подразделения и их услуги одним запросом (для вкладки "Записаться").
public record CatalogInfo(List<DepartmentInfo> Departments, List<ServiceInfo> Services);

// Слот — окно приёма. Free — сколько мест свободно (может быть null, если не считали).
public record SlotInfo(int Id, int ServiceId, DateTime Start, DateTime End, int Capacity,
                       string? Location, string? Title, string? Staff, int? Free);

// Талон: запись на время (Slot заполнен) или живой талон (Slot = null, зато есть Position — место в очереди). NeedsReason — нужна ли причина при отмене.
public record TicketInfo(int Id, string Number, string Kind, string Status, DateTime CreatedAt,
                         string? CancelReason, int? SlotId, SlotInfo? Slot,
                         ServiceInfo Service, DepartmentInfo Department,
                         int? Position, bool NeedsReason);

// Одна строка истории репутации: когда, на сколько изменилась и почему.
public record HistoryItem(DateTime At, int Delta, string Reason);
// Репутация: число, уровень, на сколько дней вперёд можно записываться и действующее ограничение.
public record ReputationInfo(int Value, string Level, int Horizon, string? Restriction, List<HistoryItem> History);

// Обращение в техподдержку и ответ на него (Response пусто, пока не ответили).
public record SupportInfo(int Id, string Category, string Description, string Status,
                          string? Response, DateTime CreatedAt);

// Элементы списков: ToString() задаёт текст, который виден пользователю
// Элементы списков. Список (ComboBox/ListBox) показывает то, что возвращает ToString(),
// поэтому мы оборачиваем данные в маленькие record и сами решаем, как они выглядят на экране.
public record DayItem(DateTime Date)
{
    public override string ToString() => Ui.Day(Date);
}

public record SlotItem(SlotInfo Slot)
{
    public override string ToString() => Ui.SlotText(Slot, true);
}

public record TicketItem(TicketInfo Ticket)
{
    public override string ToString() => Ui.TicketText(Ticket);
}

public record CategoryItem(string Key, string Title)
{
    public override string ToString() => Title;
}

// Экран "Обзор" / "Главная" (формат одинаковый для всех ролей, повторяет OverviewDto сервера)
public record OverviewTile(string Value, string Label);
public record OverviewRow(string Label, string Value);
public record OverviewPanel(string Title, List<OverviewRow> Rows);
public record OverviewTable(string Title, List<string> Columns, List<List<string>> Rows);
public record OverviewAction(string Title, string Tab);
public record OverviewInfo(string Title, string Subtitle, string Layout, List<OverviewTile> Tiles,
                           OverviewTable? Table, List<OverviewPanel> Panels, List<OverviewAction> Actions);
