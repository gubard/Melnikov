using System.IdentityModel.Tokens.Jwt;
using System.Runtime.CompilerServices;
using Avalonia.Threading;
using Gaia.Helpers;
using Gaia.Models;
using Gaia.Services;
using Inanna.Models;
using Manis.Contract.Models;
using Manis.Contract.Services;
using Melnikov.Helpers;
using Melnikov.Models;
using Microsoft.Extensions.Logging;

namespace Melnikov.Services;

public interface IAuthenticationUiService
{
    TokenResult? Token { get; }
    ConfiguredValueTaskAwaitable LogoutAsync(CancellationToken ct);
    ConfiguredValueTaskAwaitable LoginAsync(string token, CancellationToken ct);
    ConfiguredValueTaskAwaitable InvokeGlobalAsync(Func<ConfiguredValueTaskAwaitable> action);

    ConfiguredValueTaskAwaitable<Result<ManisGetResponse>> GetAsync(
        ManisGetRequest request,
        bool isSaveToken,
        CancellationToken ct
    );

    ConfiguredValueTaskAwaitable<Result<ManisPostResponse>> PostAsync(
        Guid idempotentId,
        ManisPostRequest request,
        CancellationToken ct
    );
}

public sealed class AuthenticationUiService : IAuthenticationUiService
{
    public AuthenticationUiService(
        IAuthenticationService authenticationService,
        IObjectStorage objectStorage,
        AppState appState,
        JwtSecurityTokenHandler jwtSecurityTokenHandler,
        ILogger logger
    )
    {
        _authenticationService = authenticationService;
        _objectStorage = objectStorage;
        _appState = appState;
        _jwtSecurityTokenHandler = jwtSecurityTokenHandler;
        _logger = logger;
    }

    public TokenResult? Token { get; private set; }

    public ConfiguredValueTaskAwaitable LogoutAsync(CancellationToken ct)
    {
        return LogoutCore(ct).ConfigureAwait(false);
    }

    public ConfiguredValueTaskAwaitable LoginAsync(string token, CancellationToken ct)
    {
        Token = new() { Token = token };
        UpdateUser();

        return TaskHelper.ConfiguredCompletedTask;
    }

    public ConfiguredValueTaskAwaitable InvokeGlobalAsync(Func<ConfiguredValueTaskAwaitable> action)
    {
        return InvokeGlobalCore(action).ConfigureAwait(false);
    }

    public ConfiguredValueTaskAwaitable<Result<ManisGetResponse>> GetAsync(
        ManisGetRequest request,
        bool isSaveToken,
        CancellationToken ct
    )
    {
        return GetCore(request, isSaveToken, ct).ConfigureAwait(false);
    }

    public ConfiguredValueTaskAwaitable<Result<ManisPostResponse>> PostAsync(
        Guid idempotentId,
        ManisPostRequest request,
        CancellationToken ct
    )
    {
        return _authenticationService.PostAsync(idempotentId, request, ct);
    }

    private readonly IAuthenticationService _authenticationService;
    private readonly IObjectStorage _objectStorage;
    private readonly AppState _appState;
    private readonly JwtSecurityTokenHandler _jwtSecurityTokenHandler;
    private readonly ILogger _logger;

    private async ValueTask InvokeGlobalCore(Func<ConfiguredValueTaskAwaitable> action)
    {
        await Dispatcher.UIThread.InvokeAsync(() => _appState.User = null);
        await action.Invoke();
        UpdateUser();
    }

    private async ValueTask LogoutCore(CancellationToken ct)
    {
        Token = null;
        UpdateUser();
        var authenticationSettings = await _objectStorage.LoadAsync<AuthenticationSettings>(ct);
        authenticationSettings.Token = string.Empty;
        await _objectStorage.SaveAsync(authenticationSettings, ct);
    }

    private async ValueTask<Result<ManisGetResponse>> GetCore(
        ManisGetRequest request,
        bool isRememberMe,
        CancellationToken ct
    )
    {
        var result = await _authenticationService.GetAsync(request, ct);

        if (!result.TryGet(out var response, out var error))
        {
            return error;
        }

        var signIn = response.SignIns.First();
        Token = signIn.Value;

        if (isRememberMe)
        {
            await _objectStorage.SaveAsync(
                new AuthenticationSettings
                {
                    Token = Token.Token,
                    LoginOrEmail = signIn.Key,
                    IsRememberMe = isRememberMe,
                },
                ct
            );
        }
        else
        {
            await _objectStorage.SaveAsync(
                new AuthenticationSettings
                {
                    Token = string.Empty,
                    LoginOrEmail = signIn.Key,
                    IsRememberMe = isRememberMe,
                },
                ct
            );
        }

        UpdateUser();

        return response;
    }

    private void UpdateUser()
    {
        if (Token == null)
        {
            _logger.Logout();
            Dispatcher.UIThread.Invoke(() => _appState.User = null);
        }
        else
        {
            if (!_jwtSecurityTokenHandler.CanReadToken(Token.Token))
            {
                throw new("Invalid token");
            }

            var jwtSecurityToken = _jwtSecurityTokenHandler.ReadJwtToken(Token.Token);
            var id = Guid.Parse(jwtSecurityToken.Claims.GetNameIdentifierClaim().Value);
            DateTimeOffset validTo = jwtSecurityToken.ValidTo;

            if (validTo <= DateTimeOffset.Now)
            {
                Token = null;
                _logger.Logout();
                Dispatcher.UIThread.Invoke(() => _appState.User = null);

                return;
            }

            _logger.Login(id);

            Dispatcher.UIThread.Invoke(() =>
                _appState.User = new(
                    id,
                    jwtSecurityToken.Claims.GetNameClaim().Value,
                    jwtSecurityToken.Claims.GetEmailClaim().Value,
                    jwtSecurityToken.ValidTo
                )
            );
        }
    }
}
