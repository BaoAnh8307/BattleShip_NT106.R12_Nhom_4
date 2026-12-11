using System.Diagnostics;
using NAudio.Wave;

namespace BattleShip.App;

/// <summary>Các hiệu ứng âm thanh có sẵn trong Assets/Audio/SFX.</summary>
public enum AudioCue
{
    ShipPlace,
    Invalid,
    Fire,
    Hit,
    Sunk,
    TimerTick,
    UiClick
}

/// <summary>
/// Quản lý BGM/SFX dùng chung cho ứng dụng. Không phụ thuộc Network hoặc luật Gameplay.
/// Chuyển AudioFileReader (IEEE float) sang PCM 16-bit trước khi đưa cho WinMM WaveOut
/// để tương thích tốt hơn với các thiết bị âm thanh Windows.
/// </summary>
public sealed class AudioManager : IDisposable
{
    private const string LobbyBgm = "BGM/bgm_lobby.wav";
    private const string SetupBgm = "BGM/bgm_battle.wav";

    private readonly object _sync = new();
    private readonly string _audioRoot;
    private readonly List<ActivePlayback> _activeSfx = [];

    private WaveOut? _bgmOutput;
    private AudioFileReader? _bgmReader;
    private IWaveProvider? _bgmProvider;
    private string? _currentBgm;
    private string? _lastError;
    private bool _resultCuePlaying;
    private bool _lobbyRequested;
    private bool _disposed;

    public AudioManager()
        : this(Path.Combine(AppContext.BaseDirectory, "Assets", "Audio"))
    {
    }

    public AudioManager(string audioRoot)
    {
        _audioRoot = Path.GetFullPath(audioRoot ?? throw new ArgumentNullException(nameof(audioRoot)));
    }

    /// <summary>Lỗi phát gần nhất; null nếu chưa có lỗi.</summary>
    public string? LastError
    {
        get { lock (_sync) return _lastError; }
    }

    /// <summary>Cho biết BGM hiện tại đã được WaveOut khởi chạy hay chưa.</summary>
    public bool IsBgmPlaying
    {
        get { lock (_sync) return _bgmOutput?.PlaybackState == PlaybackState.Playing; }
    }

