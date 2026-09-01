using System.IO;
using System.Windows;
using System.Windows.Input;
using DocuConvertPro.Services;
using System.Collections.ObjectModel;

namespace DocuConvertPro.ViewModels
{
    public class MainWindowViewModel : ViewModelBase, IDisposable
    {
        private readonly IPaddleOCRService _ocrService;
        private readonly ILogService _logService;
        private readonly IConfigService _configService;
        private readonly IMDConvService _mdConvService;
        private readonly IDialogService _dialogService;
        private readonly IFileDialogService _fileDialogService;

        private static readonly string[] MarkdownExtensions = [".md", ".markdown"];

        private CancellationTokenSource? _ocrCts;
        private CancellationTokenSource? _mdConvCts;

        private static CancellationTokenSource InterlockedReplaceCts(ref CancellationTokenSource? field, CancellationTokenSource? newValue)
        {
            var oldCts = Interlocked.Exchange(ref field, newValue);
            oldCts?.Dispose();
            return newValue!;
        }

        public string InputFilePath
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanStartOperation));
                if (!string.IsNullOrEmpty(value))
                {
                    LogMessages.Clear();
                    string? fileDirectory = Path.GetDirectoryName(value);
                    if (!string.IsNullOrEmpty(fileDirectory) && Directory.Exists(fileDirectory))
                    {
                        bool isMd = MarkdownExtensions.Contains(Path.GetExtension(value).ToLowerInvariant());
                        OutputDirectory = isMd ? fileDirectory : Path.Combine(fileDirectory, Path.GetFileNameWithoutExtension(value));
                        _logService.LogInfo($"选择文件: {Path.GetFileName(value)}");
                        _logService.LogInfo(isMd ? "文件将转换为 Word 或 Html 文件" : "文件将转换为 Markdown 文件");
                    }
                }
            }
        } = string.Empty;

        public string OutputDirectory
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanStartOperation));
            }
        } = string.Empty;

        public bool IsProcessing
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanStartOperation));
                OnPropertyChanged(nameof(ProcessingButtonText));
            }
        }

        public bool IsMdConverting
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanStartOperation));
                OnPropertyChanged(nameof(ProcessingButtonText));
            }
        }

        public bool ApiConfigured { get; set => SetField(ref field, value); }
        public int ProgressValue { get; set => SetField(ref field, value); }
        public ObservableCollection<LogMessage> LogMessages { get; set => SetField(ref field, value); } = [];

        public bool CanStartOperation => !IsProcessing && !IsMdConverting && !string.IsNullOrEmpty(InputFilePath) && !string.IsNullOrEmpty(OutputDirectory);
        public string ProcessingButtonText => (IsProcessing || IsMdConverting) ? "取消处理" : "开始处理";

        public ICommand SelectInputFileCommand { get; }
        public ICommand SelectOutputDirectoryCommand { get; }
        public ICommand StartProcessingCommand { get; }
        public ICommand CancelProcessingCommand { get; }
        public ICommand ShowMdConversionFormCommand { get; }
        public ICommand ShowConfigCommand { get; }

        public MainWindowViewModel(IPaddleOCRService ocrService, ILogService logService, IConfigService configService, IMDConvService mdConvService, IDialogService dialogService, IFileDialogService fileDialogService)
        {
            _ocrService = ocrService;
            _logService = logService;
            _configService = configService;
            _mdConvService = mdConvService;
            _dialogService = dialogService;
            _fileDialogService = fileDialogService;

            SelectInputFileCommand = new RelayCommand(SelectInputFile);
            SelectOutputDirectoryCommand = new RelayCommand(SelectOutputDirectory);
            StartProcessingCommand = new AsyncRelayCommand(StartProcessingAsync);
            CancelProcessingCommand = new RelayCommand(CancelProcessing);
            ShowMdConversionFormCommand = new RelayCommand(ShowMdConversionForm);
            ShowConfigCommand = new RelayCommand(ShowConfig);

            _logService.LogMessage += OnLogMessage;
            CheckAndPromptConfiguration();
        }

        private void SelectInputFile()
        {
            try
            {
                var filter = "支持的文件格式|*.pdf;*.jpg;*.jpeg;*.png;*.bmp;*.tiff;*.tif;*.md;*.markdown|PDF文件|*.pdf|图片文件|*.jpg;*.jpeg;*.png;*.bmp;*.tiff;*.tif|Markdown文件|*.md;*.markdown|所有文件|*.*";
                var filePath = _fileDialogService.OpenFile("选择要处理的文件", filter);
                if (!string.IsNullOrEmpty(filePath)) InputFilePath = filePath;
            }
            catch (Exception ex) { _logService.LogError($"选择文件时发生错误: {ex.Message}"); }
        }

        private void SelectOutputDirectory()
        {
            try
            {
                var folderPath = _fileDialogService.OpenFolder("选择输出目录", OutputDirectory);
                if (!string.IsNullOrEmpty(folderPath))
                {
                    OutputDirectory = folderPath;
                    _logService.LogInfo($"选择输出目录: {Path.GetFileName(folderPath)}");
                }
            }
            catch (Exception ex) { _logService.LogError($"选择输出目录时发生错误: {ex.Message}"); }
        }

        private async Task StartProcessingAsync()
        {
            if (IsProcessing || IsMdConverting || string.IsNullOrEmpty(InputFilePath) || string.IsNullOrEmpty(OutputDirectory)) return;
            try
            {
                if (MarkdownExtensions.Contains(Path.GetExtension(InputFilePath).ToLowerInvariant()))
                    ShowMdConversionForm();
                else
                {
                    IsProcessing = true; ProgressValue = 0; _logService.LogInfo("开始处理文件");
                    var ocrCts = InterlockedReplaceCts(ref _ocrCts, new());
                    var result = await _ocrService.ProcessDocumentAsync(InputFilePath, OutputDirectory, ocrCts.Token);
                    if (!result.Success) _logService.LogError($"处理失败：{result.ErrorMessage}");
                    ProgressValue = 100;
                }
            }
            catch (OperationCanceledException) { _logService.LogInfo("处理已取消"); }
            catch (ApiException apiEx) { _logService.LogError($"API 错误：{apiEx.Message}"); }
            catch (ConversionException convEx) { _logService.LogError($"转换错误：{convEx.Message}"); }
            catch (Exception ex) { _logService.LogException(ex, "处理文件"); }
            finally { IsProcessing = false; }
        }

        private async Task StartMdConversionAsync(string targetFormat)
        {
            if (IsProcessing || IsMdConverting || string.IsNullOrEmpty(InputFilePath) || string.IsNullOrEmpty(OutputDirectory)) return;
            try
            {
                IsMdConverting = true; ProgressValue = 0; _logService.LogInfo($"开始转换为{targetFormat}");
                var mdConvCts = InterlockedReplaceCts(ref _mdConvCts, new());
                var stopwatch = System.Diagnostics.Stopwatch.StartNew();
                var success = await _mdConvService.ConvertMarkdownAsync(InputFilePath, OutputDirectory, targetFormat, mdConvCts.Token);
                stopwatch.Stop();
                if (success) _logService.LogInfo($"转换完成：{Path.GetFileName(InputFilePath)} | {stopwatch.Elapsed.TotalSeconds:F1}秒");
                else _logService.LogError($"转换失败");
                ProgressValue = 100;
            }
            catch (OperationCanceledException) { _logService.LogInfo("转换已取消"); }
            catch (Exception ex) { _logService.LogException(ex, "Markdown 转换"); }
            finally { IsMdConverting = false; }
        }

        private void ShowConfig()
        {
            try
            {
                var configVm = new ConfigWindowViewModel(_configService, _logService);
                if (_dialogService.ShowDialog(configVm, this) == true) CheckAndPromptConfiguration();
            }
            catch (Exception ex) { _logService.LogError($"显示配置窗口失败: {ex.Message}"); }
        }

        private void ShowMdConversionForm()
        {
            try
            {
                var mdConvVm = new MdConversionFormViewModel();
                if (_dialogService.ShowDialog(mdConvVm, this) == true && !string.IsNullOrEmpty(mdConvVm.SelectedFormat))
                {
                    _ = StartMdConversionAsync(mdConvVm.SelectedFormat);
                }
            }
            catch (Exception ex) { _logService.LogError($"显示MD转换窗口失败: {ex.Message}"); }
        }

        private void CheckAndPromptConfiguration()
        {
            try
            {
                ApiConfigured = !string.IsNullOrEmpty(_configService.ApiUrl) && !string.IsNullOrEmpty(_configService.Token);
                if (!ApiConfigured) _logService.LogInfo("提示: API配置未完成，请在设置中配置");
            }
            catch (Exception ex) { _logService.LogError($"配置检查异常：{ex.Message}"); ApiConfigured = false; }
        }

        private void OnLogMessage(object? sender, LogMessage logMessage)
        {
            try
            {
                if (Application.Current?.Dispatcher?.HasShutdownStarted == false
                    && Application.Current.Dispatcher.CheckAccess() == false)
                {
                    Application.Current.Dispatcher.Invoke(() => LogMessages.Add(logMessage));
                }
                else
                {
                    LogMessages.Add(logMessage);
                }
            }
            catch (Exception)
            {
            }
        }

        private void CancelProcessing()
        {
            try
            {
                bool hadActiveOperation = false;
                var ocrCts = Interlocked.Exchange(ref _ocrCts, null);
                if (ocrCts != null) { ocrCts.Cancel(); ocrCts.Dispose(); hadActiveOperation = true; }
                var mdConvCts = Interlocked.Exchange(ref _mdConvCts, null);
                if (mdConvCts != null) { mdConvCts.Cancel(); mdConvCts.Dispose(); hadActiveOperation = true; }
                if (hadActiveOperation) _logService.LogInfo("处理已取消");
            }
            catch (Exception ex) { _logService.LogError($"取消处理失败: {ex.Message}"); }
            finally { IsProcessing = false; IsMdConverting = false; ProgressValue = 0; }
        }

        public void Dispose()
        {
            _logService.LogMessage -= OnLogMessage;
            var ocrCts = Interlocked.Exchange(ref _ocrCts, null);
            if (ocrCts != null) { ocrCts.Cancel(); ocrCts.Dispose(); }
            var mdConvCts = Interlocked.Exchange(ref _mdConvCts, null);
            if (mdConvCts != null) { mdConvCts.Cancel(); mdConvCts.Dispose(); }
            GC.SuppressFinalize(this);
        }
    }
}
