using BattleShip.App;
using BattleShip.Network;
using System.Net;

namespace BattleShip.Forms;

/// <summary>
/// Form đăng nhập. Địa chỉ server và cổng lấy từ appsettings.json (không nhập ở đây).
/// Đăng nhập thành công thì đóng với <see cref="DialogResult.OK"/>; người chơi hiện tại nằm trong
/// <see cref="AppSession.CurrentUser"/>. Đóng cửa sổ thì trả về Cancel (thoát ứng dụng).
/// </summary>
public class FormLogin : Form
{
    private readonly TextBox _username = Theme.Input();
    private readonly TextBox _password = Theme.Input(password: true);
    private readonly Button _loginButton = Theme.PrimaryButton("Đăng nhập");
    private readonly LinkLabel _registerLink = Theme.Link("Chưa có tài khoản? Đăng ký");
    private readonly LinkLabel _forgotPasswordLink = Theme.Link("Quên mật khẩu?");
    private readonly Label _status = Theme.Status();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ComboBox _servers = new() { Width = Theme.ContentWidth };
    private readonly Button _connect = Theme.PrimaryButton("Kết nối");
    private readonly LinkLabel _retry = Theme.Link("Tìm lại máy chủ");
    private bool _busy;
    private bool _needsServer;
    private bool DiscoveryEnabled => AppSession.Config.AutoDiscover
        && !AppSession.Config.UseMock && !AppSession.Config.UseTls;

    public FormLogin()
    {
        Text = "BattleShip - Đăng nhập";
        Theme.ApplyForm(this, 460, DiscoveryEnabled ? 660 : 475);

        var column = Theme.Column();
        column.Controls.Add(Theme.Heading("BATTLESHIP"));
        column.Controls.Add(Theme.FieldLabel("Tên đăng nhập"));
        column.Controls.Add(_username);
        column.Controls.Add(Theme.FieldLabel("Mật khẩu"));
        column.Controls.Add(_password);
        column.Controls.Add(_loginButton);
        column.Controls.Add(_registerLink);
        column.Controls.Add(_forgotPasswordLink);
        column.Controls.Add(_status);
        if (DiscoveryEnabled)
        {
            _needsServer = true;
            column.Controls.Add(_servers);
            column.Controls.Add(_connect);
            column.Controls.Add(_retry);
            SetPicker(false);
            _retry.LinkClicked += async (_, _) => await DiscoverAsync();
            _connect.Click += async (_, _) => await ConnectSelectedAsync();
        }
        Controls.Add(column);

        AcceptButton = _loginButton; // Enter = Đăng nhập
        _loginButton.Click += async (_, _) => await LoginAsync();
        _registerLink.LinkClicked += (_, _) => OpenRegister();
        _forgotPasswordLink.LinkClicked += (_, _) => OpenForgotPassword();
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _username.Focus();
        if (DiscoveryEnabled) await DiscoverAsync();
    }

    private void SetPicker(bool visible)
    {
        _servers.Visible = _connect.Visible = _retry.Visible = visible;
        AcceptButton = visible ? _connect : _loginButton;
    }

    private async Task DiscoverAsync()
    {
        if (_busy) return;
        SetBusy(true);
        SetPicker(false);
        Theme.ShowProgress(_status, "Đang tìm máy chủ trong mạng LAN…");
        try
        {
            var servers = await LanDiscovery.FindAsync(_lifetime.Token);
            if (_lifetime.IsCancellationRequested) return;
            _servers.Items.Clear();
            _servers.Items.AddRange(servers);
            if (servers.Length > 0) _servers.SelectedIndex = 0;
            else _servers.Text = string.Empty;
            if (servers.Length == 1) await ConnectEndpointAsync(servers[0].Endpoint);
            else
            {
                SetPicker(true);
                Theme.ShowProgress(_status, servers.Length == 0
                    ? "Chưa thấy máy chủ. Tìm lại hoặc nhập IP:cổng."
                    : "Chọn máy chủ rồi bấm Kết nối.");
            }
        }
        catch (Exception ex) { ShowConnectError(ex); }
        finally { if (!_lifetime.IsCancellationRequested) SetBusy(false); }
    }