    /// <summary>Phát BGM sảnh; yêu cầu này được xếp hàng nếu cue kết quả còn phát.</summary>
    public void PlayLobbyBgm()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _lastError = null;
            _lobbyRequested = true;
            if (_resultCuePlaying) return;
            StartBgmLocked(LobbyBgm, volume: 0.48f);
        }
    }

    /// <summary>Phát BGM trong giai đoạn đặt tàu; sẽ dừng khi nhận GAME_START.</summary>
    public void PlaySetupBgm()
    {
        lock (_sync)
        {
            if (_disposed || _resultCuePlaying) return;
            _lastError = null;
            _lobbyRequested = false;
            StartBgmLocked(SetupBgm, volume: 0.44f);
        }
    }

    /// <summary>Dừng riêng BGM đặt tàu, không ảnh hưởng SFX.</summary>
    public void StopSetupBgm()
    {
        lock (_sync)
        {
            if (string.Equals(_currentBgm, SetupBgm, StringComparison.OrdinalIgnoreCase))
                StopBgmLocked();
        }
    }

    /// <summary>Dừng BGM hiện tại và hủy yêu cầu tự bật lại BGM sảnh.</summary>
    public void StopBgm()
    {
        lock (_sync)
        {
            _lobbyRequested = false;
            StopBgmLocked();
        }
    }

    public void PlaySfx(AudioCue cue)
    {
        var (file, volume) = cue switch
        {
            AudioCue.ShipPlace => ("SFX/sfx_ship_place.wav", 0.72f),
            AudioCue.Invalid => ("SFX/sfx_invalid.wav", 0.72f),
            AudioCue.Fire => ("SFX/sfx_fire.wav", 0.72f),
            AudioCue.Hit => ("SFX/sfx_hit.wav", 0.78f),
            AudioCue.Sunk => ("SFX/sfx_sunk.wav", 0.85f),
            AudioCue.TimerTick => ("SFX/sfx_timer_tick.wav", 0.60f),
            AudioCue.UiClick => ("SFX/sfx_ui_click.wav", 0.55f),
            _ => throw new ArgumentOutOfRangeException(nameof(cue), cue, "Hiệu ứng âm thanh không được hỗ trợ.")
        };

        lock (_sync)
        {
            if (_disposed || _resultCuePlaying) return;
            PlaySfxLocked(file, volume, isResultCue: false);
        }
    }

    /// <summary>Phát duy nhất cue Victory/Defeat; Lobby BGM chỉ phát sau khi cue này kết thúc.</summary>
    public void PlayResultCue(bool isVictory)
    {
        lock (_sync)
        {
            if (_disposed || _resultCuePlaying) return;
            _lastError = null;
            _lobbyRequested = false;
            StopBgmLocked();
            StopAllSfxLocked();
            _resultCuePlaying = true;
            PlaySfxLocked(isVictory ? "SFX/sfx_victory.wav" : "SFX/sfx_defeat.wav", 0.95f, isResultCue: true);
        }
    }

    /// <summary>Dừng toàn bộ âm thanh, dùng khi đăng xuất hoặc kết thúc phiên.</summary>
    public void StopAll()
    {
        lock (_sync)
        {
            _lobbyRequested = false;
            _resultCuePlaying = false;
            StopBgmLocked();
            StopAllSfxLocked();
        }
    }

    private void StartBgmLocked(string relativePath, float volume)
    {
        if (string.Equals(_currentBgm, relativePath, StringComparison.OrdinalIgnoreCase)
            && _bgmOutput?.PlaybackState == PlaybackState.Playing)
            return;

        StopBgmLocked();
        var path = ResolvePath(relativePath);
        if (!File.Exists(path))
        {
            SetErrorLocked($"Không tìm thấy file nhạc: {path}");
            return;
        }

        AudioFileReader? reader = null;
        WaveOut? output = null;
        try
        {
            reader = new AudioFileReader(path) { Volume = volume };
            // WaveOut/WinMM tương thích rộng nhất với PCM 16-bit; AudioFileReader phát float32.
            var pcmProvider = reader.ToWaveProvider16();
            IWaveProvider loopingProvider = new LoopingWaveProvider(pcmProvider, () => reader.Position = 0);
            output = CreateOutput();
            output.PlaybackStopped += OnBgmPlaybackStopped;
            output.Init(loopingProvider);

            _bgmReader = reader;
            _bgmProvider = loopingProvider;
            _bgmOutput = output;
            _currentBgm = relativePath;
            output.Play();

            if (output.PlaybackState != PlaybackState.Playing)
                SetErrorLocked($"Windows không bắt đầu phát nhạc '{relativePath}'. Hãy kiểm tra thiết bị đầu ra âm thanh.");
        }
        catch (Exception ex)
        {
            if (output is not null)
            {
                output.PlaybackStopped -= OnBgmPlaybackStopped;
                output.Dispose();
            }
            reader?.Dispose();
            _bgmReader = null;
            _bgmProvider = null;
            _bgmOutput = null;
            _currentBgm = null;
            SetErrorLocked($"Không thể phát nhạc '{relativePath}' ({path}): {ex.Message}");
        }
    }

    private static WaveOut CreateOutput() => new()
    {
        DeviceNumber = -1,
        BufferMilliseconds = 120,
        NumberOfBuffers = 3
    };

    private void OnBgmPlaybackStopped(object? sender, StoppedEventArgs args)
    {
        lock (_sync)
        {
            if (!ReferenceEquals(sender, _bgmOutput)) return;

            var output = _bgmOutput;
            var reader = _bgmReader;
            _bgmOutput = null;
            _bgmReader = null;
            _bgmProvider = null;
            var stoppedTrack = _currentBgm;
            _currentBgm = null;

            output!.PlaybackStopped -= OnBgmPlaybackStopped;
            output.Dispose();
            reader?.Dispose();

            if (args.Exception is not null)
                SetErrorLocked($"Nhạc '{stoppedTrack}' bị dừng do lỗi: {args.Exception.Message}");
        }
    }

    private void StopBgmLocked()
    {
        var output = _bgmOutput;
        var reader = _bgmReader;
        _bgmOutput = null;
        _bgmReader = null;
        _bgmProvider = null;
        _currentBgm = null;

        if (output is not null)
        {
            output.PlaybackStopped -= OnBgmPlaybackStopped;
            try { output.Stop(); }
            catch (Exception ex) { Trace.TraceWarning("Unable to stop BGM: {0}", ex.Message); }
            output.Dispose();
        }
        reader?.Dispose();
    }

    private void PlaySfxLocked(string relativePath, float volume, bool isResultCue)
    {
        var path = ResolvePath(relativePath);
        if (!File.Exists(path))
        {
            SetErrorLocked($"Không tìm thấy file hiệu ứng: {path}");
            CompleteResultCueLocked(isResultCue);
            return;
        }

        AudioFileReader? reader = null;
        WaveOut? output = null;
        ActivePlayback? playback = null;
        try
        {
            reader = new AudioFileReader(path) { Volume = volume };
            var provider = reader.ToWaveProvider16();
            output = CreateOutput();
            output.Init(provider);

            playback = new ActivePlayback(reader, provider, output, isResultCue);
            playback.StoppedHandler = (_, args) => OnPlaybackStopped(playback, args);
            output.PlaybackStopped += playback.StoppedHandler;
            _activeSfx.Add(playback);
            output.Play();
        }
        catch (Exception ex)
        {
            if (playback is not null)
            {
                _activeSfx.Remove(playback);
                if (playback.StoppedHandler is not null)
                    playback.Output.PlaybackStopped -= playback.StoppedHandler;
                playback.Dispose();
            }
            else
            {
                output?.Dispose();
                reader?.Dispose();
            }
            SetErrorLocked($"Không thể phát hiệu ứng '{relativePath}' ({path}): {ex.Message}");
            CompleteResultCueLocked(isResultCue);
        }
    }

    private void OnPlaybackStopped(ActivePlayback playback, StoppedEventArgs args)
    {
        lock (_sync)
        {
            if (!_activeSfx.Remove(playback)) return;
            if (playback.StoppedHandler is not null)
                playback.Output.PlaybackStopped -= playback.StoppedHandler;
            playback.Dispose();
            CompleteResultCueLocked(playback.IsResultCue);
            if (args.Exception is not null)
                SetErrorLocked($"Hiệu ứng âm thanh bị dừng do lỗi: {args.Exception.Message}");
        }
    }

    private void CompleteResultCueLocked(bool isResultCue)
    {
        if (!isResultCue) return;
        _resultCuePlaying = false;
        if (!_disposed && _lobbyRequested)
            StartBgmLocked(LobbyBgm, volume: 0.48f);
    }

    private void StopAllSfxLocked()
    {
        var playbacks = _activeSfx.ToArray();
        _activeSfx.Clear();
        foreach (var playback in playbacks)
        {
            if (playback.StoppedHandler is not null)
                playback.Output.PlaybackStopped -= playback.StoppedHandler;
            try { playback.Output.Stop(); }
            catch (Exception ex) { Trace.TraceWarning("Unable to stop SFX: {0}", ex.Message); }
            playback.Dispose();
        }
    }

    private string ResolvePath(string relativePath)
    {
        var relative = relativePath.Replace('/', Path.DirectorySeparatorChar);
        var candidates = new[]
        {
            Path.Combine(_audioRoot, relative),
            Path.Combine(Environment.CurrentDirectory, "Assets", "Audio", relative),
            Path.Combine(Environment.CurrentDirectory, "BattleShip", "Assets", "Audio", relative),
            Path.Combine(Environment.CurrentDirectory, "client", "BattleShip", "Assets", "Audio", relative)
        };
        return candidates.FirstOrDefault(File.Exists) ?? candidates[0];
    }

    private void SetErrorLocked(string message)
    {
        _lastError = message;
        Trace.TraceWarning("BattleShip audio: {0}", message);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _lobbyRequested = false;
            _resultCuePlaying = false;
            StopBgmLocked();
            StopAllSfxLocked();
        }
    }

    private sealed class ActivePlayback(
        AudioFileReader reader,
        IWaveProvider provider,
        WaveOut output,
        bool isResultCue) : IDisposable
    {
        public AudioFileReader Reader { get; } = reader;
        public IWaveProvider Provider { get; } = provider;
        public WaveOut Output { get; } = output;
        public bool IsResultCue { get; } = isResultCue;
        public EventHandler<StoppedEventArgs>? StoppedHandler { get; set; }

        public void Dispose()
        {
            Output.Dispose();
            Reader.Dispose();
        }
    }

    private sealed class LoopingWaveProvider(IWaveProvider source, Action rewind) : IWaveProvider
    {
        public WaveFormat WaveFormat => source.WaveFormat;

        public int Read(Span<byte> buffer)
        {
            var totalRead = 0;
            while (totalRead < buffer.Length)
            {
                var read = source.Read(buffer[totalRead..]);
                if (read > 0)
                {
                    totalRead += read;
                    continue;
                }

                rewind();
                read = source.Read(buffer[totalRead..]);
                if (read <= 0) break;
                totalRead += read;
            }
            return totalRead;
        }
    }
}
