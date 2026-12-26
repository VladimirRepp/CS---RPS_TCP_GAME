using System.Net.Sockets;
using System.Text;

namespace GameServer;

/// <summary>
/// Одно подключение игрока: TcpClient — само TCP-соединение,
/// NetworkStream — канал байтов, Reader/Writer — удобная работа со строками.
/// </summary>
internal sealed class Player : IDisposable
{
    public TcpClient Client { get; }
    public StreamReader Reader { get; }
    public StreamWriter Writer { get; }
    public string Name { get; set; } = "";

    public Player(TcpClient client)
    {
        Client = client;
        NetworkStream networkStream = client.GetStream();

        // UTF-8 переводит строки C# в байты для отправки по сети и обратно.
        // leaveOpen:true означает, что Reader/Writer не закрывают сам stream;
        // им управляет TcpClient, который закрываем в Dispose().
        Reader = new StreamReader(networkStream, Encoding.UTF8,
            detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        Writer = new StreamWriter(networkStream, new UTF8Encoding(false),
            bufferSize: 1024, leaveOpen: true)
        {
            // По протоколу каждое сообщение заканчивается '\n'.
            // AutoFlush сразу отправляет строку, не ожидая заполнения буфера.
            NewLine = "\n",
            AutoFlush = true
        };
    }

    public void Send(string message) => Writer.WriteLine(message);

    public void Dispose()
    {
        Reader.Dispose();
        Writer.Dispose();
        Client.Dispose();
    }
}
