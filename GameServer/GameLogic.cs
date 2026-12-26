namespace GameServer;

/// <summary>
/// Правила игры находятся отдельно от сетевого кода:
/// этот класс получает числа 1–3 и возвращает результат для первого игрока.
/// Клиентам результат не доверяется — сравнение выполняет сервер.
/// </summary>
internal static class GameLogic
{
    public static string GetActionName(int action) => action switch
    {
        1 => "Камень",
        2 => "Ножницы",
        3 => "Бумага",
        _ => "Неизвестный ход"
    };

    public static string GetResultForFirstPlayer(int first, int second)
    {
        if (first == second)
            return "DRAW";

        // Камень (1) побеждает ножницы (2),
        // ножницы (2) побеждают бумагу (3),
        // бумага (3) побеждает камень (1).
        bool firstWins =
            (first == 1 && second == 2) ||
            (first == 2 && second == 3) ||
            (first == 3 && second == 1);

        return firstWins ? "WIN" : "LOSE";
    }
}