    private async Task ConnectSelectedAsync()
    {
        if (_busy) return;
        var endpoint = (_servers.SelectedItem as LanServer)?.Endpoint;
        if (endpoint == null)
        {
            var value = _servers.Text.Trim();
            if (IPAddress.TryParse(value, out var address))
                endpoint = new IPEndPoint(address, AppSession.Config.ServerPort);
            else if (!IPEndPoint.TryParse(value, out endpoint) || endpoint.Port == 0)
            {
                Theme.ShowError(_status, "Nhập địa chỉ IP hoặc IP:cổng hợp lệ.");
                return;
            }
        }
        SetBusy(true);
        try { await ConnectEndpointAsync(endpoint); }
        catch (Exception ex) { ShowConnectError(ex); }
        finally { if (!_lifetime.IsCancellationRequested) SetBusy(false); }
    }

    private async Task ConnectEndpointAsync(IPEndPoint endpoint)
    {
        AppSession.SelectServer(endpoint.Address.ToString(), endpoint.Port);
        Theme.ShowProgress(_status, $"Đang kết nối tới server…");
        await AppSession.EnsureConnectedAsync(cancellationToken: _lifetime.Token);
        if (_lifetime.IsCancellationRequested) return;
        _needsServer = false;
        SetPicker(false);
        Theme.ShowInfo(_status, $"Đã kết nối tới server");
    }

    private void ShowConnectError(Exception ex)
    {
        if (_lifetime.IsCancellationRequested) return;
        SetPicker(true);
        Theme.ShowError(_status, ErrorTexts.FromException(ex, AppSession.Config));
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _lifetime.Cancel();
        base.OnFormClosed(e);
    }

    private async Task LoginAsync()
    {
        if (_busy)
            return;

        var username = _username.Text.Trim();
        var password = _password.Text;
        if (username.Length == 0 || password.Length == 0)
        {
            Theme.ShowError(_status, "Hãy nhập tên đăng nhập và mật khẩu.");
            return;
        }

        SetBusy(true);
        Theme.ShowProgress(_status, "Đang kết nối tới server...");
        try
        {
            await AppSession.EnsureConnectedAsync();
            Theme.ShowProgress(_status, "Đang đăng nhập...");
            AppSession.CurrentUser = await AppSession.Client.LoginAsync(username, password);
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex)
        {
            if (DiscoveryEnabled && AppSession.Client.State == SessionState.Disconnected)
            {
                _needsServer = true;
                SetPicker(true);
            }
            Theme.ShowError(_status, ErrorTexts.FromException(ex, AppSession.Config));
        }
        finally
        {
            if (!IsDisposed)
                SetBusy(false);
        }
    }

    private void OpenRegister()
    {
        if (_busy)
            return;

        using var register = new FormRegister(_username.Text.Trim());
        if (register.ShowDialog(this) == DialogResult.OK)
        {
            _username.Text = register.RegisteredUsername;
            _password.Clear();
            _password.Focus();
            Theme.ShowInfo(_status, "Đăng ký thành công. Hãy đăng nhập.");
        }
    }

    private void OpenForgotPassword()
    {
        if (_busy)
            return;

        using var forgot = new FormForgotPassword();
        if (forgot.ShowDialog(this) == DialogResult.OK)
        {
            _password.Clear();
            _password.Focus();
            Theme.ShowInfo(_status, "Đặt lại mật khẩu thành công. Hãy đăng nhập với mật khẩu mới.");
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _loginButton.Enabled = !busy && !_needsServer;
        _username.Enabled = !busy;
        _password.Enabled = !busy;
    }
}
