using System.Text;

namespace Infinity.Api.Staff;

internal static class Bootstrap
{
    public static async Task Run(WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var accounts = scope.ServiceProvider.GetRequiredService<StaffAccounts>();
        Console.Write("Логин первого руководителя: ");
        var login = Console.ReadLine()?.Trim();
        if (string.IsNullOrEmpty(login)) { Environment.ExitCode = 1; return; }
        Console.Write("Пароль: ");
        var password = ReadPassword();
        var created = await accounts.Bootstrap(login, password);
        Console.WriteLine(created ? "Руководитель создан." :
            "Учетная запись не создана. Проверьте логин, пароль и отсутствие сотрудников в базе.");
        Environment.ExitCode = created ? 0 : 1;
    }

    private static string ReadPassword()
    {
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        var buffer = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace && buffer.Length > 0) buffer.Length--;
            else if (!char.IsControl(key.KeyChar)) buffer.Append(key.KeyChar);
        }
        Console.WriteLine();
        return buffer.ToString();
    }
}
