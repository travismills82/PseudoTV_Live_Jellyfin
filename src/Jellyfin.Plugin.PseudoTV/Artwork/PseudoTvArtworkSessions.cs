using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Jellyfin.Data;
using Jellyfin.Data.Queries;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Api;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Controller.Devices;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace Jellyfin.Plugin.PseudoTV.Artwork;

/// <summary>Bridges an authenticated Jellyfin session to stock browser image requests.</summary>
public sealed class PseudoTvArtworkSessions(IDeviceManager devices, TimeProvider clock)
{
    internal const string CookieName = "PseudoTVArtwork";
    private const int MaximumGrants = 512;
    private static readonly TimeSpan GrantLifetime = TimeSpan.FromMinutes(20);
    private readonly Dictionary<string, Grant> _grants = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    internal string? Issue(HttpContext http, Guid viewer)
    {
        if (http.User.FindFirst("Jellyfin-DeviceId")?.Value is not { Length: > 0 } deviceId ||
            http.User.FindFirst("Jellyfin-Token")?.Value is not { Length: > 0 } token)
        {
            return null;
        }

        var tokenHash = Hash(token);
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            var existing = _grants.FirstOrDefault(entry => entry.Value.Viewer == viewer &&
                entry.Value.DeviceId == deviceId && entry.Value.TokenHash == tokenHash &&
                entry.Value.Expires > now.AddMinutes(2));
            var key = existing.Key;
            if (key is null)
            {
                foreach (var expired in _grants.Where(entry => entry.Value.Expires <= now).Select(entry => entry.Key).ToArray())
                {
                    _grants.Remove(expired);
                }

                if (_grants.Count == MaximumGrants)
                {
                    _grants.Remove(_grants.MinBy(entry => entry.Value.Expires).Key);
                }

                key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                _grants[key] = new Grant(viewer, deviceId, tokenHash, now + GrantLifetime);
            }

            http.Response.Cookies.Append(CookieName, key, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Secure = http.Request.IsHttps,
                Path = (http.Request.PathBase.Value ?? string.Empty).TrimEnd('/') + "/Items",
                MaxAge = _grants[key].Expires - now
            });
            return key;
        }
    }

    internal async Task<(Guid Viewer, string? Grant)> AuthorizeAsync(
        HttpContext http, IUserManager users, IAuthService authentication, IAuthorizationService authorization)
    {
        var grantKey = http.Request.Cookies[CookieName];
        ClaimsPrincipal principal;
        if (http.User.Identity?.IsAuthenticated == true)
        {
            principal = http.User;
            grantKey = null;
        }
        else
        {
            // Supplying failed Jellyfin credentials may not fall through to a browser grant.
            if (grantKey is not { Length: 64 } || HasNativeCredentials(http.Request) || FindGrant(grantKey) is not { } grant)
            {
                return default;
            }

            var device = devices.GetDevices(new DeviceQuery { UserId = grant.Viewer, DeviceId = grant.DeviceId }).Items
                .FirstOrDefault(candidate => candidate.UserId == grant.Viewer && Hash(candidate.AccessToken) == grant.TokenHash);
            if (device is null)
            {
                return default;
            }

            // Authenticate with Jellyfin using the currently registered credential without retaining
            // it in the grant, changing the actual request, or exposing it to the client.
            var request = new DefaultHttpContext().Request;
            request.Headers.Authorization = $"MediaBrowser Token=\"{device.AccessToken}\"";
            AuthorizationInfo current;
            try
            {
                current = await authentication.Authenticate(request).ConfigureAwait(false);
            }
            catch (SecurityException)
            {
                return default;
            }

            if (!current.IsAuthenticated || current.IsApiKey || current.UserId != grant.Viewer || current.User is not { } user ||
                !devices.CanAccessDevice(user, device.DeviceId))
            {
                return default;
            }

            principal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("Jellyfin-UserId", user.Id.ToString("N")),
                new Claim(ClaimTypes.Role, user.HasPermission(PermissionKind.IsAdministrator) ? "Administrator" : "User")
            ], "PseudoTVArtwork"));
        }

        if (!Guid.TryParse(principal.FindFirst("Jellyfin-UserId")?.Value, out var viewer) ||
            viewer == Guid.Empty || users.GetUserById(viewer) is not { } viewerAccount ||
            viewerAccount.HasPermission(PermissionKind.IsDisabled) ||
            !viewerAccount.HasPermission(PermissionKind.EnableMediaPlayback) ||
            !(await authorization.AuthorizeAsync(principal, http, Policies.LiveTvAccess).ConfigureAwait(false)).Succeeded)
        {
            return default;
        }

        return (viewer, grantKey);
    }

    internal static string Tag(string? grant, Guid itemId, string stamp) =>
        Hash($"{grant}:{itemId:N}:{stamp}");

    private Grant? FindGrant(string key)
    {
        lock (_gate)
        {
            return _grants.TryGetValue(key, out var grant) && grant.Expires > clock.GetUtcNow() ? grant : null;
        }
    }

    private static bool HasNativeCredentials(HttpRequest request)
        => request.Headers.ContainsKey("Authorization") || request.Headers.ContainsKey("X-Emby-Authorization") ||
           request.Headers.ContainsKey("X-Emby-Token") || request.Headers.ContainsKey("X-MediaBrowser-Token") ||
           request.Query.ContainsKey("ApiKey") || request.Query.ContainsKey("api_key");

    private static string Hash(string input) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));

    private sealed record Grant(Guid Viewer, string DeviceId, string TokenHash, DateTimeOffset Expires);
}
