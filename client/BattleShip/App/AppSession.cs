using BattleShip.Network;

namespace BattleShip.App;

/// <summary>
/// Phiên làm việc dùng chung cho cả ứng dụng: MỘT <see cref="INetworkClient"/> và người dùng đang đăng nhập.
/// Các form lấy client từ đây, KHÔNG tự tạo client riêng (nếu không, sang form khác là mất kết nối và phiên đăng nhập).
/// </summary>
public static class AppSession
{
    private static INetworkClient? _client;

    /// <summary>Audio manager dùng chung trong suốt vòng đời ứng dụng.</summary>
    public static AudioManager Audio { get; } = new();

    public static AppConfig Config { get; private set; } = new();

    public static INetworkClient Client =>
        _client ?? throw new InvalidOperationException("AppSession.Start chưa được gọi.");

    /// <summary>Người chơi đang đăng nhập; null nếu chưa.</summary>
    public static LoginInfo? CurrentUser { get; set; }

    /// <summary>
    /// Gọi một lần khi khởi động, trên luồng giao diện (để event của client quay về đúng luồng).
    /// </summary>
    public static void Start(AppConfig? config = null, Func<AppConfig, INetworkClient>? factory = null)
    {
        Config = config ?? AppConfig.Load();
        _client = (factory ?? CreateClient)(Config);
        CurrentUser = null;
    }

    private static INetworkClient CreateClient(AppConfig config)
    {
        if (config.UseMock)
            return new MockNetworkClient(SynchronizationContext.Current);

        return new NetworkClient(SynchronizationContext.Current, useTls: config.UseTls);
    }

    public static void SelectServer(string host, int port)
    {
        Config = new AppConfig
        {
            AutoDiscover = Config.AutoDiscover,
            UseMock = Config.UseMock,
            UseTls = Config.UseTls,
            ServerHost = host,
            ServerPort = port
        };
    }

    /// <summary>Kết nối tới server (theo cấu hình) nếu chưa kết nối. Quá thời gian chờ thì ném lỗi.</summary>
    public static async Task EnsureConnectedAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        if (Client.State != SessionState.Disconnected)
            return;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout ?? TimeSpan.FromSeconds(5));
        await Client.ConnectAsync(Config.ServerHost, Config.ServerPort, cts.Token);
    }

    /// <summary>Đăng xuất: ngắt kết nối và xóa người dùng hiện tại. Lần đăng nhập sau sẽ kết nối lại.</summary>
    public static async Task LogoutAsync()
    {
        CurrentUser = null;
        Audio.StopAll();
        await Client.DisconnectAsync();
    }

    /// <summary>Dọn dẹp khi thoát ứng dụng.</summary>
    public static async Task ShutdownAsync()
    {
        CurrentUser = null;
        try
        {
            if (_client is not null)
            {
                await _client.DisposeAsync();
                _client = null;
            }
        }
        finally
        {
            Audio.Dispose();
        }
    }
}
