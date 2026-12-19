using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Personnel.Cli;
using Personnel.Data;
using Personnel.Repositories;
using Personnel.Services;

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
try {
    var context = new DatabaseContext();
    context.InitializeDatabase();
    var service = new PersonnelService(new OrganizationRepository(context));
    Console.WriteLine($"База данных: {context.DatabasePath}");
    new ConsoleMenu(service, new XmlService(service)).Run();
    return 0;
} catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) {
    Console.Error.WriteLine($"Не удалось запустить приложение: {error.Message}");
    return 1;
}
