namespace JobPortal.Model;

public sealed record AccessToken(string Token, string TokenType, int ExpiresIn, AccountView Account, string? RefreshToken = null, DateTime? RefreshExpiresAt = null);
