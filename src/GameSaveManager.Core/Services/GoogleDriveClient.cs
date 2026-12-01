using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameSaveManager.Core.Services;

public sealed record GoogleOAuthCredentials(
    string ClientId,
    string? ClientSecret,
    string AuthUri,
    string TokenUri)
{
    public const string DefaultCredentialsFileName = "credentials.json";

    public static bool HasCredentialsFile(string baseDir, out string credentialsPath)
    {
        credentialsPath = Path.Combine(baseDir, DefaultCredentialsFileName);
        return File.Exists(credentialsPath);
    }

    public static GoogleOAuthCredentials LoadFromFile(string credentialsJsonPath)
    {
        if (string.IsNullOrWhiteSpace(credentialsJsonPath) || !File.Exists(credentialsJsonPath))
        {
            throw new FileNotFoundException("Google OAuth credentials.json file was not found.", credentialsJsonPath);
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(credentialsJsonPath, Encoding.UTF8));
        JsonElement section;
        if (doc.RootElement.TryGetProperty("installed", out var installed))
        {
            section = installed;
        }
        else if (doc.RootElement.TryGetProperty("web", out var web))
        {
            section = web;
        }
        else
        {
            section = doc.RootElement;
        }

        var clientId = section.TryGetProperty("client_id", out var cidProp) ? cidProp.GetString() : null;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new InvalidDataException("credentials.json is missing 'client_id'. Download a Desktop App OAuth client JSON from Google Cloud Console.");
        }

        var clientSecret = section.TryGetProperty("client_secret", out var secProp) ? secProp.GetString() : null;
        var authUri = section.TryGetProperty("auth_uri", out var authProp) && !string.IsNullOrWhiteSpace(authProp.GetString())
            ? authProp.GetString()!
            : "https://accounts.google.com/o/oauth2/v2/auth";
        var tokenUri = section.TryGetProperty("token_uri", out var tokProp) && !string.IsNullOrWhiteSpace(tokProp.GetString())
            ? tokProp.GetString()!
            : "https://oauth2.googleapis.com/token";

        return new GoogleOAuthCredentials(clientId, clientSecret, authUri, tokenUri);
    }
}

public sealed class GoogleOAuthToken
{
    public string AccessToken { get; set; } = string.Empty;
    public string? RefreshToken { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }

    [JsonIgnore]
    public bool IsExpiredOrNearExpiry => DateTimeOffset.UtcNow >= ExpiresAtUtc.AddSeconds(-60);
}

public sealed record GoogleDriveUploadResult(
    string FileId,
    string FileName,
    string? WebViewLink,
    bool UpdatedExistingFile);

public interface IGoogleDriveUploader
{
    Task EnsureAuthenticatedAsync(CancellationToken ct = default);

    Task<GoogleDriveUploadResult> UploadNewFileAsync(
        string zipPath,
        string? folderId,
        IProgress<long>? progress = null,
        CancellationToken ct = default);

    Task<GoogleDriveUploadResult> UpsertRollingFileAsync(
        string zipPath,
        string remoteFileName,
        string? folderId,
        CancellationToken ct = default);
}

public sealed class GoogleDriveClient : IGoogleDriveUploader
{
    private const string DriveFileScope = "https://www.googleapis.com/auth/drive.file";

    private readonly HttpClient _httpClient;
    private readonly string _credentialsPath;
    private readonly string _tokenCachePath;
    private readonly Func<string, Task> _openBrowserCallback;
    private readonly ConcurrentDictionary<(string FolderKey, string FileName), string> _rollingFileIdCache = new();
    private readonly SemaphoreSlim _authLock = new(1, 1);

    private GoogleOAuthToken? _cachedToken;

