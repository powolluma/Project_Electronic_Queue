using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;

namespace QPass.Server;

// Хеш пароля
public static class PasswordHasher
{
    // Сколько раз повторяется хеширование
    private const int Iterations = 100_000;

    // Создать хеш пароля: 16 случайных байт + PBKDF2
    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"v1.{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    // Проверка пароля
    public static bool Verify(string password, string stored)
    {
        var p = stored.Split('.');
        if (p.Length != 4 || p[0] != "v1" || !int.TryParse(p[1], out var iterations)) return false;
        var salt = Convert.FromBase64String(p[2]);
        var expected = Convert.FromBase64String(p[3]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}

// Токены входа
public class Tokens
{
    private readonly ConcurrentDictionary<string, int> _items = new();

    // Создать токен: 24 случайных байта
    public string Create(int userId)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        _items[token] = userId;
        return token;
    }
    // Найти пользователя по токену
    public int? Find(string token) => _items.TryGetValue(token, out var id) ? id : null;
}

// Начальное заполнение
public static class Seeding
{
    public static async Task SeedPasswordsAsync(QueueDb db, string password, ILogger log)
    {
        var users = await db.Users.Where(u => u.PasswordHash == "!").ToListAsync();
        if (users.Count == 0) return;

        foreach (var u in users) u.PasswordHash = PasswordHasher.Hash(password);
        await db.SaveChangesAsync();
        log.LogInformation("Тестовый пароль задан {Count} пользователям.", users.Count);
    }
}
