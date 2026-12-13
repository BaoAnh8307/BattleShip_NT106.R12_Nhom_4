using System.Text.RegularExpressions;

namespace BattleShip.App;

/// <summary>
/// Quy tắc nhập liệu khi đăng ký (khớp mục 5.2 của PROTOCOL.md). Kiểm tra ngay ở client cho nhanh;
/// server vẫn kiểm tra lại. Mỗi hàm trả về câu báo lỗi, hoặc null nếu hợp lệ.
/// </summary>
public static class InputRules
{
    public const int UsernameMin = 3;
    public const int UsernameMax = 20;
    public const int PasswordMin = 6;
    public const int PasswordMax = 64;

    private static readonly Regex UsernamePattern = new("^[A-Za-z0-9_]+$", RegexOptions.Compiled);
    private static readonly Regex EmailPattern = new(@"^[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}$", RegexOptions.Compiled);
    private static readonly Regex OtpPattern = new("^[0-9]{6}$", RegexOptions.Compiled);

    public static string? ValidateUsername(string? username)
    {
        if (string.IsNullOrWhiteSpace(username))
            return "Hãy nhập tên đăng nhập.";

        var name = username.Trim();
        if (name.Length < UsernameMin || name.Length > UsernameMax)
            return $"Tên đăng nhập phải từ {UsernameMin} đến {UsernameMax} ký tự.";
        if (!UsernamePattern.IsMatch(name))
            return "Tên đăng nhập chỉ gồm chữ không dấu, số và dấu gạch dưới (_).";

        return null;
    }

    public static string? ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password))
            return "Hãy nhập mật khẩu.";
        if (password.Length < PasswordMin || password.Length > PasswordMax)
            return $"Mật khẩu phải từ {PasswordMin} đến {PasswordMax} ký tự.";

        return null;
    }

    public static string? ValidateConfirm(string? password, string? confirm) =>
        password == confirm ? null : "Mật khẩu nhập lại không khớp.";

    public static string? ValidateEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return "Hãy nhập địa chỉ email.";

        var cleaned = email.Trim();
        if (cleaned.Length > 255 || !EmailPattern.IsMatch(cleaned))
            return "Địa chỉ email không đúng định dạng.";

        return null;
    }

    public static string? ValidateOtp(string? otp)
    {
        if (string.IsNullOrWhiteSpace(otp))
            return "Hãy nhập mã OTP 6 chữ số.";

        if (!OtpPattern.IsMatch(otp.Trim()))
            return "Mã OTP phải gồm đúng 6 chữ số.";

        return null;
    }
}
