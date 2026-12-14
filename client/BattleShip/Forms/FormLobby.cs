using BattleShip.App;
using BattleShip.Network;

namespace BattleShip.Forms;

public sealed class FormLobby : Form
{
    private readonly INetworkClient _client = AppSession.Client;
    private readonly Button _create = Theme.PrimaryButton("Tạo phòng");
    private readonly Button _find = Theme.PrimaryButton("Tìm trận");
    private readonly Button _logout = Theme.PrimaryButton("Đăng xuất");
    private readonly Button _stats = Theme.PrimaryButton("Thống kê / Lịch sử");
    private readonly Label _status = Theme.Status();
    private readonly ChatPanel _chat = new("Chat sảnh", ChatMessage.LobbyHistoryLimit);
    private readonly Func<Form>? _createStats;
    private bool _waiting;
    private bool _placing;
    private bool _leaving;

    public FormLobby(Func<Form>? createStats = null)
    {
        _createStats = createStats;
        Text = "BattleShip - Sảnh";
        Theme.ApplyForm(this, 980, 478);
        Theme.FitToWorkingArea(this);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(20),
            ColumnCount = 2,
            RowCount = 2
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Field,
            Padding = new Padding(12, 4, 4, 4),
            ColumnCount = 2,
            RowCount = 1
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
        header.Size = Size.Empty;

        var greeting = Theme.FieldLabel($"Xin chào, {AppSession.CurrentUser?.Username}");
        greeting.ForeColor = Theme.Text;
        greeting.Dock = DockStyle.Fill;
        greeting.Width = 0;
        greeting.TextAlign = ContentAlignment.MiddleLeft;
        _logout.Dock = DockStyle.Fill;
        _logout.Width = 0;
        _logout.Margin = new Padding(2);

        header.Controls.Add(greeting, 0, 0);
        header.Controls.Add(_logout, 1, 0);

        var actions = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(4, 34, 20, 0),
            ColumnCount = 1,
            RowCount = 5
        };
        actions.RowStyles.Add(new RowStyle(SizeType.Absolute, 74));
        actions.RowStyles.Add(new RowStyle(SizeType.Absolute, 74));
        actions.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        actions.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _create.Size = _find.Size = new Size(250, 58);
        _create.Anchor = _find.Anchor = AnchorStyles.None;
        _status.Dock = DockStyle.Fill;
        _status.Width = 0;
        _stats.Width = 220;
        _stats.Anchor = AnchorStyles.None;
        actions.Controls.Add(_create, 0, 0);
        actions.Controls.Add(_find, 0, 1);
        actions.Controls.Add(_status, 0, 2);
        actions.Controls.Add(_stats, 0, 3);

        _chat.Dock = DockStyle.Fill;
        _chat.Size = Size.Empty;
        _chat.Margin = new Padding(12, 16, 2, 0);
        _chat.SendAsync = _client.SendLobbyChatAsync;

        layout.Controls.Add(header, 0, 0);
        layout.SetColumnSpan(header, 2);
        layout.Controls.Add(actions, 0, 1);
        layout.Controls.Add(_chat, 1, 1);
        Controls.Add(layout);

