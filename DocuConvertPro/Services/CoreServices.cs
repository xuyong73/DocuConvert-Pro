using System.IO;
using System.Text;

namespace DocuConvertPro.Services
{
    #region 接口定义

    public interface IConfigService
    {
        string ApiUrl { get; set; }
        string Token { get; set; }
        string Model { get; set; }
        bool LoadConfig();
        bool SaveConfig(string apiUrl, string token, string model = ConfigService.DefaultModel);
    }

    public interface ILogService
    {
        event EventHandler<LogMessage> LogMessage;
        void LogInfo(string message);
        void LogWarning(string message);
        void LogError(string message);
    }

    public interface IPaddleOCRService
    {
        Task<ProcessingResult> ProcessDocumentAsync(string inputFilePath, string outputDirectory, CancellationToken cancellationToken = default);
    }

    public interface IMDConvService
    {
        Task<bool> ConvertMarkdownAsync(string inputFilePath, string outputDirectory, string targetFormat, CancellationToken cancellationToken = default);
    }

    public interface IDialogService
    {
        bool? ShowDialog(object viewModel, object ownerViewModel);
    }

    public interface IFileDialogService
    {
        string? OpenFile(string title, string filter);
        string? OpenFolder(string title, string initialDirectory = "");
    }

    #endregion

    #region 异常类型定义

    public enum ConversionExceptionType
    {
        Failed,
        ToolNotFound
    }

    /// <summary>
    /// 转换相关异常
    /// </summary>
    public class ConversionException(string message, ConversionExceptionType type, string? sourceFormat = null, string? targetFormat = null, Exception? innerException = null)
        : Exception(message, innerException)
    {
        public ConversionExceptionType Type { get; } = type;
        public string? SourceFormat { get; } = sourceFormat;
        public string? TargetFormat { get; } = targetFormat;

        public static ConversionException Failed(string sourceFormat, string targetFormat, Exception? ex = null) =>
            new($"转换失败：{sourceFormat} -> {targetFormat}", ConversionExceptionType.Failed, sourceFormat, targetFormat, ex);
        public static ConversionException ToolNotFound(string toolName) =>
            new($"转换工具未找到：{toolName}，请确保已正确安装并添加到 PATH 环境变量中", ConversionExceptionType.ToolNotFound, null, null);
    }

    /// <summary>
    /// API 相关异常
    /// </summary>
    public class ApiException(string message, int statusCode = 0, string? apiName = null, Exception? innerException = null)
        : Exception(message, innerException)
    {
        public int StatusCode { get; } = statusCode;
        public string? ApiName { get; } = apiName;
    }

    /// <summary>
    /// PaddleOCR 专用异常
    /// </summary>
    public class PaddleOCRException(string message, int statusCode = 0)
        : ApiException(message, statusCode, "PaddleOCR")
    {
        public bool IsDailyLimitExceeded => StatusCode == 429;
    }

    #endregion

    /// <summary>
    /// 统一错误日志记录扩展方法
    /// </summary>
    public static class ExceptionLoggingExtensions
    {
        /// <summary>
        /// 记录异常到日志服务
        /// </summary>
        public static void LogException(this ILogService logService, Exception ex, string? context = null)
        {
            var contextPrefix = !string.IsNullOrEmpty(context) ? $"{context}: " : "";

            switch (ex)
            {
                case ApiException apiEx:
                    logService.LogError($"{contextPrefix}API 错误：{apiEx.Message}");
                    break;

                case ConversionException convEx:
                    logService.LogError($"{contextPrefix}转换错误：{convEx.Message}");
                    break;

                case TaskCanceledException taskEx when taskEx.InnerException is TimeoutException:
                    logService.LogError($"{contextPrefix}操作超时");
                    break;

                case OperationCanceledException:
                    logService.LogInfo($"{contextPrefix}操作已取消");
                    break;

                case System.IO.IOException ioEx:
                    logService.LogError($"{contextPrefix}文件 I/O 错误：{ioEx.Message}");
                    break;

                case System.Net.Http.HttpRequestException httpEx:
                    logService.LogError($"{contextPrefix}HTTP 请求错误：{httpEx.Message}");
                    break;

                default:
                    logService.LogError($"{contextPrefix}未知错误：{ex.Message}");
                    break;
            }
        }
    }

    public enum LogLevel
    {
        Info,
        Warning,
        Error
    }

    public class LogMessage(LogLevel level, string message)
    {
        public LogLevel Level { get; init; } = level;
        public string Message { get; init; } = message;
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string LevelString => Level switch { LogLevel.Info => "信息", LogLevel.Warning => "警告", LogLevel.Error => "错误", _ => Level.ToString().ToUpper() };
        public string FormattedMessage => $"[{Timestamp:HH:mm:ss}] {LevelString}: {Message}";
    }

    public class ProcessingResult
    {
        public bool Success { get; set; }
        public string? OutputFilePath { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
        public TimeSpan? ProcessingTime { get; set; }
    }

    public class LogService : ILogService
    {
        public event EventHandler<LogMessage>? LogMessage;

        public void LogInfo(string message)
        {
            var logMessage = new LogMessage(LogLevel.Info, message);
            LogMessage?.Invoke(this, logMessage);
        }

        public void LogWarning(string message)
        {
            var logMessage = new LogMessage(LogLevel.Warning, message);
            LogMessage?.Invoke(this, logMessage);
        }

        public void LogError(string message)
        {
            var logMessage = new LogMessage(LogLevel.Error, message);
            LogMessage?.Invoke(this, logMessage);
        }
    }

