using System.Windows.Input;
using DocuConvertPro.Services;

namespace DocuConvertPro.ViewModels
{
    public class ConfigWindowViewModel : ViewModelBase
    {
        private readonly IConfigService _configService;
        private readonly ILogService _logService;

        public string ApiUrl { get; set => SetField(ref field, value); } = string.Empty;
        public string Token { get; set => SetField(ref field, value); } = string.Empty;
        public string Model { get; set => SetField(ref field, value); } = string.Empty;
        public ICommand SaveCommand { get; }
        public ICommand CancelCommand { get; }

        public ConfigWindowViewModel(IConfigService configService, ILogService logService)
        {
            _configService = configService;
            _logService = logService;
            ApiUrl = string.IsNullOrEmpty(_configService.ApiUrl) ? "https://paddleocr.aistudio-app.com/api/v2/ocr/jobs" : _configService.ApiUrl;
            Token = _configService.Token;
            Model = _configService.Model;
            SaveCommand = new RelayCommand(SaveConfig);
            CancelCommand = new RelayCommand(Cancel);
        }

        public event EventHandler? SaveRequested;
        public event EventHandler? CancelRequested;

        protected virtual void OnSaveRequested() => SaveRequested?.Invoke(this, EventArgs.Empty);
        protected virtual void OnCancelRequested() => CancelRequested?.Invoke(this, EventArgs.Empty);

        private void SaveConfig()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(ApiUrl)) { _logService.LogError("API URL不能为空"); return; }
                if (string.IsNullOrWhiteSpace(Token)) { _logService.LogError("TOKEN不能为空"); return; }
                if (string.IsNullOrWhiteSpace(Model)) { _logService.LogError("MODEL不能为空"); return; }
                if (_configService.SaveConfig(ApiUrl, Token, Model))
                {
                    _logService.LogInfo("配置已更新");
                    OnSaveRequested();
                }
                else _logService.LogError("配置保存失败");
            }
            catch (Exception ex) { _logService.LogError($"保存配置时发生错误: {ex.Message}"); }
        }

        private void Cancel() => OnCancelRequested();
    }
}