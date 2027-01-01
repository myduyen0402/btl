using System.Text;

namespace JobPortal.BLL;

public static class NewPassword
{
    public static bool Valid(string password) => password.Length >= 12 && !password.Contains('\0')
        && Encoding.UTF8.GetByteCount(password) <= 72 && password.Any(char.IsLetter) && password.Any(char.IsDigit);
}