    public static class AppUtility
    {
        private static readonly char[] _invalidFileNameChars = Path.GetInvalidFileNameChars();

        public static string SanitizeFileName(string fileName, string replacement = "_")
        {
            if (string.IsNullOrWhiteSpace(fileName)) return "untitled";
            var sanitized = string.Join(replacement, fileName.Split(_invalidFileNameChars, StringSplitOptions.RemoveEmptyEntries)).Trim();
            return string.IsNullOrWhiteSpace(sanitized) ? "untitled" : sanitized;
        }

        public static void EnsureDirectoryExists(string directoryPath, ILogService logService)
        {
            if (!Directory.Exists(directoryPath))
            {
                Directory.CreateDirectory(directoryPath);
                logService.LogInfo($"创建目录: {directoryPath}");
            }
        }

        public static string GetOutputFilePath(string inputFilePath, string outputDirectory, string extension, ILogService logService)
        {
            EnsureDirectoryExists(outputDirectory, logService);
            var inputFileName = SanitizeFileName(Path.GetFileNameWithoutExtension(inputFilePath));
            var outputFileName = $"{inputFileName}.{extension}";
            return Path.Combine(outputDirectory, outputFileName);
        }

        /// <summary>
        /// 创建进程启动信息
        /// </summary>
        public static System.Diagnostics.ProcessStartInfo CreateProcessStartInfo(string fileName, string arguments, string? workingDirectory = null)
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            if (!string.IsNullOrEmpty(workingDirectory)) psi.WorkingDirectory = workingDirectory;
            return psi;
        }

        /// <summary>
        /// 执行命令并返回结果
        /// </summary>
        public static async Task<(bool success, string output, string error)> ExecuteCommandAsync(string fileName, string arguments, int timeoutSeconds = 10, string? workingDirectory = null, CancellationToken cancellationToken = default)
        {
            try
            {
                var processStartInfo = CreateProcessStartInfo(fileName, arguments, workingDirectory);
                using var process = new System.Diagnostics.Process { StartInfo = processStartInfo };
                process.Start();
                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, cancellationToken);
                try
                {
                    var stdOutTask = process.StandardOutput.ReadToEndAsync(linkedCts.Token);
                    var stdErrTask = process.StandardError.ReadToEndAsync(linkedCts.Token);
                    await process.WaitForExitAsync(linkedCts.Token);
                    await Task.WhenAll(stdOutTask, stdErrTask);
                    return (process.HasExited && process.ExitCode == 0, stdOutTask.Result, stdErrTask.Result);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    try { if (!process.HasExited) process.Kill(); } catch { }
                    return (false, string.Empty, "用户取消操作");
                }
                catch (OperationCanceledException)
                {
                    try { if (!process.HasExited) process.Kill(); } catch { }
                    return (false, string.Empty, "命令执行超时");
                }
            }
            catch (Exception ex)
            {
                return (false, string.Empty, $"命令执行异常: {ex.Message}");
            }
        }

        /// <summary>
        /// 执行命令并返回结果（支持输入管道）
        /// </summary>
        public static async Task<(bool success, string output, string error)> ExecuteCommandWithInputAsync(string fileName, string arguments, string input, int timeoutSeconds = 10, string? workingDirectory = null, CancellationToken cancellationToken = default)
        {
            try
            {
                var psi = CreateProcessStartInfo(fileName, arguments, workingDirectory);
                psi.RedirectStandardInput = true;
                psi.StandardInputEncoding = Encoding.UTF8;
                using var process = new System.Diagnostics.Process { StartInfo = psi };
                process.Start();

                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, cancellationToken);
                try
                {
                    var stdOutTask = process.StandardOutput.ReadToEndAsync(linkedCts.Token);
                    var stdErrTask = process.StandardError.ReadToEndAsync(linkedCts.Token);

                    await process.StandardInput.WriteAsync(input.AsMemory(), linkedCts.Token);
                    process.StandardInput.Close();

                    await process.WaitForExitAsync(linkedCts.Token);
                    await Task.WhenAll(stdOutTask, stdErrTask);
                    return (process.HasExited && process.ExitCode == 0, stdOutTask.Result, stdErrTask.Result);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    try { if (!process.HasExited) process.Kill(); } catch { }
                    return (false, string.Empty, "用户取消操作");
                }
                catch (OperationCanceledException)
                {
                    try { if (!process.HasExited) process.Kill(); } catch { }
                    return (false, string.Empty, "命令执行超时");
                }
            }
            catch (Exception ex)
            {
                return (false, string.Empty, $"命令执行异常: {ex.Message}");
            }
        }

        /// <summary>
        /// 检查工具是否可用
        /// </summary>
        public static async Task<(bool available, string path)> CheckToolAvailabilityAsync(string[] commandFormats, string[] commonPaths, string versionArgument = "--version")
        {
            try
            {
                foreach (var cmd in commandFormats.Select(format => new { FileName = format, Arguments = versionArgument }))
                {
                    var (success, output, error) = await ExecuteCommandAsync(cmd.FileName, cmd.Arguments);
                    if (success) return (true, cmd.FileName);
                }

                foreach (var path in commonPaths)
                {
                    if (File.Exists(path))
                    {
                        var (success, output, error) = await ExecuteCommandAsync(path, versionArgument);
                        if (success) return (true, path);
                    }
                }

                return (false, string.Empty);
            }
            catch
            {
                return (false, string.Empty);
            }
        }
    }
}