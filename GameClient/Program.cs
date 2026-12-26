using System.Net.Sockets;
using System.Text;

namespace GameClient;

internal static class Program
{
    private static async Task Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine("=== КАМЕНЬ, НОЖНИЦЫ, БУМАГА ===\n");

        string host = ReadRequired("Введите IP или имя сервера: ");
        int port = ReadPort();
        string name = ReadPlayerName();

        // TcpClient — клиентская сторона TCP-соединения.
        // IP/имя указывает компьютер, а порт — конкретную программу на нём.
        using var client = new TcpClient();

        try
        {
            Console.WriteLine("\nПодключение к серверу...");
            await client.ConnectAsync(host, port);
            Console.WriteLine("Подключение успешно!");

            // NetworkStream переносит байты по открытому TCP-соединению.
            // StreamReader/Writer превращают поток байтов в удобные строки.
            using NetworkStream networkStream = client.GetStream();
            using var reader = new StreamReader(networkStream, Encoding.UTF8,
                detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
            using var writer = new StreamWriter(networkStream, new UTF8Encoding(false),
                bufferSize: 1024, leaveOpen: true)
            {
                NewLine = "\n",
                AutoFlush = true
            };

            // Регистрация — первая строка клиентского протокола.
            // Символ | используется как разделитель полей.
            string safeName = name.Replace('|', ' ').Replace('\r', ' ').Replace('\n', ' ');
            await writer.WriteLineAsync($"NAME|{safeName}");

            await RunConversationAsync(reader, writer);
        }
        catch (SocketException)
        {
            Console.WriteLine("Не удалось подключиться. Проверьте IP-адрес, порт и доступность сервера.");
        }
        catch (IOException)
        {
            Console.WriteLine("Соединение с сервером было потеряно.");
        }
        catch (ObjectDisposedException)
        {
            Console.WriteLine("Сетевое соединение уже закрыто.");
        }
    }

    private static async Task RunConversationAsync(StreamReader reader, StreamWriter writer)
    {
        while (true)
        {
            string? line = await reader.ReadLineAsync();

            if (line is null)
            {
                Console.WriteLine("\nСервер закрыл соединение.");
                return;
            }

            string[] parts = line.Split('|');
            string command = parts[0];

            switch (command)
            {
                case "WELCOME":
                    Console.WriteLine($"Сервер зарегистрировал игрока: {GetField(parts, 1)}");
                    break;

                case "WAIT":
                    Console.WriteLine(GetField(parts, 1));
                    break;

                case "START":
                    Console.WriteLine($"\nИгра началась! Вы — {GetField(parts, 1)}, соперник — {GetField(parts, 2)}.");
                    break;

                case "MOVE":
                    int round = int.TryParse(GetField(parts, 1), out int parsedRound)
                        ? parsedRound
                        : 0;

                    Console.WriteLine($"\nРаунд {round}. Выберите действие:");
                    Console.WriteLine("1. Камень");
                    Console.WriteLine("2. Ножницы");
                    Console.WriteLine("3. Бумага");

                    int choice = ReadMoveFromConsole();
                    Console.WriteLine($"Вы выбрали: {GetActionName(choice)}");
                    await writer.WriteLineAsync($"MOVE|{choice}");
                    Console.WriteLine("Ожидание соперника...");
                    break;

                case "RESULT":
                    int myMove = ParseAction(GetField(parts, 1));
                    int opponentMove = ParseAction(GetField(parts, 2));
                    string outcome = GetField(parts, 3);

                    Console.WriteLine("\nРезультат раунда:");
                    Console.WriteLine($"Вы: {GetActionName(myMove)}");
                    Console.WriteLine($"Соперник: {GetActionName(opponentMove)}");
                    Console.WriteLine(outcome switch
                    {
                        "WIN" => "ПОБЕДА!",
                        "LOSE" => "ПОРАЖЕНИЕ.",
                        "DRAW" => "НИЧЬЯ.",
                        _ => "Сервер прислал неизвестный результат."
                    });
                    break;

                case "REPLAY":
                    Console.WriteLine($"\n{GetField(parts, 1)}");
                    Console.Write("Ваш ответ (Y/N): ");
                    string answer = ReadYesNo();
                    await writer.WriteLineAsync($"REPLAY|{answer}");
                    break;

                case "END":
                    Console.WriteLine($"\n{GetField(parts, 1)}");
                    return;

                case "ERROR":
                    Console.WriteLine($"Ошибка: {GetField(parts, 1)}");
                    break;

                default:
                    Console.WriteLine($"Неизвестное сообщение сервера: {line}");
                    break;
            }
        }
    }

    private static string GetField(string[] fields, int index) =>
        index < fields.Length ? fields[index] : "";

    private static int ParseAction(string value) =>
        int.TryParse(value, out int action) ? action : 0;

    private static string GetActionName(int action) => action switch
    {
        1 => "Камень",
        2 => "Ножницы",
        3 => "Бумага",
        _ => "Неизвестный ход"
    };

    private static int ReadMoveFromConsole()
    {
        while (true)
        {
            Console.Write("Ваш выбор (1–3): ");
            string? input = Console.ReadLine();

            if (int.TryParse(input, out int choice) && choice is >= 1 and <= 3)
                return choice;

            Console.WriteLine("Введите 1, 2 или 3.");
        }
    }

    private static string ReadYesNo()
    {
        while (true)
        {
            string? input = Console.ReadLine()?.Trim();

            if (input is not null &&
                (input.Equals("Y", StringComparison.OrdinalIgnoreCase) ||
                 input.Equals("Д", StringComparison.OrdinalIgnoreCase) ||
                 input.Equals("ДА", StringComparison.OrdinalIgnoreCase)))
            {
                return "Y";
            }

            if (input is not null &&
                (input.Equals("N", StringComparison.OrdinalIgnoreCase) ||
                 input.Equals("Н", StringComparison.OrdinalIgnoreCase) ||
                 input.Equals("НЕТ", StringComparison.OrdinalIgnoreCase)))
            {
                return "N";
            }

            Console.WriteLine("Введите Y (да) или N (нет).");
        }
    }

    private static string ReadRequired(string prompt)
    {
        while (true)
        {
            Console.Write(prompt);
            string? value = Console.ReadLine()?.Trim();

            if (!string.IsNullOrWhiteSpace(value))
                return value;

            Console.WriteLine("Значение не может быть пустым.");
        }
    }

    private static string ReadPlayerName()
    {
        while (true)
        {
            string name = ReadRequired("Введите имя игрока: ");
            name = name.Replace('|', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

            if (!string.IsNullOrWhiteSpace(name))
                return name;
        }
    }

    private static int ReadPort()
    {
        while (true)
        {
            Console.Write("Введите порт (по умолчанию 5000): ");
            string? input = Console.ReadLine()?.Trim();

            if (string.IsNullOrEmpty(input))
                return 5000;

            if (int.TryParse(input, out int port) && port is >= 1 and <= 65535)
                return port;

            Console.WriteLine("Порт должен быть числом от 1 до 65535.");
        }
    }
}
