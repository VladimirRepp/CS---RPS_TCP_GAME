using System.Net;
using System.Net.Sockets;

namespace GameServer;

internal static class Program
{
    private const int DefaultPort = 5000;

    // Простой текстовый протокол: одна команда на одной строке.
    // Примеры: NAME|Alex, MOVE|1, RESULT|1|2|WIN.
    // Разделитель | выбран для наглядности; имена с | заменяются пробелом.
    private static async Task Main(string[] args)
    {
        int port = ReadPort(args);
        using var shutdown = new CancellationTokenSource();

        Console.CancelKeyPress += (_, eventArgs) =>
        {
            // Ctrl+C отменяет ожидание подключения/чтения, чтобы сервер
            // мог корректно закрыть TcpListener и клиентские сокеты.
            eventArgs.Cancel = true;
            shutdown.Cancel();
        };

        // TcpListener — серверная сторона: привязывается к IP-адресу/порту
        // и ждёт входящие подключения. IPAddress.Any означает все сетевые
        // интерфейсы компьютера (localhost и, при настройке сети, LAN).
        var listener = new TcpListener(IPAddress.Any, port);

        try
        {
            listener.Start();
            Console.WriteLine("=== GAME SERVER ===");
            Console.WriteLine($"Сервер запущен на порту {port}.");
            Console.WriteLine("Ожидание первого игрока...");

            // Этот учебный сервер обслуживает одну пару игроков за запуск.
            // Для новой партии перезапустите сервер.
            using TcpClient firstClient =
                await listener.AcceptTcpClientAsync(shutdown.Token);
            Player? firstPlayer = await RegisterPlayerAsync(firstClient, shutdown.Token);
            if (firstPlayer is null)
                return;

            using (firstPlayer)
            {
                firstPlayer.Send("WAIT|Ожидание второго игрока...");
                Console.WriteLine($"Игрок {firstPlayer.Name} подключился.");
                Console.WriteLine("Ожидание второго игрока...");

                using TcpClient secondClient =
                    await listener.AcceptTcpClientAsync(shutdown.Token);
                Player? secondPlayer = await RegisterPlayerAsync(secondClient, shutdown.Token);
                if (secondPlayer is null)
                {
                    firstPlayer.Send("END|Не удалось зарегистрировать второго игрока.");
                    return;
                }

                using (secondPlayer)
                {
                    Console.WriteLine($"Игрок {secondPlayer.Name} подключился.");
                    Console.WriteLine("Игра началась!");

                    firstPlayer.Send($"START|{firstPlayer.Name}|{secondPlayer.Name}");
                    secondPlayer.Send($"START|{secondPlayer.Name}|{firstPlayer.Name}");

                    await PlayGameAsync(firstPlayer, secondPlayer, shutdown.Token);
                }
            }
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("\nСервер остановлен.");
        }
        catch (SocketException ex)
        {
            Console.WriteLine($"Ошибка сокета: {ex.Message}");
        }
        catch (IOException ex)
        {
            Console.WriteLine($"Ошибка сетевого ввода-вывода: {ex.Message}");
        }
        finally
        {
            // Stop закрывает прослушивающий сокет. Это не то же самое,
            // что закрыть соединение уже подключённого клиента.
            listener.Stop();
        }
    }

    private static int ReadPort(string[] args)
    {
        if (args.Length > 0 &&
            int.TryParse(args[0], out int suppliedPort) &&
            suppliedPort is >= 1 and <= 65535)
        {
            return suppliedPort;
        }

        if (args.Length > 0)
            Console.WriteLine($"Некорректный порт; используется {DefaultPort}.");

        return DefaultPort;
    }

