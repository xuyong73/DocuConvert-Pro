using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DocuConvertPro.Services
{
    public partial class PaddleOCRService(ILogService logService, IConfigService configService) : IPaddleOCRService
    {
        private const int DefaultApiTimeoutSeconds = 1800;
        private const int DefaultImageTimeoutSeconds = 600;
        private const int ConnectionPoolLifetimeMinutes = 5;
        private const int MaxConnectionsPerServer = 10;
        private const int DefaultMaxRetryAttempts = 3;
        private const int DefaultRetryDelaySeconds = 10;
        private const int DefaultMaxConcurrentDownloads = 10;
        private const int DefaultPollingIntervalSeconds = 5;
        private const int DefaultMaxPollingAttempts = 360;
        private const int FileReadBufferSize = 65536;
        private const int SingleImageDownloadTimeoutSeconds = 30;

        private static readonly HttpClient _apiHttpClient = CreateOptimizedHttpClient(DefaultApiTimeoutSeconds);
        private static readonly HttpClient _imageHttpClient = CreateOptimizedHttpClient(DefaultImageTimeoutSeconds);

        private static HttpClient CreateOptimizedHttpClient(int timeoutSeconds = DefaultApiTimeoutSeconds)
        {
            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(ConnectionPoolLifetimeMinutes),
                MaxConnectionsPerServer = MaxConnectionsPerServer,
                EnableMultipleHttp2Connections = true,
                AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
            };
            var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(timeoutSeconds)
            };
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            return client;
        }

        public int MaxRetryAttempts { get; set; } = DefaultMaxRetryAttempts;
        public int RetryDelaySeconds { get; set; } = DefaultRetryDelaySeconds;
        public int MaxConcurrentDownloads { get; set; } = DefaultMaxConcurrentDownloads;
        public int PollingIntervalSeconds { get; set; } = DefaultPollingIntervalSeconds;
        public int MaxPollingAttempts { get; set; } = DefaultMaxPollingAttempts;

        private static void ValidateHttpResponse(HttpResponseMessage response, string operation)
        {
            if ((int)response.StatusCode == 429)
            {
                throw new PaddleOCRException($"{operation}失败：模型今日解析上限已用完", 429);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new PaddleOCRException($"{operation}失败：{(int)response.StatusCode} {response.ReasonPhrase}", (int)response.StatusCode);
            }
        }

        public async Task<ProcessingResult> ProcessDocumentAsync(string inputFilePath, string outputDirectory, CancellationToken cancellationToken = default)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            int totalPages = 0;

            try
            {
                var fileInfo = new FileInfo(inputFilePath);
                long fileSize = fileInfo.Length;
                var sizeDisplay = fileSize >= 1024 * 1024
                    ? $"{fileSize / (1024.0 * 1024):F1}MB"
                    : $"{fileSize / 1024.0:F0}KB";

                if (PdfSplitterService.IsPdfFile(inputFilePath))
                {
                    totalPages = PdfSplitterService.GetPdfPageCount(inputFilePath) ?? 0;
                    logService.LogInfo($"处理：{Path.GetFileName(inputFilePath)} ({totalPages}页，{sizeDisplay})");
                }
                else
                {
                    logService.LogInfo($"处理：{Path.GetFileName(inputFilePath)} ({sizeDisplay})");
                }

                cancellationToken.ThrowIfCancellationRequested();
                AppUtility.EnsureDirectoryExists(outputDirectory, logService);
                var inputFileName = AppUtility.SanitizeFileName(Path.GetFileNameWithoutExtension(inputFilePath));
                var outputMdFilePath = Path.Combine(outputDirectory, inputFileName + ".md");

                return await ProcessSingleFileAsync(inputFilePath, outputDirectory, outputMdFilePath, stopwatch, totalPages, cancellationToken);
            }
            catch (OperationCanceledException) { return HandleProcessingError("已取消", null, stopwatch.Elapsed); }
            catch (Exception ex) { return HandleProcessingError(ex.Message, ex, stopwatch.Elapsed); }
        }

        private async Task<string> SubmitJobAsync(string inputFilePath, CancellationToken cancellationToken)
        {
            var optionalPayload = new { useDocOrientationClassify = false, useDocUnwarping = false, useChartRecognition = false };

            using var fileStream = new FileStream(inputFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, FileReadBufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var fileContent = new StreamContent(fileStream);

            var fileExtension = Path.GetExtension(inputFilePath).ToLowerInvariant();
            var mimeType = fileExtension switch
            {
                ".pdf" => "application/pdf",
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".bmp" => "image/bmp",
                ".tiff" or ".tif" => "image/tiff",
                ".webp" => "image/webp",
                _ => "application/octet-stream"
            };
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(mimeType);

            using var formData = new MultipartFormDataContent
            {
                { new StringContent(configService.Model), "model" },
                { new StringContent(JsonConvert.SerializeObject(optionalPayload)), "optionalPayload" },
                { fileContent, "file", Path.GetFileName(inputFilePath) }
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, configService.ApiUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("bearer", configService.Token);
            request.Content = formData;

            var response = await _apiHttpClient.SendAsync(request, cancellationToken);
            var responseText = await response.Content.ReadAsStringAsync(cancellationToken);

            ValidateHttpResponse(response, "提交");

            var responseJson = JObject.Parse(responseText);
            var jobId = responseJson["data"]?["jobId"]?.ToString() ?? throw new ApiException("响应缺少 jobId", apiName: "PaddleOCR");

            return jobId;
        }

        private async Task<string> PollJobStatusAsync(string jobId, CancellationToken cancellationToken)
        {
            var jobUrl = $"{configService.ApiUrl}/{jobId}";
            var attempts = 0;
            string? lastProgress = null;

            while (attempts < MaxPollingAttempts)
            {
                attempts++;
                cancellationToken.ThrowIfCancellationRequested();

                using var request = new HttpRequestMessage(HttpMethod.Get, jobUrl);
                request.Headers.Authorization = new AuthenticationHeaderValue("bearer", configService.Token);

                var response = await _apiHttpClient.SendAsync(request, cancellationToken);
                var responseText = await response.Content.ReadAsStringAsync(cancellationToken);

                ValidateHttpResponse(response, "查询");

                var responseJson = JObject.Parse(responseText);
                var data = responseJson["data"] as JObject;
                var state = data?["state"]?.ToString();

                switch (state)
                {
                    case "pending":
                        break;

                    case "running":
                        try
                        {
                            var extractProgress = data?["extractProgress"] as JObject;
                            var totalPages = extractProgress?["totalPages"]?.ToString();
                            var extractedPages = extractProgress?["extractedPages"]?.ToString();
                            if (!string.IsNullOrEmpty(totalPages) && !string.IsNullOrEmpty(extractedPages))
                            {
                                var currentProgress = $"{extractedPages}/{totalPages}页";
                                if (currentProgress != lastProgress)
                                {
                                    logService.LogInfo($"进度：{currentProgress}");
                                    lastProgress = currentProgress;
                                }
                            }
                        }
                        catch (Exception ex) { logService.LogWarning($"解析进度信息失败：{ex.Message}"); }
                        break;

                    case "done":
                        var jsonUrl = data?["resultUrl"]?["jsonUrl"]?.ToString() ?? throw new ApiException("缺少结果 URL", apiName: "PaddleOCR");
                        return jsonUrl;

                    case "failed":
                        var errorMsg = data?["errorMsg"]?.ToString() ?? "未知错误";
                        throw new ApiException($"任务失败: {errorMsg}", apiName: "PaddleOCR");

                    default:
                        logService.LogWarning($"未知状态: {state}");
                        break;
                }

                await Task.Delay(TimeSpan.FromSeconds(PollingIntervalSeconds), cancellationToken);
            }

            throw new ApiException($"任务轮询超时，已等待 {MaxPollingAttempts * PollingIntervalSeconds / 60} 分钟", apiName: "PaddleOCR");
        }

        private async Task<(StringBuilder MarkdownContent, JArray Layout)> FetchResultsAsync(string jsonUrl, CancellationToken cancellationToken)
        {
            using var fetchRequest = new HttpRequestMessage(HttpMethod.Get, jsonUrl);
            fetchRequest.Headers.Accept.Clear();
            var response = await _apiHttpClient.SendAsync(fetchRequest, cancellationToken);
            response.EnsureSuccessStatusCode();

            var contentType = response.Content.Headers.ContentType?.MediaType;
            if (contentType is not null && contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
                throw new PaddleOCRException("API 返回了 HTML 错误页面，可能是 URL 无效或服务异常");

            var jsonlText = await response.Content.ReadAsStringAsync(cancellationToken);
            var lines = jsonlText.Split('\n', StringSplitOptions.RemoveEmptyEntries);

            var markdownContent = new StringBuilder();
            var layoutInfo = new JArray();

            int pageNum = 0;
            foreach (var line in lines)
            {
                var trimmedLine = line.Trim();
                if (string.IsNullOrEmpty(trimmedLine)) continue;

                try
                {
                    var lineJson = JObject.Parse(trimmedLine);
                    var result = lineJson["result"] as JObject;
                    var layoutParsingResults = result?["layoutParsingResults"] as JArray;

                    if (layoutParsingResults is not null)
                    {
                        foreach (var page in layoutParsingResults)
                        {
                            var pageObj = page as JObject;
                            var pageMarkdown = pageObj?["markdown"]?["text"]?.ToString() ?? string.Empty;

                            if (pageNum > 0) markdownContent.AppendLine();
                            markdownContent.AppendLine(pageMarkdown);

                            layoutInfo.Add(page);
                            pageNum++;
                        }
                    }
                }
                catch (Exception ex) { logService.LogWarning($"解析结果行失败: {ex.Message}"); }
            }

            return (markdownContent, layoutInfo);
        }

        private async Task<(StringBuilder MarkdownContent, JArray Layout)> ProcessSingleFileCoreAsync(string inputFilePath, CancellationToken cancellationToken = default)
        {
            int retryCount = 0;
            Exception? lastException = null;

            while (retryCount < MaxRetryAttempts)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    var jobId = await SubmitJobAsync(inputFilePath, cancellationToken);
                    var jsonUrl = await PollJobStatusAsync(jobId, cancellationToken);
                    return await FetchResultsAsync(jsonUrl, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (PaddleOCRException ex)
                {
                    if (ex.IsDailyLimitExceeded)
                    {
                        logService.LogError($"模型今日解析上限已用完，停止处理: {ex.Message}");
                        throw;
                    }
                    lastException = ex;
                    retryCount = await RetryDelayAsync(retryCount, $"API 错误，{ex.Message}", cancellationToken);
                }
                catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.InternalServerError
                    or System.Net.HttpStatusCode.BadGateway
                    or System.Net.HttpStatusCode.ServiceUnavailable
                    or System.Net.HttpStatusCode.GatewayTimeout)
                {
                    lastException = ex;
                    retryCount = await RetryDelayAsync(retryCount, "服务器错误", cancellationToken);
                }
                catch (HttpRequestException ex)
                {
                    lastException = ex;
                    retryCount = await RetryDelayAsync(retryCount, "网络错误", cancellationToken);
                }
                catch (Exception)
                {
                    throw;
                }
            }

            throw new PaddleOCRException($"处理失败，已重试{MaxRetryAttempts}次", lastException is PaddleOCRException pex ? pex.StatusCode : 0);
        }

        private async Task<int> RetryDelayAsync(int retryCount, string reason, CancellationToken cancellationToken)
        {
            retryCount++;
            if (retryCount < MaxRetryAttempts)
            {
                int delaySeconds = (int)(RetryDelaySeconds * Math.Pow(2, retryCount - 1));
                logService.LogWarning($"{reason}，{delaySeconds}秒后重试({retryCount}/{MaxRetryAttempts})");
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), cancellationToken);
            }
            return retryCount;
        }

        private async Task<ProcessingResult> ProcessSingleFileAsync(string inputFilePath, string outputDirectory, string mdFilePath, System.Diagnostics.Stopwatch stopwatch, int totalPages, CancellationToken cancellationToken)
        {
            try
            {
                var (markdownContent, layoutInfo) = await ProcessSingleFileCoreAsync(inputFilePath, cancellationToken);
                await File.WriteAllTextAsync(mdFilePath, PostProcessMarkdown(markdownContent.ToString()), Encoding.UTF8, cancellationToken);
                try { await DownloadImagesInParallelAsync(layoutInfo, outputDirectory, cancellationToken); }
                catch (Exception ex) { logService.LogWarning($"图片下载: {ex.Message}"); }

                var processingTime = stopwatch.Elapsed;
                var speedPerPage = totalPages > 0 && processingTime.TotalSeconds > 0 ? processingTime.TotalSeconds / totalPages : 0;
                var speedPagesPerSecond = totalPages > 0 && processingTime.TotalSeconds > 0 ? totalPages / processingTime.TotalSeconds : 0;
                var speedInfo = speedPagesPerSecond >= 1.0 
                    ? $" | {speedPagesPerSecond:F1}页/秒" 
                    : (speedPerPage > 0 && speedPerPage < 60 ? $" | {speedPerPage:F1}秒/页" : "");
                logService.LogInfo($"完成：{Path.GetFileName(mdFilePath)} | {GetReadableTime(processingTime)}{speedInfo}");
                return new ProcessingResult { Success = true, OutputFilePath = mdFilePath, ProcessingTime = processingTime };
            }
            catch (Exception ex) { return HandleProcessingError(ex.Message, ex, stopwatch.Elapsed); }
        }

        private static ProcessingResult HandleProcessingError(string message, Exception? ex = null, TimeSpan processingTime = default)
        {
            var errorMessage = ex is not null ? $"{message}: {ex.Message}" : message;
            return new ProcessingResult { Success = false, OutputFilePath = null, ErrorMessage = errorMessage, ProcessingTime = processingTime };
        }

        private async Task DownloadImagesInParallelAsync(JArray layout, string outputDirectory, CancellationToken cancellationToken = default)
        {
            var imageUrlList = new List<(string relativePath, string imageUrl)>();
            foreach (var page in layout)
            {
                if (page is not JObject pageObj) continue;
                if (pageObj["markdown"]?["images"] is not JObject images) continue;
                
                foreach (var imageProp in images.Properties())
                {
                    string relativePath = imageProp.Name.Replace('/', Path.DirectorySeparatorChar);
                    string imageUrl = imageProp.Value?.ToString() ?? string.Empty;
                    if (!string.IsNullOrEmpty(imageUrl))
                        imageUrlList.Add((relativePath, imageUrl));
                }
            }
            if (imageUrlList.Count == 0) return;

            var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = MaxConcurrentDownloads, CancellationToken = cancellationToken };
            await Parallel.ForEachAsync(imageUrlList, parallelOptions, async (item, ct) =>
            {
                await DownloadSingleImageAsync(item.relativePath, item.imageUrl, outputDirectory, ct);
            });
        }

        private async Task DownloadSingleImageAsync(string relativePath, string imageUrl, string outputDirectory, CancellationToken cancellationToken = default)
        {
            try
            {
                string savePath = Path.Combine(outputDirectory, relativePath);
                string saveDirectory = Path.GetDirectoryName(savePath) ?? outputDirectory;
                if (!Directory.Exists(saveDirectory)) Directory.CreateDirectory(saveDirectory);

                using var imageCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                imageCts.CancelAfter(TimeSpan.FromSeconds(SingleImageDownloadTimeoutSeconds));

                using var response = await _imageHttpClient.GetAsync(imageUrl, imageCts.Token);
                if (!response.IsSuccessStatusCode)
                {
                    logService.LogWarning($"图片下载失败 [{relativePath}]: HTTP {(int)response.StatusCode}");
                    return;
                }

                byte[] imageData = await response.Content.ReadAsByteArrayAsync(imageCts.Token);
                await File.WriteAllBytesAsync(savePath, imageData, imageCts.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { logService.LogWarning($"图片下载失败 [{relativePath}]: {ex.Message}"); }
        }

        private static string PostProcessMarkdown(string markdown) => MDConvServices.ApplyAllFixes(markdown);

        private static string GetReadableTime(TimeSpan timeSpan) => timeSpan.TotalMinutes > 1 ? $"{timeSpan.TotalMinutes:F1}分钟" : timeSpan.TotalSeconds > 1 ? $"{timeSpan.TotalSeconds:F1}秒" : $"{timeSpan.TotalMilliseconds:F0}毫秒";

    }
}