using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using KeyBridge.Models;

namespace KeyBridge.Services
{
    public class UpdateService
    {
        public const string GitHubOwner = "leightonlabs";
        public const string GitHubRepo = "KeyBridge";
        public const string RepoUrl = "https://github.com/" + GitHubOwner + "/" + GitHubRepo;
        public const string ReleasesPageUrl = RepoUrl + "/releases";
        public const string LatestReleaseApiUrl = "https://api.github.com/repos/" + GitHubOwner + "/" + GitHubRepo + "/releases/latest";

        private static readonly HttpClient HttpClientInstance;

        static UpdateService()
        {
            try
            {
                // Ensure TLS 1.2 (and TLS 1.3 when OS supports it) for GitHub API
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)12288; } catch { }
            }
            catch { }

            HttpClientInstance = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(12)
            };
            HttpClientInstance.DefaultRequestHeaders.UserAgent.ParseAdd($"KeyBridge/{GetCurrentVersionString()}");
            HttpClientInstance.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        }

        public static string GetCurrentVersionString()
        {
            var ver = Assembly.GetExecutingAssembly().GetName().Version;
            if (ver == null) return "1.0.0";
            return $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
        }

        public static Version GetCurrentVersion()
        {
            return ParseVersion(GetCurrentVersionString());
        }

        public async Task<ReleaseCheckResult> CheckForUpdatesAsync()
        {
            string currentStr = GetCurrentVersionString();
            try
            {
                using (var response = await HttpClientInstance.GetAsync(LatestReleaseApiUrl).ConfigureAwait(false))
                {
                    if (response.StatusCode == HttpStatusCode.NotFound)
                    {
                        return new ReleaseCheckResult
                        {
                            Success = true,
                            HasUpdate = false,
                            NoReleaseYet = true,
                            CurrentVersion = currentStr,
                            LatestVersion = currentStr,
                            ReleaseUrl = ReleasesPageUrl,
                            ReleaseNotes = "仓库尚未发布更新版本，当前已是最新本地构建。"
                        };
                    }

                    if (!response.IsSuccessStatusCode)
                    {
                        return new ReleaseCheckResult
                        {
                            Success = false,
                            CurrentVersion = currentStr,
                            ReleaseUrl = ReleasesPageUrl,
                            ErrorMessage = $"GitHub API 返回状态码 {(int)response.StatusCode}（{response.ReasonPhrase}）"
                        };
                    }

                    string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var dto = DeserializeRelease(json);
                    if (dto == null || string.IsNullOrWhiteSpace(dto.TagName))
                    {
                        return new ReleaseCheckResult
                        {
                            Success = false,
                            CurrentVersion = currentStr,
                            ReleaseUrl = ReleasesPageUrl,
                            ErrorMessage = "无法解析 GitHub Release 版本信息。"
                        };
                    }

                    Version currentVer = GetCurrentVersion();
                    Version latestVer = ParseVersion(dto.TagName);
                    bool hasUpdate = latestVer > currentVer;

                    string formattedDate = dto.PublishedAt;
                    if (DateTimeOffset.TryParse(dto.PublishedAt, out var dtoTime))
                    {
                        formattedDate = dtoTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                    }

                    return new ReleaseCheckResult
                    {
                        Success = true,
                        HasUpdate = hasUpdate,
                        CurrentVersion = currentStr,
                        LatestVersion = dto.TagName.TrimStart('v', 'V'),
                        ReleaseName = string.IsNullOrWhiteSpace(dto.Name) ? dto.TagName : dto.Name,
                        ReleaseNotes = string.IsNullOrWhiteSpace(dto.Body) ? "前往 GitHub Releases 页面查看详情并下载最新版。" : dto.Body.Trim(),
                        ReleaseUrl = string.IsNullOrWhiteSpace(dto.HtmlUrl) ? ReleasesPageUrl : dto.HtmlUrl,
                        PublishedAt = formattedDate
                    };
                }
            }
            catch (TaskCanceledException)
            {
                return new ReleaseCheckResult
                {
                    Success = false,
                    CurrentVersion = currentStr,
                    ReleaseUrl = ReleasesPageUrl,
                    ErrorMessage = "连接 GitHub 超时，请检查网络或代理设置后重试。"
                };
            }
            catch (Exception ex)
            {
                return new ReleaseCheckResult
                {
                    Success = false,
                    CurrentVersion = currentStr,
                    ReleaseUrl = ReleasesPageUrl,
                    ErrorMessage = "检查更新失败：" + ex.Message
                };
            }
        }

        public static void OpenReleasesPage(string targetUrl = null)
        {
            string url = string.IsNullOrWhiteSpace(targetUrl) ? ReleasesPageUrl : targetUrl;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                // Ignore if default browser cannot be launched
            }
        }

        public static Version ParseVersion(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return new Version(0, 0, 0);
            var match = Regex.Match(raw, @"(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?");
            if (!match.Success) return new Version(0, 0, 0);

            int major = int.Parse(match.Groups[1].Value);
            int minor = int.Parse(match.Groups[2].Value);
            int build = match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0;
            int rev = match.Groups[4].Success ? int.Parse(match.Groups[4].Value) : 0;
            return rev > 0 ? new Version(major, minor, build, rev) : new Version(major, minor, build);
        }

        private static GitHubReleaseDto DeserializeRelease(string json)
        {
            var serializer = new DataContractJsonSerializer(typeof(GitHubReleaseDto));
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                return serializer.ReadObject(ms) as GitHubReleaseDto;
            }
        }
    }
}
