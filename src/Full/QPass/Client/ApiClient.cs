using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace QPass.Client;

// Обращения к серверу QPass.Server
// ApiClient — единственное место, где клиент общается с сервером (QPass.Server).
// Вся программа — это экраны, которые вызывают GetAsync/PostAsync отсюда. Общение идёт по HTTP:
// GET — получить данные, POST — что-то сделать. Данные ходят в формате JSON.
// static — объект не создаём, пишем ApiClient.GetAsync(...).
public static class ApiClient
{
    // Пароль тестовых пользователей (сервер задаёт его при первом запуске)
    // const — константа. Все тестовые пользователи имеют один пароль (его ставит сервер при первом запуске).
    public const string DevPassword = "123456";

    // Адрес сервера (можно переопределить переменной окружения QPASS_API)
    // Адрес сервера. Оператор "A ?? B" — "если A пусто, возьми B": берём переменную окружения QPASS_API,
    // а если её нет — localhost:5080 (сервер на этом же компьютере).
    private static readonly string BaseUrl =
        Environment.GetEnvironmentVariable("QPASS_API") ?? "http://localhost:5080";

    // HttpClient — стандартный "браузер без окна" для HTTP-запросов. Один на всю программу. Таймаут 10 секунд: если сервер молчит, получим понятную ошибку.
    private static readonly HttpClient Http = new()
    {
        BaseAddress = new Uri(BaseUrl),
        Timeout = TimeSpan.FromSeconds(10),
    };

    // Ответы сервера
    // Приватные записи — формат ответа сервера на вход. Нужны только внутри этого файла.
    private record UserDto(int Id, string Login, string FullName, string Role, string Category,
                           string? Department, string? StudyGroup, int Reputation);
    private record LoginDto(string Token, UserDto User);
    private record CodeDto(string Code);
    private record ErrorDto(string? Error);

    // Вход: возвращает сессию или текст ошибки
    // Вход. Возвращает пару (сессия, ошибка): успех — заполнена сессия, провал — текст ошибки.
    // Task<...> — "результат придёт позже" (асинхронный метод), поэтому вызываем с await.
    public static async Task<(UserSession? Session, string? Error)> LoginAsync(string login, string password)
    {
        try
        {
            // Отправляем POST /api/auth/login. new { login, password } — анонимный объект, из него получится JSON {"login":"...","password":"..."}.
            var response = await Http.PostAsJsonAsync("/api/auth/login", new { login, password });
            if (!response.IsSuccessStatusCode)
                return (null, await ReadErrorAsync(response));

            // Превращаем JSON из ответа в объект LoginDto.
            var dto = await response.Content.ReadFromJsonAsync<LoginDto>();
            if (dto == null) return (null, "Пустой ответ сервера.");

            var u = dto.User;
            // Вкладки меню зависят от категории пользователя и берутся из MenuCatalog
            // Собираем сессию. Меню берётся из MenuCatalog по категории пользователя.
            var session = new UserSession
            {
                Token = dto.Token,
                FullName = u.FullName, Login = u.Login, Role = u.Role, Category = u.Category,
                CategoryTitle = MenuCatalog.CategoryTitle(u.Category),
                Department = u.Department, StudyGroup = u.StudyGroup, Reputation = u.Reputation,
                Menu = MenuCatalog.For(u.Role, u.Category).ToList(),
            };
            return (session, null);
        }
        // Ловим только сетевые ошибки (сервер выключен или не ответил) и сообщаем об этом по-человечески.
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (null, ServerDown);
        }
    }

    // Код для привязки Telegram (действует 10 минут)
    // Запрос одноразового кода привязки Telegram. Заголовок Authorization: Bearer <токен> показывает серверу, кто мы.
    public static async Task<(string? Code, string? Error)> GetTelegramCodeAsync(string token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/telegram/code");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var response = await Http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
                return (null, await ReadErrorAsync(response));

            var dto = await response.Content.ReadFromJsonAsync<CodeDto>();
            return (dto?.Code, dto == null ? "Пустой ответ сервера." : null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (null, ServerDown);
        }
    }

    // GET-запрос с токеном; при ошибке бросает ApiException с текстом для пользователя
    // GET-запрос с токеном. <T> — "тип ответа": GetAsync<List<SlotInfo>>(...) вернёт список слотов.
    // При ошибке бросает ApiException с текстом, который можно показать пользователю.
    public static Task<T> GetAsync<T>(string path, string token) =>
        SendAsync<T>(HttpMethod.Get, path, token, null);

    // POST-запрос с токеном
    // POST-запрос с токеном; body — любой объект, он превратится в JSON.
    public static Task<T> PostAsync<T>(string path, string token, object? body = null) =>
        SendAsync<T>(HttpMethod.Post, path, token, body ?? new { });

    // Общая отправка запроса: ставим токен, добавляем тело, проверяем статус ответа и разбираем JSON. Все GetAsync/PostAsync идут через неё.
    private static async Task<T> SendAsync<T>(HttpMethod method, string path, string token, object? body)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body != null) request.Content = JsonContent.Create(body);

            var response = await Http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
                throw new ApiException(await ReadErrorAsync(response));

            var result = await response.Content.ReadFromJsonAsync<T>();
            return result ?? throw new ApiException("Пустой ответ сервера.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new ApiException(ServerDown);
        }
    }

    // Текст, который видит пользователь, если сервер не запущен.
    private const string ServerDown = "Сервер недоступен. Запустите QPass.Server (см. README).";

    // Текст ошибки из ответа сервера
    // Достаём текст ошибки из ответа сервера: он присылает JSON {"error":"..."} (см. middleware в Server/Program.cs).
    private static async Task<string> ReadErrorAsync(HttpResponseMessage response)
    {
        try
        {
            var dto = await response.Content.ReadFromJsonAsync<ErrorDto>();
            if (!string.IsNullOrWhiteSpace(dto?.Error)) return dto!.Error!;
        }
        catch { /* ответ не в JSON */ }
        return $"Ошибка сервера ({(int)response.StatusCode}).";
    }
}

// Ошибка запроса к серверу (текст можно показывать пользователю)
// Своя ошибка клиента: её текст сразу показываем пользователю через Ui.Error. Экраны ловят её в catch (ApiException ex).
public class ApiException : Exception
{
    public ApiException(string message) : base(message) { }
}
