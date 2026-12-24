using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using VC3000IOController.Services;

namespace VC3000IOController.Networking;

/// <summary>
/// Asynchronous multi-client TCP server accepting ASCII commands (ready for Hercules SETUP utility).
/// </summary>
public sealed class TcpIoServer : IDisposable
{
    private sealed class ClientSession : IDisposable
    {
        public Guid Id { get; } = Guid.NewGuid();
        public TcpClient Client { get; }
        public NetworkStream Stream { get; }
        public SemaphoreSlim WriteLock { get; } = new(1, 1);
        public string RemoteEndPoint { get; }

        public ClientSession(TcpClient client)
        {
            Client = client;
            Stream = client.GetStream();
            RemoteEndPoint = client.Client.RemoteEndPoint?.ToString() ?? "Unknown";
        }

        public void Dispose()
        {
            WriteLock.Dispose();
            Stream.Dispose();
            Client.Dispose();
        }
    }

    private readonly IoCoordinatorService _ioService;
    private readonly ConcurrentDictionary<Guid, ClientSession> _clients = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;

    public bool IsRunning { get; private set; }
    public int ClientCount => _clients.Count;
    public int BoundPort { get; private set; }

    public event EventHandler<string>? LogMessage;
    public event EventHandler<int>? ClientCountChanged;
    public Func<string, bool>? FlowLineInterceptor { get; set; }

    public TcpIoServer(IoCoordinatorService ioService)
    {
        _ioService = ioService;
    }

    public void Start(string ipAddress, int port)
    {
        Stop();

        if (!IPAddress.TryParse(ipAddress, out var ip))
        {
            throw new ArgumentException($"Invalid IP address: {ipAddress}", nameof(ipAddress));
        }

        if (port < 0 || port > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 0 and 65535.");
        }

        _listener = new TcpListener(ip, port);
        _listener.Start();
        BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        IsRunning = true;

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _acceptTask = Task.Run(() => AcceptLoopAsync(token), token);

        Log($"TCP Server started on {ip}:{BoundPort}");
    }

    public void Stop()
    {
        if (!IsRunning && _listener == null) return;

        IsRunning = false;
        _cts?.Cancel();

        try
        {
            _listener?.Stop();
        }
        catch
        {
            // Ignore stop errors
        }

        foreach (var kv in _clients)
        {
            if (_clients.TryRemove(kv.Key, out var session))
            {
                session.Dispose();
            }
        }

        try
        {
            _acceptTask?.Wait(1000);
        }
        catch
        {
            // Ignore shutdown errors
        }

        _cts?.Dispose();
        _cts = null;
        _listener = null;
        _acceptTask = null;
        BoundPort = 0;

        ClientCountChanged?.Invoke(this, 0);
        Log("TCP Server stopped.");
    }

    public async Task BroadcastAsync(string message)
    {
        if (!IsRunning || _clients.IsEmpty) return;

        byte[] data = Encoding.ASCII.GetBytes(message + "\r\n");
        foreach (var session in _clients.Values)
        {
            try
            {
                await SendBytesAsync(session, data, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                RemoveClient(session);
            }
        }
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _listener != null)
        {
            try
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                client.NoDelay = true;
                var session = new ClientSession(client);
                _clients[session.Id] = session;

                Log($"TCP client connected: {session.RemoteEndPoint}");
                ClientCountChanged?.Invoke(this, _clients.Count);

                _ = Task.Run(() => HandleClientAsync(session, token), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Log($"TCP accept error: {ex.Message}");
            }
        }
    }

    private async Task HandleClientAsync(ClientSession session, CancellationToken token)
    {
        var buffer = new byte[4096];
        var sb = new StringBuilder();

        try
        {
            while (!token.IsCancellationRequested)
            {
                int bytesRead = await session.Stream.ReadAsync(buffer, token).ConfigureAwait(false);
                if (bytesRead == 0)
                {
                    break;
                }

                string chunk = Encoding.ASCII.GetString(buffer, 0, bytesRead);
                sb.Append(chunk);

                while (true)
                {
                    string accumulated = sb.ToString();
                    int newlineIdx = accumulated.IndexOf('\n');
                    if (newlineIdx < 0)
                    {
                        break;
                    }

                    string line = accumulated[..newlineIdx].Trim('\r', '\n', ' ', '\t');
                    sb.Remove(0, newlineIdx + 1);

                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    Log($"TCP RX [{session.RemoteEndPoint}]: {line}");
                    if (FlowLineInterceptor != null && FlowLineInterceptor(line))
                    {
                        continue;
                    }

                    string response = TcpProtocolParser.ExecuteCommand(line, _ioService);
                    Log($"TCP TX [{session.RemoteEndPoint}]: {response}");

                    byte[] respBytes = Encoding.ASCII.GetBytes(response + "\r\n");
                    await SendBytesAsync(session, respBytes, token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
        }
        catch (Exception ex)
        {
            Log($"TCP client error [{session.RemoteEndPoint}]: {ex.Message}");
        }
        finally
        {
            RemoveClient(session);
        }
    }

    private static async Task SendBytesAsync(ClientSession session, byte[] data, CancellationToken token)
    {
        await session.WriteLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await session.Stream.WriteAsync(data, token).ConfigureAwait(false);
            await session.Stream.FlushAsync(token).ConfigureAwait(false);
        }
        finally
        {
            session.WriteLock.Release();
        }
    }

    private void RemoveClient(ClientSession session)
    {
        if (_clients.TryRemove(session.Id, out _))
        {
            Log($"TCP client disconnected: {session.RemoteEndPoint}");
            session.Dispose();
            ClientCountChanged?.Invoke(this, _clients.Count);
        }
    }

    private void Log(string message) => LogMessage?.Invoke(this, message);

    public void Dispose()
    {
        Stop();
    }
}