    private static async Task<Player?> RegisterPlayerAsync(
        TcpClient client, CancellationToken cancellationToken)
    {
        var player = new Player(client);

        try
        {
            // Сначала клиент сам отправляет NAME|имя. ReadLineAsync читает
            // до конца строки: TCP передаёт поток байтов, а не готовые сообщения.
            string? line = await player.Reader.ReadLineAsync(cancellationToken);
            if (line is null || !line.StartsWith("NAME|", StringComparison.Ordinal))
            {
                player.Send("ERROR|Ожидалась регистрация NAME|имя.");
                player.Dispose();
                return null;
            }

            string name = line["NAME|".Length..].Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                player.Send("ERROR|Имя не может быть пустым.");
                player.Dispose();
                return null;
            }

            player.Name = name;
            player.Send($"WELCOME|{player.Name}");
            Console.WriteLine($"Получена регистрация игрока {player.Name}.");
            return player;
        }
        catch
        {
            player.Dispose();
            throw;
        }
    }

    private static async Task PlayGameAsync(
        Player first, Player second, CancellationToken cancellationToken)
    {
        int round = 1;

        while (true)
        {
            Console.WriteLine($"\nРаунд {round}: ожидание ходов.");
            first.Send($"MOVE|{round}");
            second.Send($"MOVE|{round}");

            // Оба чтения запускаются одновременно: пока один игрок думает,
            // сервер не блокирует чтение второго. Это асинхронное ожидание,
            // а не создание вручную дополнительных Thread.
            (int? firstMove, int? secondMove) =
                await ReadBothMovesAsync(first, second, cancellationToken);

            if (firstMove is null || secondMove is null)
            {
                NotifyOtherPlayer(first, second, firstMove, secondMove);
                return;
            }

            string resultForFirst =
                GameLogic.GetResultForFirstPlayer(firstMove.Value, secondMove.Value);
            string resultForSecond = resultForFirst switch
            {
                "WIN" => "LOSE",
                "LOSE" => "WIN",
                _ => "DRAW"
            };

            Console.WriteLine($"{first.Name}: {GameLogic.GetActionName(firstMove.Value)}");
            Console.WriteLine($"{second.Name}: {GameLogic.GetActionName(secondMove.Value)}");

            first.Send($"RESULT|{firstMove}|{secondMove}|{resultForFirst}");
            second.Send($"RESULT|{secondMove}|{firstMove}|{resultForSecond}");

            first.Send("REPLAY|Продолжить игру? Введите Y или N.");
            second.Send("REPLAY|Продолжить игру? Введите Y или N.");

            (bool? firstWantsNext, bool? secondWantsNext) =
                await ReadBothReplayChoicesAsync(first, second, cancellationToken);

            if (firstWantsNext is null || secondWantsNext is null)
            {
                NotifyOtherPlayer(first, second, firstWantsNext, secondWantsNext);
                return;
            }

            // Для продолжения оба игрока должны ответить Y.
            // Это позволяет любому игроку завершить текущую сессию ответом N.
            if (!firstWantsNext.Value || !secondWantsNext.Value)
            {
                first.Send("END|Игра завершена.");
                second.Send("END|Игра завершена.");
                Console.WriteLine("Игровая сессия завершена.");
                return;
            }

            round++;
        }
    }

    private static async Task<(int? First, int? Second)> ReadBothMovesAsync(
        Player first, Player second, CancellationToken cancellationToken)
    {
        using var pairCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        Task<int?> firstTask = ReadMoveAsync(first, pairCancellation.Token);
        Task<int?> secondTask = ReadMoveAsync(second, pairCancellation.Token);

        Task<int?> completedFirst = await Task.WhenAny(firstTask, secondTask);
        int? firstResult = await completedFirst;

        // Если один клиент отключился, не ждём бесконечно выбор другого.
        if (firstResult is null)
        {
            pairCancellation.Cancel();
            await ObserveCancelledReadAsync(completedFirst == firstTask ? secondTask : firstTask);
            // -1 здесь означает не ход, а «второй участник ещё подключён».
            // Это помогает NotifyOtherPlayer понять, кому отправить END.
            return completedFirst == firstTask
                ? (null, -1)
                : (-1, null);
        }

        Task<int?> remainingTask = completedFirst == firstTask ? secondTask : firstTask;
        int? secondResult = await remainingTask;

        return completedFirst == firstTask
            ? (firstResult, secondResult)
            : (secondResult, firstResult);
    }

    private static async Task<int?> ReadMoveAsync(
        Player player, CancellationToken cancellationToken)
    {
        while (true)
        {
            string? line;
            try
            {
                line = await player.Reader.ReadLineAsync(cancellationToken);
            }
            catch (IOException)
            {
                return null;
            }
            catch (ObjectDisposedException)
            {
                return null;
            }

            if (line is null)
                return null; // ReadLineAsync возвращает null при закрытии соединения.

            string[] parts = line.Split('|', 2);
            if (parts.Length == 2 &&
                parts[0] == "MOVE" &&
                int.TryParse(parts[1], out int move) &&
                move is >= 1 and <= 3)
            {
                return move;
            }

            player.Send("ERROR|Ход должен иметь формат MOVE|1, MOVE|2 или MOVE|3.");
        }
    }

    private static async Task<(bool? First, bool? Second)> ReadBothReplayChoicesAsync(
        Player first, Player second, CancellationToken cancellationToken)
    {
        using var pairCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        Task<bool?> firstTask = ReadReplayChoiceAsync(first, pairCancellation.Token);
        Task<bool?> secondTask = ReadReplayChoiceAsync(second, pairCancellation.Token);

        Task<bool?> completedFirst = await Task.WhenAny(firstTask, secondTask);
        bool? firstResult = await completedFirst;

        if (firstResult is null)
        {
            pairCancellation.Cancel();
            await ObserveCancelledReadAsync(completedFirst == firstTask ? secondTask : firstTask);
            // При завершении чтения одного игрока второй ещё подключён.
            // Значение true здесь только маркер для определения адресата END.
            return completedFirst == firstTask
                ? (null, true)
                : (true, null);
        }

        Task<bool?> remainingTask = completedFirst == firstTask ? secondTask : firstTask;
        bool? secondResult = await remainingTask;

        return completedFirst == firstTask
            ? (firstResult, secondResult)
            : (secondResult, firstResult);
    }

    private static async Task<bool?> ReadReplayChoiceAsync(
        Player player, CancellationToken cancellationToken)
    {
        while (true)
        {
            string? line;
            try
            {
                line = await player.Reader.ReadLineAsync(cancellationToken);
            }
            catch (IOException)
            {
                return null;
            }
            catch (ObjectDisposedException)
            {
                return null;
            }

            if (line is null)
                return null;

            string[] parts = line.Split('|', 2);
            if (parts.Length == 2 && parts[0] == "REPLAY")
            {
                if (parts[1].Equals("Y", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (parts[1].Equals("N", StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            player.Send("ERROR|Ответ должен иметь формат REPLAY|Y или REPLAY|N.");
        }
    }

    private static void NotifyOtherPlayer<T>(
        Player first, Player second, T? firstResponse, T? secondResponse)
        where T : struct
    {
        // Сообщаем оставшемуся участнику, что его соперник отключился.
        try
        {
            if (firstResponse is null && secondResponse is not null)
                second.Send($"END|Игрок {first.Name} отключился. Игра завершена.");
            else if (secondResponse is null && firstResponse is not null)
                first.Send($"END|Игрок {second.Name} отключился. Игра завершена.");
            else
            {
                first.Send("END|Игрок отключился. Игра завершена.");
                second.Send("END|Игрок отключился. Игра завершена.");
            }
        }
        catch (IOException)
        {
            // Если и второе соединение уже закрыто, уведомить его физически нельзя.
        }
        catch (ObjectDisposedException)
        {
            // Сокет уже закрыт.
        }
    }

    private static async Task ObserveCancelledReadAsync<T>(Task<T> task)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
            // Чтение второго игрока отменено, потому что первый отключился.
        }
        catch (IOException)
        {
            // Соединение второго игрока могло закрыться одновременно.
        }
        catch (ObjectDisposedException)
        {
            // Игровой цикл закрывает сокет при завершении сессии.
        }
    }
}
