using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using GameSaveManager.Core.Models;
using GameSaveManager.Core.Services;

namespace GameSaveManager.Tests;

public sealed class GoogleDriveAndAutoBackupTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "gsm_drive_test_" + Guid.NewGuid().ToString("N"));
    private readonly string _credentialsPath;
    private readonly string _tokenCachePath;

    public GoogleDriveAndAutoBackupTests()
    {
        Directory.CreateDirectory(_tempRoot);
        _credentialsPath = Path.Combine(_tempRoot, "credentials.json");
        _tokenCachePath = Path.Combine(_tempRoot, "drive_token.json");

        File.WriteAllText(_credentialsPath, """
        {
          "installed": {
            "client_id": "123456-test.apps.googleusercontent.com",
            "project_id": "gsm-test",
            "auth_uri": "https://accounts.google.com/o/oauth2/auth",
            "token_uri": "https://oauth2.googleapis.com/token",
            "client_secret": "GOCSPX-testsecret"
          }
        }
        """);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Theory]
    [InlineData("https://drive.google.com/drive/folders/1AbC_dEf-123456789?usp=drive_link", "1AbC_dEf-123456789")]
    [InlineData("https://drive.google.com/drive/u/2/folders/1AbC_dEf-123456789/", "1AbC_dEf-123456789")]
    [InlineData("https://drive.google.com/open?id=1AbC_dEf-123456789", "1AbC_dEf-123456789")]
    [InlineData("https://drive.google.com/drive/my-drive", null)]
    [InlineData("", null)]
    public void TryExtractFolderId_ParsesSupportedDriveUrlForms(string url, string? expectedId)
    {
        Assert.Equal(expectedId, GoogleDriveUrlParser.TryExtractFolderId(url));
    }

    [Theory]
    [InlineData("https://drive.google.com/drive/folders/1Abc", true)]
    [InlineData("http://localhost:8080/test", true)]
    [InlineData("cmd.exe /c calc", false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    public void IsSafeBrowserHttpUrl_BlocksNonHttpSchemes(string candidate, bool expected)
    {
        Assert.Equal(expected, GoogleDriveUrlParser.IsSafeBrowserHttpUrl(candidate));
    }

    [Fact]
    public void GoogleOAuthCredentials_LoadFromFile_ParsesInstalledCredentials()
    {
        Assert.True(GoogleOAuthCredentials.HasCredentialsFile(_tempRoot, out var detectedPath));
        Assert.Equal(_credentialsPath, detectedPath);

        var creds = GoogleOAuthCredentials.LoadFromFile(_credentialsPath);
        Assert.Equal("123456-test.apps.googleusercontent.com", creds.ClientId);
        Assert.Equal("GOCSPX-testsecret", creds.ClientSecret);
        Assert.Equal("https://oauth2.googleapis.com/token", creds.TokenUri);
    }

    [Fact]
    public async Task GoogleDriveClient_LoopbackOAuthPkce_ExchangesCodeAndCachesToken()
    {
        string? capturedTokenRequestBody = null;
        var handler = new FakeHttpHandler(async req =>
        {
            if (req.RequestUri!.AbsoluteUri == "https://oauth2.googleapis.com/token")
            {
                capturedTokenRequestBody = await req.Content!.ReadAsStringAsync();
                return JsonResponse(HttpStatusCode.OK, """
                {
                  "access_token": "fresh_access_token",
                  "refresh_token": "fresh_refresh_token",
                  "expires_in": 3600
                }
                """);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var apiHttpClient = new HttpClient(handler);
        using var browserSimClient = new HttpClient();

        var client = new GoogleDriveClient(
            apiHttpClient,
            _credentialsPath,
            _tokenCachePath,
            async authUrl =>
            {
                var uri = new Uri(authUrl);
                var query = HttpUtility.ParseQueryString(uri.Query);
                var redirectUri = query["redirect_uri"]!;
                var state = query["state"]!;
                Assert.Equal("S256", query["code_challenge_method"]);
                Assert.NotEmpty(query["code_challenge"]!);

                var callbackResponse = await browserSimClient.GetAsync($"{redirectUri}?code=auth_code_xyz&state={Uri.EscapeDataString(state)}");
                Assert.Equal(HttpStatusCode.OK, callbackResponse.StatusCode);
            });

        await client.EnsureAuthenticatedAsync();

        Assert.True(File.Exists(_tokenCachePath));
        Assert.NotNull(capturedTokenRequestBody);
        Assert.Contains("code=auth_code_xyz", capturedTokenRequestBody);
        Assert.Contains("code_verifier=", capturedTokenRequestBody);
    }

    [Fact]
    public async Task GoogleDriveClient_LoopbackOAuthPkce_IgnoresFaviconPreRequestBeforeCallback()
    {
        var handler = new FakeHttpHandler(_ => Task.FromResult(JsonResponse(HttpStatusCode.OK, """
        {
          "access_token": "tok_after_favicon",
          "refresh_token": "ref_after_favicon",
          "expires_in": 3600
        }
        """)));

        using var apiHttpClient = new HttpClient(handler);
        using var browserSimClient = new HttpClient();

        var client = new GoogleDriveClient(
            apiHttpClient,
            _credentialsPath,
            _tokenCachePath,
            async authUrl =>
            {
                var uri = new Uri(authUrl);
                var query = HttpUtility.ParseQueryString(uri.Query);
                var redirectUri = query["redirect_uri"]!;
                var state = query["state"]!;

                // Simulate browser requesting /favicon.ico before or alongside OAuth redirect
                var favResp = await browserSimClient.GetAsync($"{redirectUri.TrimEnd('/')}/favicon.ico");
                Assert.Equal(HttpStatusCode.NotFound, favResp.StatusCode);

                var callbackResponse = await browserSimClient.GetAsync($"{redirectUri}?code=code_after_fav&state={Uri.EscapeDataString(state)}");
                Assert.Equal(HttpStatusCode.OK, callbackResponse.StatusCode);
            });

        await client.EnsureAuthenticatedAsync();
        Assert.Contains("tok_after_favicon", File.ReadAllText(_tokenCachePath));
    }

    [Fact]
    public async Task GoogleDriveClient_RefreshesExpiredToken_MultipartUploads_AndRollingUpsertsWithQuoteEscapingAnd404Fallback()
    {
        // Seed expired cached token with refresh_token
        File.WriteAllText(_tokenCachePath, JsonSerializer.Serialize(new GoogleOAuthToken
        {
            AccessToken = "expired_token",
            RefreshToken = "valid_refresh_token",
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-10)
        }));

        var sampleZip = Path.Combine(_tempRoot, "sample.zip");
        File.WriteAllBytes(sampleZip, [0x50, 0x4B, 0x03, 0x04, 0x01, 0x02]);

        var requests = new List<(HttpMethod Method, string Url, string? Auth, string? BodySnippet)>();
        var patchShouldReturn404Once = false;

        var handler = new FakeHttpHandler(async req =>
        {
            var bodySnippet = req.Content is not null && req.Content.Headers.ContentType?.MediaType != "application/zip"
                ? await req.Content.ReadAsStringAsync()
                : null;
            requests.Add((req.Method, req.RequestUri!.AbsoluteUri, req.Headers.Authorization?.Parameter, bodySnippet));

            if (req.RequestUri.AbsoluteUri == "https://oauth2.googleapis.com/token")
            {
                return JsonResponse(HttpStatusCode.OK, """
                {
                  "access_token": "refreshed_access_token",
                  "expires_in": 3600
                }
                """);
            }

            if (req.Method == HttpMethod.Get && req.RequestUri.AbsolutePath == "/drive/v3/files")
            {
                return JsonResponse(HttpStatusCode.OK, """
                {
                  "files": [
                    { "id": "existing_rolling_id_1", "name": "AutoBackup_Baldur's_Gate_3.zip" }
                  ]
                }
                """);
            }

            if (req.Method == HttpMethod.Patch && req.RequestUri.AbsolutePath.StartsWith("/upload/drive/v3/files/"))
            {
                if (patchShouldReturn404Once)
                {
                    patchShouldReturn404Once = false;
                    return JsonResponse(HttpStatusCode.NotFound, """{ "error": { "code": 404 } }""");
                }

                return JsonResponse(HttpStatusCode.OK, """
                {
                  "id": "existing_rolling_id_1",
                  "name": "AutoBackup_Baldur's_Gate_3.zip",
                  "webViewLink": "https://drive.google.com/file/d/existing_rolling_id_1/view"
                }
                """);
            }

            if (req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath == "/upload/drive/v3/files")
            {
                return JsonResponse(HttpStatusCode.OK, """
                {
                  "id": "created_new_id_2",
                  "name": "AutoBackup_Baldur's_Gate_3.zip",
                  "webViewLink": "https://drive.google.com/file/d/created_new_id_2/view"
                }
                """);
            }

            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        });

        using var httpClient = new HttpClient(handler);
        var client = new GoogleDriveClient(httpClient, _credentialsPath, _tokenCachePath, _ => Task.CompletedTask);

        // 1. Standard multipart new upload
        var newUpload = await client.UploadNewFileAsync(sampleZip, "folder_abc");
        Assert.Equal("created_new_id_2", newUpload.FileId);
        Assert.False(newUpload.UpdatedExistingFile);
        Assert.Contains(requests, r => r.Url == "https://oauth2.googleapis.com/token");
        Assert.Contains(requests, r => r.Method == HttpMethod.Post && r.Auth == "refreshed_access_token" && r.BodySnippet!.Contains("folder_abc"));

        // 2. Rolling upsert finds existing file (with apostrophe properly escaped in q= query!) and PATCHes in-place
        var upsert1 = await client.UpsertRollingFileAsync(sampleZip, "AutoBackup_Baldur's_Gate_3.zip", "folder_abc");
        Assert.Equal("existing_rolling_id_1", upsert1.FileId);
        Assert.True(upsert1.UpdatedExistingFile);

        var listQueryReq = requests.Single(r => r.Method == HttpMethod.Get && r.Url.Contains("/drive/v3/files"));
        var decodedQuery = Uri.UnescapeDataString(listQueryReq.Url);
        Assert.Contains(@"name = 'AutoBackup_Baldur\'s_Gate_3.zip'", decodedQuery);
        Assert.Contains("'folder_abc' in parents", decodedQuery);

        // 3. Cached fileId gets deleted in Drive (404 on PATCH) -> automatically recreates via POST multipart!
        patchShouldReturn404Once = true;
        var upsertAfterDelete = await client.UpsertRollingFileAsync(sampleZip, "AutoBackup_Baldur's_Gate_3.zip", "folder_abc");
        Assert.Equal("created_new_id_2", upsertAfterDelete.FileId);
        Assert.False(upsertAfterDelete.UpdatedExistingFile);
    }

    [Fact]
    public async Task AutoBackupCoordinator_SkipsUnchangedAndBusyTicks_UploadsWhenModified()
    {
        var saveDir = Path.Combine(_tempRoot, "SpiderManSaves");
        var backupsDir = Path.Combine(_tempRoot, "Backups");
        var fallbackDir = Path.Combine(_tempRoot, "DesktopBackups");
        Directory.CreateDirectory(saveDir);
        var saveFile = Path.Combine(saveDir, "slot0.sav");
        File.WriteAllText(saveFile, "act-1");

        var profile = new GameProfile
        {
            Id = "prof-1",
            DisplayName = "Spider-Man Remastered",
            SourceSaveFolderPath = saveDir,
            GoogleDriveFolderUrl = "https://drive.google.com/drive/folders/1DriveFolder"
        };

        var fakeUploader = new FakeDriveUploader();
        var coordinator = new AutoBackupCoordinator();

        // Tick 1: Modified/new -> zips and uploads
        var tick1 = await coordinator.RunTickAsync(profile, backupsDir, fallbackDir, fakeUploader);
        Assert.Equal(AutoBackupTickOutcome.UploadedRollingBackup, tick1.Outcome);
        Assert.Equal(1, fakeUploader.UpsertCalls);
        Assert.False(tick1.UpdatedExistingRemoteFile);

        // Tick 2: Unchanged -> skips without uploading
        var tick2 = await coordinator.RunTickAsync(profile, backupsDir, fallbackDir, fakeUploader);
        Assert.Equal(AutoBackupTickOutcome.SkippedNoChanges, tick2.Outcome);
        Assert.Equal(1, fakeUploader.UpsertCalls);

        // Tick 3: Modify save -> zips and updates existing rolling remote file
        File.WriteAllText(saveFile, "act-2-new-suit-unlocked");
        File.SetLastWriteTimeUtc(saveFile, DateTime.UtcNow.AddSeconds(10));
        var tick3 = await coordinator.RunTickAsync(profile, backupsDir, fallbackDir, fakeUploader);
        Assert.Equal(AutoBackupTickOutcome.UploadedRollingBackup, tick3.Outcome);
        Assert.Equal(2, fakeUploader.UpsertCalls);
        Assert.True(tick3.UpdatedExistingRemoteFile);

        // Tick 4: Busy lock held by manual backup/restore -> skips immediately without blocking
        await coordinator.OperationLock.WaitAsync();
        try
        {
            var tickBusy = await coordinator.RunTickAsync(profile, backupsDir, fallbackDir, fakeUploader);
            Assert.Equal(AutoBackupTickOutcome.SkippedBusy, tickBusy.Outcome);
        }
        finally
        {
            coordinator.OperationLock.Release();
        }
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) => new(status)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class FakeHttpHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(request);
    }

    private sealed class FakeDriveUploader : IGoogleDriveUploader
    {
        public int UpsertCalls { get; private set; }

        public Task EnsureAuthenticatedAsync(CancellationToken ct = default) => Task.CompletedTask;

        public Task<GoogleDriveUploadResult> UploadNewFileAsync(string zipPath, string? folderId, IProgress<long>? progress = null, CancellationToken ct = default)
            => Task.FromResult(new GoogleDriveUploadResult("new_1", Path.GetFileName(zipPath), null, false));

        public Task<GoogleDriveUploadResult> UpsertRollingFileAsync(string zipPath, string remoteFileName, string? folderId, CancellationToken ct = default)
        {
            UpsertCalls++;
            return Task.FromResult(new GoogleDriveUploadResult("rolling_1", remoteFileName, null, UpsertCalls > 1));
        }
    }
}
