using Gaia.Services;

namespace Melnikov.Models;

public sealed record AuthenticationSettings
    : ObjectStorageValue<AuthenticationSettings>,
        IStaticFactory<AuthenticationSettings>
{
    public required string Token { get; set; } = string.Empty;
    public required string LoginOrEmail { get; init; } = string.Empty;
    public required bool IsRememberMe { get; init; }

    public static AuthenticationSettings Create()
    {
        return new()
        {
            IsRememberMe = false,
            LoginOrEmail = string.Empty,
            Token = string.Empty,
        };
    }
}
