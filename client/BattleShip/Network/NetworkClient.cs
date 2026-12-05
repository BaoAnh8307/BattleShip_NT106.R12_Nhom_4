using System.Collections.Concurrent;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BattleShip.Network;

/// <summary>TCP client tương thích giao thức server Python trong PROTOCOL.md v1.</summary>
public sealed class NetworkClient : INetworkClient
{
    private const int ProtocolVersion = 1;
    private const int MaxLineBytes = 64 * 1024;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(10);
    private static readonly Regex UsernameRule = new("^[A-Za-z0-9_]{3,20}$", RegexOptions.Compiled);

    private readonly object _stateLock = new();
    private readonly UiDispatcher _ui;
    private readonly bool _useTls;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();

    private TcpClient? _tcp;
    private Stream? _stream;
    private CancellationTokenSource? _lifetime;
    private Task? _receiveTask;
    private Task? _heartbeatTask;
    private int _seq;
    private SessionState _state = SessionState.Disconnected;
    private DateTimeOffset _lastReceive = DateTimeOffset.UtcNow;
    private DateTimeOffset _lastSend = DateTimeOffset.UtcNow;
    private int _lost;
    private string? _lastServerError;
    private bool _disposed;

    public NetworkClient(SynchronizationContext? uiContext = null, bool useTls = false)
    {
        _ui = new UiDispatcher(uiContext);
        _useTls = useTls;
    }

    public SessionState State
    {
        get { lock (_stateLock) return _state; }
    }

    public event Action<MatchFoundInfo>? OnMatchFound;
    public event Action<string>? OnMatchCancelled;
    public event Action? OnGameStart;
    public event Action<FireResultInfo>? OnFireResult;
    public event Action<FireResultInfo>? OnOpponentFired;
    public event Action<GameOverInfo>? OnGameOver;
    public event Action<string>? OnDisconnected;

    public async Task ConnectAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (string.IsNullOrWhiteSpace(host))
            throw new ArgumentException("Host không được để trống.", nameof(host));
        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port));
        if (State != SessionState.Disconnected)
            throw new InvalidOperationException("Client đã kết nối hoặc đang kết nối.");

        var tcp = new TcpClient();
        Stream? stream = null;
        try
        {
            await tcp.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
            stream = tcp.GetStream();
            if (_useTls)
            {
                var tls = new SslStream(stream);
                stream = tls;
                await tls.AuthenticateAsClientAsync(
                    new SslClientAuthenticationOptions { TargetHost = host },
                    cancellationToken).ConfigureAwait(false);
            }

            _lifetime?.Dispose();
            _lost = 0;
            _lastServerError = null;
            _tcp = tcp;
            _stream = stream;
            _lifetime = new CancellationTokenSource();
            SetState(SessionState.Connected);
            var now = DateTimeOffset.UtcNow;
            _lastReceive = now;
            _lastSend = now;
            _receiveTask = ReceiveLoopAsync(stream, _lifetime.Token);
            _heartbeatTask = HeartbeatLoopAsync(_lifetime.Token);
        }
        catch
        {