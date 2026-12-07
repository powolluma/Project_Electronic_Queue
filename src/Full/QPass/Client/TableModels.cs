namespace QPass.Client;

// Универсальная таблица: сервер присылает столбцы и строки, TableView их показывает.
// Действия (кнопки) и формы для каждой вкладки описаны в TabConfigs.cs.

// Идея универсальной таблицы: большинство вкладок (очередь, записи, пользователи, журнал...) — это таблица плюс кнопки.
// Поэтому сервер присылает "столбцы + строки" (см. Tbl в Server/TableApi.cs), а клиент рисует их одним экраном TableView.
// Так не нужно писать отдельное окно под каждую вкладку.
//
// Столбец таблицы: Key — ключ в строке, Title — заголовок.
public record TableColumn(string Key, string Title);
public record TableData(List<TableColumn> Columns, List<Dictionary<string, string?>> Rows);
public record ActionResult(string? Message);

// Вариант в выпадающем списке формы
// Вариант в выпадающем списке формы: Id уходит на сервер, Title виден пользователю.
public record OptionInfo(string Id, string Title)
{
    public override string ToString() => Title;
}

// Виды полей формы: текст, много текста, число, дата, выпадающий список.
public enum FieldKind { Text, Multiline, Number, Date, Combo }

// Поле формы. Для Combo варианты берутся с сервера (OptionsPath) или задаются сразу (Options)
// Поле формы. Для списка (Combo) варианты берутся с сервера (OptionsPath) или заданы сразу (Options). Default — значение по умолчанию.
public record FormField(string Key, string Label, FieldKind Kind = FieldKind.Text,
                        string? OptionsPath = null, OptionInfo[]? Options = null, string? Default = null);

// Кнопка над таблицей. NeedsRow — действие над выбранной строкой, {id} в Path заменяется на её номер
// Кнопка над таблицей. Fields — форма, которую надо заполнить; Confirm — вопрос "Вы уверены?"; NeedsRow — нужно ли выбрать строку.
public record TableAction(string Title, string Path, FormField[]? Fields = null,
                          string? Confirm = null, bool NeedsRow = true);

// Описание экрана-таблицы
// Описание экрана-таблицы целиком: откуда брать строки (ListPath), какие кнопки, нужен ли поиск.
public record TableConfig(string ListPath, TableAction[] Actions, bool Search = false);

// Поле формы вместе с загруженными вариантами
public record ResolvedField(FormField Field, List<OptionInfo>? Options);