        _find.Click += async (_, _) => await OpenRoomsAsync(false);
        _create.Click += async (_, _) => await OpenRoomsAsync(true);
        _logout.Click += async (_, _) => await ReturnToLoginAsync();
        foreach (var button in new[] { _create, _find, _logout, _stats })
            button.Click += (_, _) => AppSession.Audio.PlaySfx(AudioCue.UiClick);
        _stats.Click += (_, _) =>
        {
            if (_createStats is null) return;
            using var stats = _createStats();
            stats.ShowDialog(this);
        };
        UpdateButtons();
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        StartLobbyMusic();
        _client.OnDisconnected += Disconnected;
        _client.OnGameOver += GameOver;
        _client.OnChatMessage += ChatReceived;
        await RefreshChatAsync();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _leaving = true;
        _client.OnDisconnected -= Disconnected;
        _client.OnGameOver -= GameOver;
        _client.OnChatMessage -= ChatReceived;
        base.OnFormClosed(e);
    }

    private void StartLobbyMusic()
    {
        AppSession.Audio.PlayLobbyBgm();
        if (AppSession.Audio.LastError is { Length: > 0 } error)
            Theme.ShowError(_status, $"Không phát được nhạc sảnh: {error}");
    }

    private void UpdateButtons()
    {
        bool idle = !_leaving && !_waiting && !_placing && _client.State == SessionState.Authed;
        _create.Enabled = _find.Enabled = idle;
        _stats.Enabled = idle && _createStats != null;
        _logout.Enabled = !_leaving && !_waiting;
        _chat.CanSend = idle;
    }

    private void ChatReceived(ChatMessage message)
    {
        if (!_leaving && message.MatchId is null)
            _chat.AddMessage(message);
    }

    private async Task RefreshChatAsync()
    {
        if (_leaving || _client.State != SessionState.Authed) return;
        try
        {
            var messages = await _client.GetLobbyChatAsync();
            if (!_leaving) _chat.AddHistory(messages);
        }
        catch (Exception ex)
        {
            if (!_leaving && !_waiting)
                _chat.ShowError(ErrorTexts.FromException(ex, AppSession.Config));
        }
    }

    private async Task OpenRoomsAsync(bool host)
    {
        if (_waiting || _leaving) return;
        _waiting = true;
        UpdateButtons();
        try
        {
            do
            {
                RoomInfo room;
                if (host) room = await _client.CreateRoomAsync();
                else
                {
                    using var list = new FormRoomList();
                    if (list.ShowDialog(this) != DialogResult.OK || list.JoinedRoom == null) return;
                    room = list.JoinedRoom;
                }

                if (_leaving) return;
                using var waitingRoom = new FormRoom(room, host);
                waitingRoom.ShowDialog(this);
                if (_leaving || _client.State == SessionState.Disconnected) return;
                if (waitingRoom.Match is { } match)
                {
                    await PlayMatchAsync(match);
                    return;
                }
            } while (!host);
        }
        catch (Exception ex)
        {
            if (!_leaving) Theme.ShowError(_status, ErrorTexts.FromException(ex, AppSession.Config));
        }
        finally
        {
            _waiting = false;
            if (!_leaving)
            {
                UpdateButtons();
                await RefreshChatAsync();
            }
        }
    }

    private async Task PlayMatchAsync(MatchFoundInfo match)
    {
        _placing = true;
        UpdateButtons();
        Theme.ShowInfo(_status, $"Đã tìm thấy đối thủ: {match.Opponent}");

        using var place = new FormPlaceShips(match);
        // GAME_START có thể tới ngay trước tin nhắn đầu tiên, lúc cửa sổ đặt tàu đang đóng.
        var initialChat = new List<ChatMessage>();
        void CaptureChat(ChatMessage message)
        {
            if (match.MatchId is not null && message.MatchId == match.MatchId)
                initialChat.Add(message);
        }

        DialogResult result;
        _client.OnChatMessage += CaptureChat;
        try
        {
            result = place.ShowDialog(this);
        }
        finally
        {
            _client.OnChatMessage -= CaptureChat;
        }

        if (result == DialogResult.Abort || _client.State == SessionState.Disconnected)
        {
            _placing = false;
            await ReturnToLoginAsync();
            return;
        }

        if (result == DialogResult.OK)
        {
            var battleResult = await BattleFlow.RunAsync(this, match, place.PlacedShips, initialChat);
            _placing = false;

            if (battleResult == DialogResult.Abort || _client.State == SessionState.Disconnected)
            {
                await ReturnToLoginAsync();
                return;
            }

            StartLobbyMusic();
            Theme.ShowInfo(_status, "Ván đã kết thúc. Bạn có thể tìm trận mới.");
        }
        else
        {
            _placing = false;
            StartLobbyMusic();
            Theme.ShowProgress(_status, "Đã quay lại sảnh.");
        }
        UpdateButtons();
    }

    private void GameOver(GameOverInfo result)
    {
        if (_leaving || _placing) return;
        Theme.ShowInfo(_status, "Ván đã kết thúc. Bạn có thể tìm trận mới.");
        UpdateButtons();
    }

    private async void Disconnected(string reason)
    {
        if (_leaving || _placing) return;
        await ReturnToLoginAsync(reason);
    }

    private async Task ReturnToLoginAsync(string? reason = null)
    {
        if (_leaving) return;
        _leaving = true;
        AppSession.Audio.StopAll();
        UpdateButtons();
        foreach (var child in OwnedForms) child.DialogResult = DialogResult.Abort;
        if (reason != null)
            MessageBox.Show(this, reason, "Mất kết nối", MessageBoxButtons.OK, MessageBoxIcon.Warning);

        try
        {
            await AppSession.LogoutAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ErrorTexts.FromException(ex, AppSession.Config),
                "BattleShip", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        if (!IsDisposed)
            DialogResult = DialogResult.Retry;
    }
}
