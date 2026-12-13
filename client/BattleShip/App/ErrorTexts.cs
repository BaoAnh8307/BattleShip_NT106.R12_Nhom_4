using System.Net.Sockets;
using System.Security.Authentication;
using BattleShip.Network;

namespace BattleShip.App;

/// <summary>Đổi lỗi (từ server hoặc từ mạng) thành câu tiếng Việt hiển thị cho người chơi.</summary>
public static class ErrorTexts
{
    private static readonly Dictionary<string, string> ByCode = new()
    {
        [ErrorCodes.AuthFailed] = "Sai tên đăng nhập hoặc mật khẩu.",
        [ErrorCodes.AlreadyLoggedIn] = "Tài khoản này đang đăng nhập ở nơi khác.",
        [ErrorCodes.UsernameTaken] = "Tên đăng nhập đã tồn tại, hãy chọn tên khác.",
        [ErrorCodes.InvalidUsername] = "Tên đăng nhập phải từ 3 đến 20 ký tự, gồm chữ không dấu, số hoặc dấu _.",
        [ErrorCodes.WeakPassword] = "Mật khẩu phải từ 6 đến 64 ký tự.",
        [ErrorCodes.EmailTaken] = "Email này đã được sử dụng cho tài khoản khác.",
        [ErrorCodes.InvalidEmail] = "Địa chỉ email không đúng định dạng.",
        [ErrorCodes.EmailNotFound] = "Không tìm thấy tài khoản nào sử dụng email này.",
        [ErrorCodes.InvalidOtp] = "Mã OTP không chính xác hoặc chưa được yêu cầu.",
        [ErrorCodes.OtpExpired] = "Mã OTP đã hết hạn. Vui lòng yêu cầu gửi lại mã mới.",
        [ErrorCodes.OtpLocked] = "Bạn đã nhập sai OTP quá 5 lần. Vui lòng yêu cầu mã mới.",
        [ErrorCodes.OtpCooldown] = "Vui lòng chờ trước khi yêu cầu gửi lại mã OTP.",
        [ErrorCodes.UnsupportedVersion] = "Phiên bản ứng dụng không khớp với server.",
        [ErrorCodes.BadState] = "Thao tác này không dùng được lúc này.",
        [ErrorCodes.ServerError] = "Server gặp lỗi, hãy thử lại sau.",
    };

    /// <summary>Câu báo lỗi cho một mã lỗi của giao thức; mã lạ thì dùng thông điệp server gửi kèm.</summary>
    public static string FromCode(string code, string? serverMessage = null)
    {
        if (ByCode.TryGetValue(code, out var text))
            return text;
        return string.IsNullOrWhiteSpace(serverMessage) ? $"Lỗi từ server ({code})." : serverMessage;
    }

    public static string FromException(Exception ex, AppConfig? config = null)
    {
        switch (ex)
        {
            case ServerErrorException serverError:
                return FromCode(serverError.Code, serverError.Message);
            case OperationCanceledException or TimeoutException:
                return "Hết thời gian chờ phản hồi từ server.";
            case AuthenticationException:
                return "Không xác thực được chứng chỉ TLS của server. Hãy kiểm tra tên miền và chứng chỉ.";
            case IOException or SocketException:
                return config is null
                    ? "Không kết nối được tới server."
                    : $"Không kết nối được tới server ({config.ServerHost}:{config.ServerPort}). Hãy kiểm tra server đã chạy chưa.";
            case InvalidOperationException:
                return "Chưa kết nối tới server. Hãy thử lại.";
            default:
                return $"Đã xảy ra lỗi: {ex.Message}";
        }
    }
}