    public GoogleDriveClient(
        HttpClient httpClient,
        string credentialsPath,
        string tokenCachePath,
        Func<string, Task> openBrowserCallback)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _credentialsPath = credentialsPath ?? throw new ArgumentNullException(nameof(credentialsPath));
        _tokenCachePath = tokenCachePath ?? throw new ArgumentNullException(nameof(tokenCachePath));
        _openBrowserCallback = openBrowserCallback ?? throw new ArgumentNullException(nameof(openBrowserCallback));
    }

    public async Task EnsureAuthenticatedAsync(CancellationToken ct = default)
    {
        _ = await GetValidAccessTokenAsync(ct).ConfigureAwait(false);
    }

    public async Task<GoogleDriveUploadResult> UploadNewFileAsync(
        string zipPath,
        string? folderId,
        IProgress<long>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
        {
            throw new FileNotFoundException("Backup .zip file not found for Google Drive upload.", zipPath);
        }

        var accessToken = await GetValidAccessTokenAsync(ct).ConfigureAwait(false);
        var remoteName = Path.GetFileName(zipPath);
        return await UploadMultipartCoreAsync(zipPath, remoteName, folderId, accessToken, progress, ct).ConfigureAwait(false);
    }

    public async Task<GoogleDriveUploadResult> UpsertRollingFileAsync(
        string zipPath,
        string remoteFileName,
        string? folderId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
        {
            throw new FileNotFoundException("Rolling backup .zip file not found for Google Drive upload.", zipPath);
        }

        var accessToken = await GetValidAccessTokenAsync(ct).ConfigureAwait(false);
        var cacheKey = (FolderKey: folderId ?? "root", FileName: remoteFileName);

        if (!_rollingFileIdCache.TryGetValue(cacheKey, out var existingId))
        {
            existingId = await FindExistingFileIdAsync(remoteFileName, folderId, accessToken, ct).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(existingId))
            {
                _rollingFileIdCache[cacheKey] = existingId;
            }
        }

        if (!string.IsNullOrEmpty(existingId))
        {
            var patchResult = await TryPatchExistingFileMediaAsync(existingId, zipPath, remoteFileName, accessToken, ct).ConfigureAwait(false);
            if (patchResult is not null)
            {
                return patchResult;
            }

            // Cached file was deleted in Drive (404) — evict cache and create fresh
            _rollingFileIdCache.TryRemove(cacheKey, out _);
        }

        var created = await UploadMultipartCoreAsync(zipPath, remoteFileName, folderId, accessToken, progress: null, ct).ConfigureAwait(false);
        _rollingFileIdCache[cacheKey] = created.FileId;
        return created;
    }

    private async Task<string?> FindExistingFileIdAsync(
        string remoteFileName,
        string? folderId,
        string accessToken,
        CancellationToken ct)
    {
        var escapedName = EscapeDriveQueryLiteral(remoteFileName);
        var query = $"name = '{escapedName}' and trashed = false";
        if (!string.IsNullOrWhiteSpace(folderId))
        {
            query += $" and '{EscapeDriveQueryLiteral(folderId)}' in parents";
        }

        var requestUrl = $"https://www.googleapis.com/drive/v3/files?q={Uri.EscapeDataString(query)}&spaces=drive&pageSize=1&fields=files(id,name)";
        using var req = new HttpRequestMessage(HttpMethod.Get, requestUrl);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Google Drive file lookup failed ({(int)resp.StatusCode}): {body}");
        }

        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("files", out var filesArr) &&
            filesArr.ValueKind == JsonValueKind.Array &&
            filesArr.GetArrayLength() > 0)
        {
            return filesArr[0].TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
        }

        return null;
    }

    private async Task<GoogleDriveUploadResult?> TryPatchExistingFileMediaAsync(
        string existingFileId,
        string zipPath,
        string fallbackFileName,
        string accessToken,
        CancellationToken ct)
    {
        var url = $"https://www.googleapis.com/upload/drive/v3/files/{Uri.EscapeDataString(existingFileId)}?uploadType=media&fields=id,name,webViewLink";
        using var fileStream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var content = new StreamContent(fileStream);
        content.Headers.ContentType = new MediaTypeHeaderValue(InferContentType(zipPath));

        using var req = new HttpRequestMessage(HttpMethod.Patch, url) { Content = content };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Google Drive rolling update failed ({(int)resp.StatusCode}): {body}");
        }

        return ParseUploadResponse(body, fallbackFileName, updatedExistingFile: true);
    }

    private async Task<GoogleDriveUploadResult> UploadMultipartCoreAsync(
        string zipPath,
        string remoteFileName,
        string? folderId,
        string accessToken,
        IProgress<long>? progress,
        CancellationToken ct)
    {
        var metadataObj = string.IsNullOrWhiteSpace(folderId)
            ? new Dictionary<string, object?> { ["name"] = remoteFileName }
            : new Dictionary<string, object?> { ["name"] = remoteFileName, ["parents"] = new[] { folderId } };

        var metadataJson = JsonSerializer.Serialize(metadataObj);
        var boundary = "gsm_boundary_" + Guid.NewGuid().ToString("N");

        using var multipart = new MultipartContent("related", boundary);

        var jsonPart = new StringContent(metadataJson, Encoding.UTF8, "application/json");
        multipart.Add(jsonPart);

        await using var fileStream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        HttpContent zipContent = progress is null
            ? new StreamContent(fileStream)
            : new ProgressStreamContent(fileStream, progress);
        zipContent.Headers.ContentType = new MediaTypeHeaderValue(InferContentType(zipPath));
        multipart.Add(zipContent);

        const string uploadUrl = "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart&fields=id,name,webViewLink";
        using var req = new HttpRequestMessage(HttpMethod.Post, uploadUrl) { Content = multipart };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Google Drive upload failed ({(int)resp.StatusCode}): {body}");
        }

        return ParseUploadResponse(body, remoteFileName, updatedExistingFile: false);
    }

    private static GoogleDriveUploadResult ParseUploadResponse(string jsonBody, string fallbackName, bool updatedExistingFile)
    {
        using var doc = JsonDocument.Parse(jsonBody);
        var root = doc.RootElement;
        var id = root.TryGetProperty("id", out var idProp) && !string.IsNullOrWhiteSpace(idProp.GetString())
            ? idProp.GetString()!
            : throw new InvalidDataException("Google Drive API response did not include a file ID.");
        var name = root.TryGetProperty("name", out var nameProp) && !string.IsNullOrWhiteSpace(nameProp.GetString())
            ? nameProp.GetString()!
            : fallbackName;
        var link = root.TryGetProperty("webViewLink", out var linkProp) ? linkProp.GetString() : null;

        return new GoogleDriveUploadResult(id, name, link, updatedExistingFile);
    }

    private async Task<string> GetValidAccessTokenAsync(CancellationToken ct)
    {
        await _authLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var creds = GoogleOAuthCredentials.LoadFromFile(_credentialsPath);

            if (_cachedToken is null && File.Exists(_tokenCachePath))
            {
                try
                {
                    var tokenJson = await File.ReadAllTextAsync(_tokenCachePath, Encoding.UTF8, ct).ConfigureAwait(false);
                    _cachedToken = JsonSerializer.Deserialize<GoogleOAuthToken>(tokenJson, ProfileStoreService.IndentedJsonOptions);
                }
                catch
                {
                    _cachedToken = null;
                }
            }

            if (_cachedToken is not null && !_cachedToken.IsExpiredOrNearExpiry && !string.IsNullOrWhiteSpace(_cachedToken.AccessToken))
            {
                return _cachedToken.AccessToken;
            }

            if (_cachedToken is not null && !string.IsNullOrWhiteSpace(_cachedToken.RefreshToken))
            {
                var refreshed = await TryRefreshAccessTokenAsync(creds, _cachedToken.RefreshToken!, ct).ConfigureAwait(false);
                if (refreshed is not null)
                {
                    _cachedToken = refreshed;
                    await PersistTokenCacheAsync(refreshed, ct).ConfigureAwait(false);
                    return refreshed.AccessToken;
                }
            }

            var interactiveToken = await RunLoopbackPkceLoginAsync(creds, ct).ConfigureAwait(false);
            _cachedToken = interactiveToken;
            await PersistTokenCacheAsync(interactiveToken, ct).ConfigureAwait(false);
            return interactiveToken.AccessToken;
        }
        finally
        {
            _authLock.Release();
        }
    }

    private async Task<GoogleOAuthToken?> TryRefreshAccessTokenAsync(
        GoogleOAuthCredentials creds,
        string refreshToken,
        CancellationToken ct)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = creds.ClientId,
            ["refresh_token"] = refreshToken,
            ["grant_type"] = "refresh_token"
        };

        if (!string.IsNullOrWhiteSpace(creds.ClientSecret))
        {
            form["client_secret"] = creds.ClientSecret!;
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, creds.TokenUri)
        {
            Content = new FormUrlEncodedContent(form)
        };

        using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseTokenResponse(body, existingRefreshToken: refreshToken);
    }

    private async Task<GoogleOAuthToken> RunLoopbackPkceLoginAsync(GoogleOAuthCredentials creds, CancellationToken ct)
    {
        var codeVerifier = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var challengeBytes = SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier));
        var codeChallenge = Base64UrlEncode(challengeBytes);
        var state = Base64UrlEncode(RandomNumberGenerator.GetBytes(16));

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var redirectUri = $"http://127.0.0.1:{port}/";

        var authUrl =
            $"{creds.AuthUri}?response_type=code" +
            $"&client_id={Uri.EscapeDataString(creds.ClientId)}" +
            $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
            $"&scope={Uri.EscapeDataString(DriveFileScope)}" +
            $"&state={Uri.EscapeDataString(state)}" +
            $"&code_challenge={Uri.EscapeDataString(codeChallenge)}" +
            $"&code_challenge_method=S256" +
            $"&access_type=offline&prompt=consent";

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromMinutes(3));

        var acceptTask = AcceptLoopbackCallbackAsync(listener, state, timeoutCts.Token);
        await _openBrowserCallback(authUrl).ConfigureAwait(false);
        var authCode = await acceptTask.ConfigureAwait(false);

        var tokenForm = new Dictionary<string, string>
        {
            ["code"] = authCode,
            ["client_id"] = creds.ClientId,
            ["redirect_uri"] = redirectUri,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = codeVerifier
        };

        if (!string.IsNullOrWhiteSpace(creds.ClientSecret))
        {
            tokenForm["client_secret"] = creds.ClientSecret!;
        }

        using var tokenReq = new HttpRequestMessage(HttpMethod.Post, creds.TokenUri)
        {
            Content = new FormUrlEncodedContent(tokenForm)
        };

        using var tokenResp = await _httpClient.SendAsync(tokenReq, ct).ConfigureAwait(false);
        var tokenBody = await tokenResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!tokenResp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Google OAuth code exchange failed ({(int)tokenResp.StatusCode}): {tokenBody}");
        }

        return ParseTokenResponse(tokenBody, existingRefreshToken: null);
    }

    private static async Task<string> AcceptLoopbackCallbackAsync(TcpListener listener, string expectedState, CancellationToken ct)
    {
        using var reg = ct.Register(listener.Stop);

        while (true)
        {
            using var tcpClient = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            await using var netStream = tcpClient.GetStream();
            using var reader = new StreamReader(netStream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);

            var requestLine = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(requestLine))
            {
                continue; // Speculative browser TCP preconnect closed without request
            }

            // Drain remaining HTTP headers
            while (true)
            {
                var headerLine = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(headerLine))
                {
                    break;
                }
            }

            var parts = requestLine.Split(' ');
            if (parts.Length < 2)
            {
                continue;
            }

            var callbackUri = new Uri("http://127.0.0.1" + parts[1]);
            if (callbackUri.AbsolutePath.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase))
            {
                var notFoundBytes = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                await netStream.WriteAsync(notFoundBytes, ct).ConfigureAwait(false);
                await netStream.FlushAsync(ct).ConfigureAwait(false);
                continue;
            }

            var queryParams = ParseQueryParameters(callbackUri.Query);
            if (!queryParams.ContainsKey("code") && !queryParams.ContainsKey("error"))
            {
                var ignoredBytes = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                await netStream.WriteAsync(ignoredBytes, ct).ConfigureAwait(false);
                await netStream.FlushAsync(ct).ConfigureAwait(false);
                continue;
            }

            queryParams.TryGetValue("error", out var oauthError);
            queryParams.TryGetValue("code", out var code);
            queryParams.TryGetValue("state", out var returnedState);

            var ok = string.IsNullOrEmpty(oauthError) &&
                     !string.IsNullOrEmpty(code) &&
                     string.Equals(returnedState, expectedState, StringComparison.Ordinal);

            var html = ok
                ? "<html><body style='font-family:sans-serif;padding:2rem;'><h2>GameSaveManager Connected</h2><p>Google Drive authentication succeeded. You may close this tab and return to GameSaveManager.</p></body></html>"
                : "<html><body style='font-family:sans-serif;padding:2rem;'><h2>Authentication Failed</h2><p>Please return to GameSaveManager and try again.</p></body></html>";

            var htmlBytes = Encoding.UTF8.GetBytes(html);
            var responseHeader =
                $"HTTP/1.1 {(ok ? "200 OK" : "400 Bad Request")}\r\n" +
                "Content-Type: text/html; charset=utf-8\r\n" +
                $"Content-Length: {htmlBytes.Length}\r\n" +
                "Connection: close\r\n\r\n";

            var headerBytes = Encoding.ASCII.GetBytes(responseHeader);
            await netStream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
            await netStream.WriteAsync(htmlBytes, ct).ConfigureAwait(false);
            await netStream.FlushAsync(ct).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(oauthError))
            {
                throw new InvalidOperationException($"Google OAuth authorization declined or failed: {oauthError}");
            }

            if (!string.Equals(returnedState, expectedState, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Google OAuth state mismatch.");
            }

            return code ?? throw new InvalidOperationException("Google OAuth callback did not contain an authorization code.");
        }
    }

    private static Dictionary<string, string> ParseQueryParameters(string query)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var trimmed = query.TrimStart('?');
        if (string.IsNullOrEmpty(trimmed))
        {
            return dict;
        }

        foreach (var pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(kv[0].Replace('+', ' '));
            var val = kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : string.Empty;
            dict[key] = val;
        }

        return dict;
    }

    private static GoogleOAuthToken ParseTokenResponse(string json, string? existingRefreshToken)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var accessToken = root.TryGetProperty("access_token", out var atProp) ? atProp.GetString() : null;
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            throw new InvalidDataException("Google OAuth token response did not contain an access_token.");
        }

        var refreshToken = root.TryGetProperty("refresh_token", out var rtProp) && !string.IsNullOrWhiteSpace(rtProp.GetString())
            ? rtProp.GetString()
            : existingRefreshToken;

        var expiresInSec = root.TryGetProperty("expires_in", out var expProp) && expProp.TryGetInt32(out var secs)
            ? secs
            : 3600;

        return new GoogleOAuthToken
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(expiresInSec)
        };
    }

    private async Task PersistTokenCacheAsync(GoogleOAuthToken token, CancellationToken ct)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(_tokenCachePath));
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(token, ProfileStoreService.IndentedJsonOptions);
            await File.WriteAllTextAsync(_tokenCachePath, json, new UTF8Encoding(false), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep token in memory for the current session even if directory is read-only
        }
    }

    internal static string EscapeDriveQueryLiteral(string raw)
        => raw.Replace("\\", "\\\\").Replace("'", "\\'");

    internal static string InferContentType(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        if (string.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase))
        {
            return "application/json";
        }

        if (string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase))
        {
            return "image/png";
        }

        if (string.Equals(ext, ".jpg", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ext, ".jpeg", StringComparison.OrdinalIgnoreCase))
        {
            return "image/jpeg";
        }

        return "application/zip";
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class ProgressStreamContent(Stream stream, IProgress<long> progress) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream target, TransportContext? context)
        {
            var buffer = new byte[65536];
            long totalSent = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                totalSent += read;
                progress.Report(totalSent);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            if (stream.CanSeek)
            {
                length = stream.Length;
                return true;
            }

            length = 0;
            return false;
        }
    }
}
