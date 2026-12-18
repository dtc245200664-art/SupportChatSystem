namespace Chat.Api.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Secret { get; set; } = "SupportChatSystem-Enterprise-SuperSecret-SigningKey-2026!";
    public string Issuer { get; set; } = "SupportChatSystem";
    public string Audience { get; set; } = "SupportChatClients";
    public int ExpiryMinutes { get; set; } = 480;
}
