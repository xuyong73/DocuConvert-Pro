using System.IO;
using System.Text;
using System.Security.Cryptography;
using Newtonsoft.Json;

namespace DocuConvertPro.Services
{
    public class ConfigService : IConfigService
    {
        public const string DefaultModel = "PaddleOCR-VL-1.6";

        private readonly string _configJsonPath;
        public string ApiUrl { get; set; } = string.Empty;
        public string Token { get; set; } = string.Empty;
        public string Model { get; set; } = DefaultModel;

        public ConfigService()
        {
            _configJsonPath = GetJsonConfigPath();
            MigrateFromIniIfNeeded();
            LoadConfig();
        }

        public bool LoadConfig()
        {
            try
            {
                var config = LoadConfigData();
                if (config != null)
                {
                    ApiUrl = config.ApiUrl ?? string.Empty;
                    Model = config.Model ?? DefaultModel;
                    Token = DecryptToken(config.EncryptedToken ?? string.Empty);
                    return !string.IsNullOrEmpty(ApiUrl) && !string.IsNullOrEmpty(Token);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"[ConfigService] 加载配置失败: {ex.GetType().Name}: {ex.Message}");
            }
            return false;
        }

        public bool SaveConfig(string apiUrl, string token, string model = DefaultModel)
        {
            try
            {
                var config = new ConfigData
                {
                    ApiUrl = apiUrl,
                    EncryptedToken = EncryptToken(token),
                    Model = model
                };

                SaveConfigData(config);
                ApiUrl = apiUrl;
                Token = token;
                Model = model;
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"[ConfigService] 保存配置失败: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        private static string GetAppConfigDirectory()
        {
            string documentsFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string appFolder = Path.Combine(documentsFolder, "DocuConvert Pro");
            if (!Directory.Exists(appFolder)) Directory.CreateDirectory(appFolder);
            return appFolder;
        }

        private static string GetJsonConfigPath() => Path.Combine(GetAppConfigDirectory(), "config.json");

        private static string GetIniConfigPath() => Path.Combine(GetAppConfigDirectory(), "config.ini");

        /// <summary>
        /// 从旧版 INI 配置文件迁移到新版 JSON 格式
        /// </summary>
        private void MigrateFromIniIfNeeded()
        {
            try
            {
                var iniPath = GetIniConfigPath();
                if (!File.Exists(iniPath) || File.Exists(_configJsonPath))
                    return;

                string apiUrl = string.Empty, token = string.Empty, model = DefaultModel;
                foreach (var line in File.ReadAllLines(iniPath))
                {
                    var t = line.Trim();
                    if (t.StartsWith("API_URL", StringComparison.OrdinalIgnoreCase))
                        apiUrl = t.Split('=', 2).ElementAtOrDefault(1)?.Trim() ?? string.Empty;
                    if (t.StartsWith("TOKEN", StringComparison.OrdinalIgnoreCase))
                        token = t.Split('=', 2).ElementAtOrDefault(1)?.Trim() ?? string.Empty;
                    if (t.StartsWith("MODEL", StringComparison.OrdinalIgnoreCase))
                        model = t.Split('=', 2).ElementAtOrDefault(1)?.Trim() ?? "PaddleOCR-VL-1.5";
                }

                if (!string.IsNullOrEmpty(apiUrl) && !string.IsNullOrEmpty(token))
                {
                    SaveConfig(apiUrl, token, model);
                    // 迁移成功后删除旧 INI 文件
                    try { File.Delete(iniPath); } catch { }
                }
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"[ConfigService] INI 迁移失败: {ex.Message}"); }
        }

        private ConfigData? LoadConfigData()
        {
            try
            {
                if (File.Exists(_configJsonPath))
                {
                    var json = File.ReadAllText(_configJsonPath);
                    return JsonConvert.DeserializeObject<ConfigData>(json);
                }
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"[ConfigService] 配置加载失败: {ex.GetType().Name}: {ex.Message}"); }
            return null;
        }

        private void SaveConfigData(ConfigData config)
        {
            var configDir = Path.GetDirectoryName(_configJsonPath);
            if (!string.IsNullOrEmpty(configDir) && !Directory.Exists(configDir))
                Directory.CreateDirectory(configDir);
            var json = JsonConvert.SerializeObject(config, Formatting.Indented);
            File.WriteAllText(_configJsonPath, json);
        }

        private static string EncryptToken(string plainToken)
        {
            if (string.IsNullOrEmpty(plainToken)) return string.Empty;
            var plainBytes = Encoding.UTF8.GetBytes(plainToken);
            var protectedBytes = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(protectedBytes);
        }

        private static string DecryptToken(string encryptedBase64)
        {
            if (string.IsNullOrEmpty(encryptedBase64)) return string.Empty;
            try
            {
                var protectedBytes = Convert.FromBase64String(encryptedBase64);
                var plainBytes = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plainBytes);
            }
            catch
            {
                return string.Empty;
            }
        }

        private class ConfigData
        {
            [JsonProperty("apiUrl")]
            public string? ApiUrl { get; set; }

            [JsonProperty("encryptedToken")]
            public string? EncryptedToken { get; set; }

            [JsonProperty("model")]
            public string? Model { get; set; }
        }
    }

    public static class PdfSplitterService
    {
        public static bool IsPdfFile(string filePath) => Path.GetExtension(filePath).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

        public static int? GetPdfPageCount(string filePath)
        {
            try { using var document = PdfSharp.Pdf.IO.PdfReader.Open(filePath, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import); return document.PageCount; }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"[PdfSplitterService] PDF 页数读取失败: {ex.GetType().Name}: {ex.Message}"); return null; }
        }
    }
}