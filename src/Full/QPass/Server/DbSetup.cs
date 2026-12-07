using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace QPass.Server;

// Создание бд из файлов
public static class DbSetup
{
    public static void EnsureDatabase(IConfiguration config, ILogger log)
    {
        // Новое подключение (если наша база не запустится)
        var cs = new SqlConnectionStringBuilder(config.GetConnectionString("Default"));
        var dbName = cs.InitialCatalog;
        cs.InitialCatalog = "master";

        using var conn = new SqlConnection(cs.ConnectionString);
        conn.Open();

        using (var check = new SqlCommand("SELECT DB_ID(@name)", conn))
        {
            check.Parameters.AddWithValue("@name", dbName);
            if (check.ExecuteScalar() is not DBNull and not null)
            {
                log.LogInformation("БД {Db} найдена.", dbName);
                return;
            }
        }

        log.LogInformation("БД {Db} не найдена", dbName);
        // Скрипты из папки Database
        var folder = Path.Combine(AppContext.BaseDirectory, "Database");
        // Скрипты строго по порядку
        foreach (var file in new[] { "01_schema.sql", "02_views_functions.sql", "03_procedures.sql", "04_seed.sql" })
        {
            var text = File.ReadAllText(Path.Combine(folder, file));

            // Разделение команда на ГО
            foreach (var batch in Regex.Split(text, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(batch)) continue;
                using var cmd = new SqlCommand(batch, conn) { CommandTimeout = 120 };
                cmd.ExecuteNonQuery();
            }
            log.LogInformation("Выполнен {File}", file);
        }
    }
}
