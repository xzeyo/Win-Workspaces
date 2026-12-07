using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using Microsoft.Win32;

namespace Workspaces.Core;

public enum InstallKind
{
    Portable,
    Installed
}

public sealed record UpdateInfo(
    string CurrentVersion,
    string LatestVersion,
    string TagName,
    string ReleaseName,
    string ReleaseNotes,
    string HtmlUrl,
    DateTimeOffset? PublishedAt,
    string? AssetName,
    string? DownloadUrl,
    long AssetSizeBytes,
    bool IsUpdateAvailable,
    bool IsPrerelease,
    InstallKind InstallKind,
    bool IsSetupAsset);

public sealed record UpdateCheckResult(
    bool Success,
    UpdateInfo? Info,
    string? ErrorMessage);

public sealed record UpdateDownloadProgress(
    long BytesDownloaded,
    long TotalBytes,
    double Percentage);

public static class UpdateManager
{
    private const string UninstallRegSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{A7B4F2C8-5D3E-4A91-8F2E-9C1B3D4E5F6A}_is1";
    private static readonly HttpClient Http = CreateHttpClient();

    public static string CurrentVersionString { get; } = ReadCurrentVersion();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"Workspaces-Updater/{ReadCurrentVersion()}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return client;
    }

    private static string ReadCurrentVersion()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            var infoAttr = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            if (!string.IsNullOrWhiteSpace(infoAttr?.InformationalVersion))
            {
                string raw = infoAttr.InformationalVersion.Split('+')[0].Trim();
                if (!string.IsNullOrWhiteSpace(raw))
                    return raw;
            }

            var v = asm.GetName().Version;
            if (v is not null)
                return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }
        catch { }

        return "1.3.0";
    }

    public static InstallKind DetectInstallKind()
    {
        try
        {
            string exeDir = GetExecutableDirectory();
            if (!string.IsNullOrEmpty(exeDir))
            {
                if (File.Exists(Path.Combine(exeDir, "unins000.exe"))
                    || File.Exists(Path.Combine(exeDir, ".installed")))
                {
                    return InstallKind.Installed;
                }

                if (MatchesUninstallLocation(Registry.CurrentUser, exeDir)
                    || MatchesUninstallLocation(Registry.LocalMachine, exeDir))
                {
                    return InstallKind.Installed;
                }
            }
        }
        catch { }

        return InstallKind.Portable;
    }

    private static bool MatchesUninstallLocation(RegistryKey root, string exeDir)
    {
        try
        {
            using var key = root.OpenSubKey(UninstallRegSubKey, writable: false);
            if (key?.GetValue("InstallLocation") is string loc && !string.IsNullOrWhiteSpace(loc))
            {
                string normLoc = Path.GetFullPath(loc).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string normExe = Path.GetFullPath(exeDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return normLoc.Equals(normExe, StringComparison.OrdinalIgnoreCase);
            }
        }
        catch { }

        return false;
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string repository,
        bool includePrereleases,
        CancellationToken ct = default)
    {
        string? repoSlug = NormalizeRepository(repository);
        if (repoSlug is null)
            return new UpdateCheckResult(false, null, "Invalid GitHub repository format. Use owner/repo (e.g. ZeyoYT/Win-Workspaces).");

        var installKind = DetectInstallKind();
        string endpoint = includePrereleases
            ? $"https://api.github.com/repos/{repoSlug}/releases?per_page=10"
            : $"https://api.github.com/repos/{repoSlug}/releases/latest";

        try
        {
            using var response = await Http.GetAsync(endpoint, ct);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(false, null, $"No published releases found for {repoSlug} yet.");
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return new UpdateCheckResult(false, null, "GitHub API rate limit reached. Please try again later.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(false, null, $"GitHub returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

            JsonElement releaseEl;
            if (includePrereleases)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                    return new UpdateCheckResult(false, null, $"No releases found for {repoSlug}.");

                JsonElement? picked = null;
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    bool draft = item.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True;
                    if (!draft)
                    {
                        picked = item;
                        break;
                    }
                }

                if (picked is null)
                    return new UpdateCheckResult(false, null, $"No published releases found for {repoSlug}.");

                releaseEl = picked.Value;
            }
            else
            {
                releaseEl = doc.RootElement;
            }

            string tagName = GetString(releaseEl, "tag_name");
            string releaseName = GetString(releaseEl, "name");
            if (string.IsNullOrWhiteSpace(releaseName))
                releaseName = tagName;

            string body = GetString(releaseEl, "body");
            string htmlUrl = GetString(releaseEl, "html_url");
            bool isPre = releaseEl.TryGetProperty("prerelease", out var preEl) && preEl.ValueKind == JsonValueKind.True;

            DateTimeOffset? publishedAt = null;
            if (releaseEl.TryGetProperty("published_at", out var pubEl)
                && pubEl.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(pubEl.GetString(), out var dt))
            {
                publishedAt = dt;
            }

            string latestVersion = tagName.Trim().TrimStart('v', 'V');
            bool isNewer = CompareSemVer(latestVersion, CurrentVersionString) > 0;

            var (assetName, downloadUrl, assetSize, isSetupAsset) = SelectBestAsset(releaseEl, installKind);

            var info = new UpdateInfo(
                CurrentVersion: CurrentVersionString,
                LatestVersion: latestVersion,
                TagName: tagName,
                ReleaseName: releaseName,
                ReleaseNotes: body,
                HtmlUrl: htmlUrl,
                PublishedAt: publishedAt,
                AssetName: assetName,
                DownloadUrl: downloadUrl,
                AssetSizeBytes: assetSize,
                IsUpdateAvailable: isNewer,
                IsPrerelease: isPre,
                InstallKind: installKind,
                IsSetupAsset: isSetupAsset);

            return new UpdateCheckResult(true, info, null);
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult(false, null, "Update check canceled.");
        }
        catch (HttpRequestException ex)
        {
            return new UpdateCheckResult(false, null, $"Network error: {ex.Message}");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, null, $"Update check failed: {ex.Message}");
        }
    }

    public static async Task<(bool Success, string? ErrorMessage)> DownloadAndInstallAsync(
        UpdateInfo info,
        IProgress<UpdateDownloadProgress>? progress,
        Action onPrepareExit,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(info.DownloadUrl) || string.IsNullOrWhiteSpace(info.AssetName))
            return (false, "This release does not contain a matching Windows .exe asset.");

        string? currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(currentExe))
            return (false, "Unable to determine the current executable path.");

        string tempDir = Path.Combine(Path.GetTempPath(), "Workspaces-Update");
        Directory.CreateDirectory(tempDir);

        string safeFileName = Path.GetFileName(info.AssetName);
        string downloadedPath = Path.Combine(tempDir, safeFileName);
        string partialPath = downloadedPath + ".part";

        try
        {
            using var downloadClient = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            downloadClient.DefaultRequestHeaders.UserAgent.ParseAdd($"Workspaces-Updater/{CurrentVersionString}");

            using var response = await downloadClient.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            long totalBytes = response.Content.Headers.ContentLength ?? info.AssetSizeBytes;

            await using (var remoteStream = await response.Content.ReadAsStreamAsync(ct))
            await using (var localStream = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                var buffer = new byte[65536];
                long totalRead = 0;
                int bytesRead;

                while ((bytesRead = await remoteStream.ReadAsync(buffer, ct)) > 0)
                {
                    await localStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                    totalRead += bytesRead;
                    double pct = totalBytes > 0 ? Math.Clamp((totalRead * 100.0) / totalBytes, 0, 100) : 0;
                    progress?.Report(new UpdateDownloadProgress(totalRead, totalBytes, pct));
                }
            }

            // Basic PE binary sanity check (MZ header + > 100 KB) so an HTML error page never replaces the EXE
            var fi = new FileInfo(partialPath);
            if (!fi.Exists || fi.Length < 100 * 1024 || !HasPeHeader(partialPath))
            {
                TryDelete(partialPath);
                return (false, "Downloaded file is not a valid Windows executable.");
            }

            File.Move(partialPath, downloadedPath, overwrite: true);

            string scriptPath = Path.Combine(tempDir, "apply-update.cmd");
            string scriptContent = info.IsSetupAsset
                ? BuildSetupUpdateScript(Environment.ProcessId, downloadedPath, currentExe)
                : BuildPortableUpdateScript(Environment.ProcessId, downloadedPath, currentExe);

            await File.WriteAllTextAsync(scriptPath, scriptContent, ct);

            string exeDir = Path.GetDirectoryName(currentExe) ?? string.Empty;
            bool needsElevation = !IsDirectoryWritable(exeDir);

            // Restore hidden windows, persist session, and release mutex before handing off to updater script
            onPrepareExit();

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/C \"\"{scriptPath}\"\"",
                UseShellExecute = needsElevation,
                CreateNoWindow = !needsElevation,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            if (needsElevation)
                psi.Verb = "runas";

            Process.Start(psi);
            return (true, null);
        }
        catch (OperationCanceledException)
        {
            TryDelete(partialPath);
            return (false, "Download canceled.");
        }
        catch (Exception ex)
        {
            TryDelete(partialPath);
            return (false, $"Update failed: {ex.Message}");
        }
    }

    private static string BuildSetupUpdateScript(int pid, string installerPath, string currentExePath)
    {
        return string.Join("\r\n",
        [
            "@echo off",
            "setlocal",
            $"set \"PID={pid}\"",
            $"set \"INSTALLER={installerPath}\"",
            $"set \"TARGET_EXE={currentExePath}\"",
            "set /a TRIES=0",
            ":wait_exit",
            "tasklist /FI \"PID eq %PID%\" 2>NUL | find /I \"%PID%\" >NUL",
            "if not errorlevel 1 (",
            "  set /a TRIES+=1",
            "  if %TRIES% LSS 20 (",
            "    timeout /t 1 /nobreak >NUL",
            "    goto wait_exit",
            "  )",
            ")",
            "\"%INSTALLER%\" /SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS",
            "del /F /Q \"%INSTALLER%\" >NUL 2>&1",
            "if exist \"%TARGET_EXE%\" (",
            "  start \"\" \"%TARGET_EXE%\"",
            ") else if exist \"%LOCALAPPDATA%\\Programs\\Workspaces\\Workspaces.exe\" (",
            "  start \"\" \"%LOCALAPPDATA%\\Programs\\Workspaces\\Workspaces.exe\"",
            ")",
            "(goto) 2>nul & del \"%~f0\""
        ]);
    }

    private static string BuildPortableUpdateScript(int pid, string newExePath, string currentExePath)
    {
        return string.Join("\r\n",
        [
            "@echo off",
            "setlocal",
            $"set \"PID={pid}\"",
            $"set \"NEW_EXE={newExePath}\"",
            $"set \"TARGET_EXE={currentExePath}\"",
            $"set \"BAK_EXE={currentExePath}.bak\"",
            "set /a TRIES=0",
            ":wait_exit",
            "tasklist /FI \"PID eq %PID%\" 2>NUL | find /I \"%PID%\" >NUL",
            "if not errorlevel 1 (",
            "  set /a TRIES+=1",
            "  if %TRIES% LSS 20 (",
            "    timeout /t 1 /nobreak >NUL",
            "    goto wait_exit",
            "  )",
            ")",
            "copy /Y \"%TARGET_EXE%\" \"%BAK_EXE%\" >NUL 2>&1",
            "set /a COPY_TRIES=0",
            ":try_replace",
            "copy /Y \"%NEW_EXE%\" \"%TARGET_EXE%\" >NUL 2>&1",
            "if errorlevel 1 (",
            "  set /a COPY_TRIES+=1",
            "  if %COPY_TRIES% LSS 15 (",
            "    timeout /t 1 /nobreak >NUL",
            "    goto try_replace",
            "  )",
            "  if exist \"%BAK_EXE%\" copy /Y \"%BAK_EXE%\" \"%TARGET_EXE%\" >NUL 2>&1",
            ") else (",
            "  del /F /Q \"%BAK_EXE%\" >NUL 2>&1",
            "  del /F /Q \"%NEW_EXE%\" >NUL 2>&1",
            ")",
            "start \"\" \"%TARGET_EXE%\"",
            "(goto) 2>nul & del \"%~f0\""
        ]);
    }

    private static (string? Name, string? Url, long Size, bool IsSetup) SelectBestAsset(JsonElement releaseEl, InstallKind installKind)
    {
        if (!releaseEl.TryGetProperty("assets", out var assetsEl) || assetsEl.ValueKind != JsonValueKind.Array)
            return (null, null, 0, false);

        var exeAssets = new List<(string Name, string Url, long Size)>();
        foreach (var asset in assetsEl.EnumerateArray())
        {
            string name = GetString(asset, "name");
            string url = GetString(asset, "browser_download_url");
            long size = asset.TryGetProperty("size", out var szEl) && szEl.ValueKind == JsonValueKind.Number
                ? szEl.GetInt64()
                : 0;

            if (!string.IsNullOrWhiteSpace(name)
                && !string.IsNullOrWhiteSpace(url)
                && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                exeAssets.Add((name, url, size));
            }
        }

        if (exeAssets.Count == 0)
            return (null, null, 0, false);

        static bool IsSetupName(string n) =>
            n.Contains("setup", StringComparison.OrdinalIgnoreCase)
            || n.Contains("installer", StringComparison.OrdinalIgnoreCase);

        if (installKind == InstallKind.Installed)
        {
            var setup = exeAssets.FirstOrDefault(a => IsSetupName(a.Name));
            if (!string.IsNullOrEmpty(setup.Url))
                return (setup.Name, setup.Url, setup.Size, true);

            var fallback = exeAssets[0];
            return (fallback.Name, fallback.Url, fallback.Size, IsSetupName(fallback.Name));
        }
        else
        {
            var portable = exeAssets.FirstOrDefault(a => a.Name.Contains("portable", StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrEmpty(portable.Url))
                portable = exeAssets.FirstOrDefault(a => !IsSetupName(a.Name));

            if (!string.IsNullOrEmpty(portable.Url))
                return (portable.Name, portable.Url, portable.Size, false);

            var fallback = exeAssets[0];
            return (fallback.Name, fallback.Url, fallback.Size, IsSetupName(fallback.Name));
        }
    }

    public static int CompareSemVer(string a, string b)
    {
        var (aCore, aPre) = SplitSemVer(a);
        var (bCore, bPre) = SplitSemVer(b);

        int coreCmp = aCore.CompareTo(bCore);
        if (coreCmp != 0)
            return coreCmp;

        bool aIsPre = !string.IsNullOrEmpty(aPre);
        bool bIsPre = !string.IsNullOrEmpty(bPre);
        if (!aIsPre && !bIsPre) return 0;
        if (!aIsPre && bIsPre) return 1;
        if (aIsPre && !bIsPre) return -1;

        var aParts = aPre.Split('.');
        var bParts = bPre.Split('.');
        int len = Math.Max(aParts.Length, bParts.Length);
        for (int i = 0; i < len; i++)
        {
            if (i >= aParts.Length) return -1;
            if (i >= bParts.Length) return 1;

            bool aNum = int.TryParse(aParts[i], out int ai);
            bool bNum = int.TryParse(bParts[i], out int bi);
            int cmp = (aNum && bNum)
                ? ai.CompareTo(bi)
                : string.Compare(aParts[i], bParts[i], StringComparison.OrdinalIgnoreCase);

            if (cmp != 0)
                return cmp;
        }

        return 0;
    }

    private static (Version Core, string Prerelease) SplitSemVer(string raw)
    {
        string clean = (raw ?? string.Empty).Trim().TrimStart('v', 'V').Split('+')[0];
        int dashIdx = clean.IndexOf('-');
        string corePart = dashIdx >= 0 ? clean[..dashIdx] : clean;
        string prePart = dashIdx >= 0 ? clean[(dashIdx + 1)..] : string.Empty;

        var nums = corePart.Split('.');
        int major = nums.Length > 0 && int.TryParse(nums[0], out int m) ? m : 0;
        int minor = nums.Length > 1 && int.TryParse(nums[1], out int n) ? n : 0;
        int patch = nums.Length > 2 && int.TryParse(nums[2], out int p) ? p : 0;
        return (new Version(major, minor, patch), prePart);
    }

    private static string? NormalizeRepository(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        string s = raw.Trim();
        if (s.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
            s = s["https://github.com/".Length..];
        else if (s.StartsWith("http://github.com/", StringComparison.OrdinalIgnoreCase))
            s = s["http://github.com/".Length..];

        s = s.Trim('/');
        if (s.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            s = s[..^4];

        var parts = s.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 ? $"{parts[0]}/{parts[1]}" : null;
    }

    private static string GetString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString() ?? string.Empty
            : string.Empty;

    private static string GetExecutableDirectory()
    {
        string? exePath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exePath))
            return Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;
        return AppContext.BaseDirectory;
    }

    private static bool IsDirectoryWritable(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir))
            return false;

        try
        {
            string probe = Path.Combine(dir, $".ws_write_test_{Guid.NewGuid():N}.tmp");
            using (File.Create(probe)) { }
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool HasPeHeader(string filePath)
    {
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.Length < 2) return false;
            return fs.ReadByte() == 'M' && fs.ReadByte() == 'Z';
        }
        catch
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB"];
        double val = bytes;
        int unit = 0;
        while (val >= 1024 && unit < units.Length - 1)
        {
            val /= 1024.0;
            unit++;
        }
        return $"{val:0.#} {units[unit]}";
    }
}
