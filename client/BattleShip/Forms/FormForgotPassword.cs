using BattleShip.App;
using BattleShip.Network;

namespace BattleShip.Forms;

/// <summary>
/// Form khôi phục mật khẩu bằng mã OTP gửi qua Gmail SMTP từ server.
/// Bước 1: Nhập email đã đăng ký và bấm Gửi mã OTP (FORGOT_PASSWORD).
/// Bước 2: Nhập mã OTP 6 chữ số cùng mật khẩu mới để đặt lại (RESET_PASSWORD).
/// </summary>
public class FormForgotPassword : Form
{
    private const int ResendCooldownSeconds = 30;

    private readonly TextBox _email = Theme.Input();
    private readonly Button _sendOtpButton = Theme.PrimaryButton("Gửi mã OTP");
    private readonly TextBox _otp = Theme.Input();
    private readonly TextBox _newPassword = Theme.Input(password: true);
    private readonly TextBox _confirmPassword = Theme.Input(password: true);
    private readonly Button _resetButton = Theme.PrimaryButton("Đặt lại mật khẩu");
    private readonly LinkLabel _backLink = Theme.Link("Quay lại đăng nhập");
    private readonly Label _status = Theme.Status();
    private readonly System.Windows.Forms.Timer _cooldownTimer = new() { Interval = 1000 };

    private bool _busy;
    private int _cooldownRemaining;

    public FormForgotPassword()
    {
        Text = "BattleShip - Quên mật khẩu";
        Theme.ApplyForm(this, 460, 675);
        StartPosition = FormStartPosition.CenterParent;
        KeyPreview = true;

        _otp.MaxLength = 6;
        _resetButton.BackColor = Theme.Success;
        _resetButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(62, 200, 140);
        _status.Height = 52;

        var column = Theme.Column();
        column.Controls.Add(Theme.Heading("QUÊN MẬT KHẨU", 20f));
        column.Controls.Add(Theme.FieldLabel("Email đã đăng ký"));
        column.Controls.Add(_email);
        column.Controls.Add(_sendOtpButton);
        column.Controls.Add(Theme.FieldLabel("Mã OTP (6 chữ số)"));
        column.Controls.Add(_otp);
        column.Controls.Add(Theme.FieldLabel("Mật khẩu mới"));
        column.Controls.Add(_newPassword);
        column.Controls.Add(Theme.FieldLabel("Nhập lại mật khẩu mới"));
        column.Controls.Add(_confirmPassword);
        column.Controls.Add(_resetButton);
        column.Controls.Add(_backLink);
        column.Controls.Add(_status);
        Controls.Add(column);

        AcceptButton = _sendOtpButton;
        _sendOtpButton.Click += async (_, _) => await SendOtpAsync();
        _resetButton.Click += async (_, _) => await ResetPasswordAsync();
        _backLink.LinkClicked += (_, _) => GoBack();
        _cooldownTimer.Tick += (_, _) => OnCooldownTick();
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
                GoBack();
        };
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _email.Focus();
    }

    private async Task SendOtpAsync()
    {
        if (_busy || _cooldownRemaining > 0)
            return;

        string email = _email.Text.Trim();
        string? error = InputRules.ValidateEmail(email);
        if (error is not null)
        {
            Theme.ShowError(_status, error);
            _email.Focus();
            return;
        }

        SetBusy(true);
        Theme.ShowProgress(_status, "Đang gửi yêu cầu mã OTP tới server...");
        try
        {
            await AppSession.EnsureConnectedAsync();
            await AppSession.Client.ForgotPasswordAsync(email);

            StartCooldown();
            AcceptButton = _resetButton;
            _otp.Focus();

            if (AppSession.Client is MockNetworkClient mock && mock.LastIssuedMockOtp is { } mockOtp)
            {
                Theme.ShowInfo(_status, $"[Mock] Mã OTP của bạn là: {mockOtp} (hiệu lực 5 phút).");
            }
            else
            {
                Theme.ShowInfo(_status, "Đã gửi mã OTP tới Gmail của bạn (hiệu lực 5 phút). Kiểm tra cả Spam nếu chưa thấy.");
            }
        }
        catch (Exception ex)
        {
            Theme.ShowError(_status, ErrorTexts.FromException(ex, AppSession.Config));
        }
        finally
        {
            if (!IsDisposed)
                SetBusy(false);
        }
    }

    private async Task ResetPasswordAsync()
    {
        if (_busy)
            return;

        string email = _email.Text.Trim();
        string otp = _otp.Text.Trim();
        string newPassword = _newPassword.Text;
        string confirm = _confirmPassword.Text;

        string? error = InputRules.ValidateEmail(email)
                        ?? InputRules.ValidateOtp(otp)
                        ?? InputRules.ValidatePassword(newPassword)
                        ?? InputRules.ValidateConfirm(newPassword, confirm);
        if (error is not null)
        {
            Theme.ShowError(_status, error);
            return;
        }

        SetBusy(true);
        Theme.ShowProgress(_status, "Đang xác thực OTP và cập nhật mật khẩu...");
        try
        {
            await AppSession.EnsureConnectedAsync();
            await AppSession.Client.ResetPasswordAsync(email, otp, newPassword);
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex)
        {
            Theme.ShowError(_status, ErrorTexts.FromException(ex, AppSession.Config));
        }
        finally
        {
            if (!IsDisposed)
                SetBusy(false);
        }
    }

    private void StartCooldown()
    {
        _cooldownRemaining = ResendCooldownSeconds;
        UpdateSendOtpButton();
        _cooldownTimer.Start();
    }

    private void OnCooldownTick()
    {
        if (_cooldownRemaining > 0)
            _cooldownRemaining--;

        if (_cooldownRemaining <= 0)
            _cooldownTimer.Stop();

        UpdateSendOtpButton();
    }

    private void UpdateSendOtpButton()
    {
        if (_cooldownRemaining > 0)
        {
            _sendOtpButton.Enabled = false;
            _sendOtpButton.Text = $"Gửi lại OTP ({_cooldownRemaining}s)";
        }
        else
        {
            _sendOtpButton.Enabled = !_busy;
            _sendOtpButton.Text = "Gửi mã OTP";
        }
    }

    private void GoBack()
    {
        if (!_busy)
            DialogResult = DialogResult.Cancel;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _email.Enabled = !busy;
        _otp.Enabled = !busy;
        _newPassword.Enabled = !busy;
        _confirmPassword.Enabled = !busy;
        _resetButton.Enabled = !busy;
        UpdateSendOtpButton();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cooldownTimer.Stop();
            _cooldownTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
